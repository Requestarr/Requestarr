using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Upgrades
{
    // Every few minutes: whether each running upgrade's better copy has come.
    public class TitleUpgradeCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // An upgrade that may go ahead: the title in its app, who asked, the profile picked, and both qualities in their words.
    public record UpgradeStart(BackendInstance Instance, int ItemId, string Title, int UserId, int ChosenProfileId, string FromLabel, string ToLabel);

    // Gone: the title or the profile picked. AlreadyThere: every file is the quality picked or better.
    public enum UpgradeStarted
    {
        Yes,
        Gone,
        AlreadyThere
    }

    // A profile Requestarr made in an app, and how many titles are on it.
    public record UpgradeProfileUse(string Name, int Titles);

    public interface ITitleUpgradeService
    {
        // Puts the title on a temporary profile for the quality picked and searches. Throws BackendException when the app
        // can't be reached; the title is then back where it was.
        Task<UpgradeStarted> StartAsync(UpgradeStart start);

        Task CheckAsync();

        // The profiles Requestarr made on a connection; none when it can't be read.
        Task<IReadOnlyList<UpgradeProfileUse>> ProfilesAsync(int backendId);

        // The connection is being deleted: its titles go back to their own profiles and the temporary ones are removed.
        // Returns the titles that couldn't be moved.
        Task<IReadOnlyList<string>> EndAllAsync(BackendInstance instance);
    }

    // What /upgrade does in the app. The title goes on a "Requestarr upgrade: ..." profile that allows only the quality
    // picked and the ones below it in its tier (RequestarrProfiles), and is searched for. Once the better copy is in, the
    // title goes to a profile that includes it, or back to its own when nothing came in the connection's time, and the
    // temporary profile is deleted once nothing uses it. The owner's own profiles are only ever read.
    public class TitleUpgradeService : ITitleUpgradeService, IExecute<TitleUpgradeCheckCommand>
    {
        public const string FinishedAction = "title.upgrade.finished";
        public const string GaveUpAction = "title.upgrade.gaveup";

        // An upgrade that's still being started isn't judged yet.
        private static readonly TimeSpan StartTime = TimeSpan.FromMinutes(1);

        private readonly ITitleUpgradeRepository _upgrades;
        private readonly IUpgradeProfileRepository _profiles;
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly IRequestService _requests;
        private readonly MediaServers.IMatchCheck _matches;
        private readonly Admin.IAdminFeed _feed;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public TitleUpgradeService(ITitleUpgradeRepository upgrades,
                                   IUpgradeProfileRepository profiles,
                                   IBackendService backends,
                                   ISonarrApi sonarr,
                                   IRequestService requests,
                                   MediaServers.IMatchCheck matches,
                                   Admin.IAdminFeed feed,
                                   IDiscordGuildGateway gateway,
                                   IAuditService audit,
                                   Logger logger)
        {
            _upgrades = upgrades;
            _profiles = profiles;
            _backends = backends;
            _sonarr = sonarr;
            _requests = requests;
            _matches = matches;
            _feed = feed;
            _gateway = gateway;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public void Execute(TitleUpgradeCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public async Task<UpgradeStarted> StartAsync(UpgradeStart start)
        {
            var instance = start.Instance;
            var api = _backends.ApiFor(instance);
            var item = await api.GetItemAsync(instance.Config, start.ItemId);
            var profiles = await api.GetQualityProfileDetailsAsync(instance.Config);

            var chosen = ById(profiles, start.ChosenProfileId);
            var quality = chosen == null ? null : QualityTiers.QualityOf(instance.Implementation, chosen);

            if (item?.QualityProfileId is not { } current || quality == null)
            {
                return UpgradeStarted.Gone;
            }

            var files = await api.GetFilesAsync(instance.Config, start.ItemId);
            var wanted = RequestarrProfiles.UpTo(instance.Implementation, chosen, RequestarrProfiles.TemporaryName(start.ToLabel), quality, upgrades: true);

            // An admin can approve days after the ask, with the better copy there by then.
            if (files.Count > 0 && files.All(f => IsAtTop(wanted, f)))
            {
                return UpgradeStarted.AlreadyThere;
            }

            var earlier = _upgrades.RunningFor(instance.Id, start.ItemId);
            var original = await OriginalAsync(start, earlier, current, profiles, files);
            var temporary = await EnsureAsync(instance, profiles, wanted);

            // Kept before the title moves, so whatever happens next, the check knows where it belongs.
            var upgrade = _upgrades.Insert(new TitleUpgrade
            {
                BackendId = instance.Id,
                ContentType = DiscordText.TypeOf(instance),
                ItemId = start.ItemId,
                Title = start.Title,
                UserId = start.UserId,
                OriginalProfileId = original,
                ChosenProfileId = start.ChosenProfileId,
                TemporaryProfileId = temporary,
                FromLabel = start.FromLabel,
                ToLabel = start.ToLabel,
                OldFiles = files.Select(f => new UpgradeFile { Id = f.Id, QualityId = RequestarrProfiles.IdOf(f.Quality) }).ToList(),
                Status = TitleUpgradeStatus.Running,
                Started = Clock()
            });

            try
            {
                await api.SetQualityProfileAsync(instance.Config, start.ItemId, temporary);
                await api.SearchAsync(instance.Config, start.ItemId);
            }
            catch (BackendException)
            {
                await TakeBackAsync(instance, upgrade, current);
                throw;
            }

            if (earlier != null)
            {
                await EndAsync(earlier, TitleUpgradeStatus.Ended, UpgradeText.FeedReplaced);
            }

            return UpgradeStarted.Yes;
        }

        // Where the title goes back to: the profile it's on, unless that's a temporary one. Then it's where the upgrade that
        // put it there would leave it now; with none known (its connection was deleted and added again), a profile that fits.
        private async Task<int> OriginalAsync(UpgradeStart start, TitleUpgrade earlier, int current, IReadOnlyList<JObject> profiles, IReadOnlyList<LibraryFile> files)
        {
            if (!RequestarrProfiles.IsTemporary((string)ById(profiles, current)?["name"]))
            {
                return current;
            }

            var from = earlier?.TemporaryProfileId == current
                ? earlier
                : new TitleUpgrade { TemporaryProfileId = current, OriginalProfileId = start.ChosenProfileId, ChosenProfileId = start.ChosenProfileId };

            return await HomeAsync(from, start.Instance, profiles, files);
        }

        public async Task CheckAsync()
        {
            // Without Discord nobody could be told; the next check picks the change up.
            if (!_gateway.IsConnected)
            {
                return;
            }

            foreach (var upgrade in _upgrades.Running().Where(u => Clock() - u.Started >= StartTime))
            {
                if (_backends.Find(upgrade.BackendId) is { Enable: true } instance)
                {
                    await TryAsync(instance, () => CheckOneAsync(upgrade, instance));
                }
            }

            foreach (var instance in _backends.All().Where(b => b.Enable))
            {
                await TryAsync(instance, () => CleanUpAsync(instance));
            }
        }

        public async Task<IReadOnlyList<UpgradeProfileUse>> ProfilesAsync(int backendId)
        {
            var made = _profiles.On(backendId);

            if (made.Count == 0 || _backends.Find(backendId) is not { } instance)
            {
                return Array.Empty<UpgradeProfileUse>();
            }

            try
            {
                var api = _backends.ApiFor(instance);
                var there = await api.GetQualityProfilesAsync(instance.Config);
                var library = await api.GetLibraryAsync(instance.Config);

                return there.Where(p => made.Any(m => m.ProfileId == p.Id && m.Name == p.Name))
                    .Select(p => new UpgradeProfileUse(p.Name, library.Count(t => t.QualityProfileId == p.Id)))
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Reading Requestarr's profiles on {0} failed", instance.Name);
                return Array.Empty<UpgradeProfileUse>();
            }
        }

        public async Task<IReadOnlyList<string>> EndAllAsync(BackendInstance instance)
        {
            var left = new List<string>();

            foreach (var upgrade in _upgrades.Running().Where(u => u.BackendId == instance.Id))
            {
                if (!await TryAsync(instance, () => PutBackAsync(upgrade, instance)))
                {
                    left.Add(upgrade.Title);
                }

                await EndAsync(upgrade, TitleUpgradeStatus.Ended, UpgradeText.FeedDisconnected(instance.Name));
            }

            await TryAsync(instance, () => CleanUpAsync(instance));

            return left;
        }

        private async Task PutBackAsync(TitleUpgrade upgrade, BackendInstance instance)
        {
            var api = _backends.ApiFor(instance);
            var item = await api.GetItemAsync(instance.Config, upgrade.ItemId);
            var profiles = await api.GetQualityProfileDetailsAsync(instance.Config);

            if (IsStillOn(upgrade, item, profiles))
            {
                var files = await api.GetFilesAsync(instance.Config, upgrade.ItemId);
                await api.SetQualityProfileAsync(instance.Config, upgrade.ItemId, await HomeAsync(upgrade, instance, profiles, files));
            }
        }

        // Not once the title was removed or given another profile, or the temporary one was renamed: it's the owner's to
        // decide then. The name also tells when the connection's address now leads to another app with the same numbers.
        private static bool IsStillOn(TitleUpgrade upgrade, MediaLookupResult item, IReadOnlyList<JObject> profiles) =>
            item?.QualityProfileId == upgrade.TemporaryProfileId && RequestarrProfiles.IsTemporary((string)ById(profiles, upgrade.TemporaryProfileId)?["name"]);

        private async Task CheckOneAsync(TitleUpgrade upgrade, BackendInstance instance)
        {
            var api = _backends.ApiFor(instance);
            var item = await api.GetItemAsync(instance.Config, upgrade.ItemId);
            var profiles = await api.GetQualityProfileDetailsAsync(instance.Config);

            if (!IsStillOn(upgrade, item, profiles))
            {
                await EndAsync(upgrade, TitleUpgradeStatus.Ended, UpgradeText.FeedLeft(instance.Name));
                return;
            }

            var files = await api.GetFilesAsync(instance.Config, upgrade.ItemId);
            var temporary = ById(profiles, upgrade.TemporaryProfileId);
            var better = Better(temporary, upgrade.OldFiles, files);
            var expired = Clock() - upgrade.Started >= TimeSpan.FromDays(instance.Config.UpgradeGiveUpDays);

            // A show or an artist waits for all of its files, not just the first; at the time limit, what came counts. One
            // that had no files can't tell which are still to come, so it waits for the limit.
            var knowsAll = upgrade.OldFiles.Count > 0 || upgrade.ContentType == ContentType.Movie;
            var complete = knowsAll && files.All(f => better.Contains(f) || IsAtTop(temporary, f));

            if (better.Count > 0 && (complete || expired))
            {
                var quality = QualityOf(instance, better) ?? upgrade.ToLabel;
                var arrived = UpgradeText.Finished(await NameAsync(upgrade, item, instance, better), quality);
                await api.SetQualityProfileAsync(instance.Config, upgrade.ItemId, await HomeAsync(upgrade, instance, profiles, files));
                await EndAsync(upgrade, TitleUpgradeStatus.Finished, UpgradeText.FeedDone(quality));
                Record(FinishedAction, upgrade, instance);
                _matches.Queue(upgrade.ContentType, instance.Id, upgrade.ItemId);
                await _requests.NotifyAsync(upgrade.UserId, arrived);
                await _requests.TellFollowersAsync(instance.Id, upgrade.ItemId, upgrade.UserId, arrived);
            }
            else if (expired)
            {
                await GiveUpAsync(upgrade, instance, profiles, files);
            }
        }

        private async Task GiveUpAsync(TitleUpgrade upgrade, BackendInstance instance, IReadOnlyList<JObject> profiles, IReadOnlyList<LibraryFile> files)
        {
            var days = instance.Config.UpgradeGiveUpDays;
            await _backends.ApiFor(instance).SetQualityProfileAsync(instance.Config, upgrade.ItemId, await HomeAsync(upgrade, instance, profiles, files));
            await EndAsync(upgrade, TitleUpgradeStatus.GaveUp, UpgradeText.FeedNothing(days));
            Record(GaveUpAction, upgrade, instance);

            await _requests.NotifyAsync(upgrade.UserId, UpgradeText.NothingBetter(upgrade.Title, days, QualityOf(instance, files)));
        }

        // The quality most of these files have, in plain words; null when there's none to tell.
        private static string QualityOf(BackendInstance instance, IReadOnlyList<LibraryFile> files) =>
            QualityTiers.MostHave(instance.Implementation, files) is { } quality ? QualityTiers.OfQuality(instance.Implementation, 0, quality).Label : null;

        // What to call what came: a show's one episode by its number ("Severance S1E2"), else the title.
        private async Task<string> NameAsync(TitleUpgrade upgrade, MediaLookupResult item, BackendInstance instance, IReadOnlyList<LibraryFile> better)
        {
            if (upgrade.ContentType != ContentType.Tv || better.Count != 1)
            {
                return upgrade.Title;
            }

            var episodes = await _sonarr.GetEpisodesAsync(instance.Config, upgrade.ItemId);

            return episodes?.FirstOrDefault(e => e.EpisodeFileId == better[0].Id) is { } episode ? $"{item.Title} S{episode.SeasonNumber}E{episode.EpisodeNumber}" : upgrade.Title;
        }

        // The new files that are better than what they replaced; any file, when the title had none.
        private static List<LibraryFile> Better(JObject profile, IReadOnlyList<UpgradeFile> old, IReadOnlyList<LibraryFile> files)
        {
            var replaced = old.Where(o => files.All(f => f.Id != o.Id)).Select(o => RequestarrProfiles.Place(profile, o.QualityId)).ToList();

            if (old.Count > 0 && replaced.Count == 0)
            {
                return new List<LibraryFile>();
            }

            var beaten = replaced.DefaultIfEmpty(-1).Min();

            return files.Where(f => old.All(o => o.Id != f.Id) && PlaceOf(profile, f) > beaten).ToList();
        }

        // Where a title goes when its upgrade ends: a profile for the better copies that came, else back to its own.
        private async Task<int> HomeAsync(TitleUpgrade upgrade, BackendInstance instance, IReadOnlyList<JObject> profiles, IReadOnlyList<LibraryFile> files)
        {
            var better = Better(ById(profiles, upgrade.TemporaryProfileId), upgrade.OldFiles, files);

            if (better.Count > 0)
            {
                return await RestingProfileAsync(upgrade, instance, profiles, better);
            }

            return ById(profiles, upgrade.OriginalProfileId) != null ? upgrade.OriginalProfileId : await RestingProfileAsync(upgrade, instance, profiles, files);
        }

        // Where a title rests with these files: its own profile when it includes their qualities, else the one picked on the
        // card, else another there that does (one for the same tier first), else a Requestarr profile that never upgrades.
        private async Task<int> RestingProfileAsync(TitleUpgrade upgrade, BackendInstance instance, IReadOnlyList<JObject> profiles, IReadOnlyList<LibraryFile> files)
        {
            var temporary = ById(profiles, upgrade.TemporaryProfileId);
            var best = files.OrderByDescending(f => PlaceOf(temporary, f)).FirstOrDefault()?.Quality;
            var bestTier = best == null ? null : QualityTiers.TierOf(instance.Implementation, best);
            var sameTier = QualityTiers.Sort(instance.Implementation, profiles).Where(t => t.TierIndex == bestTier).Select(t => t.Id).ToHashSet();

            var fitting = profiles.Where(p => !RequestarrProfiles.IsTemporary((string)p["name"]) && files.All(f => RequestarrProfiles.Allows(p, f.Quality)))
                .Select(p => (int)p["id"])
                .OrderByDescending(id => id == upgrade.OriginalProfileId)
                .ThenByDescending(id => id == upgrade.ChosenProfileId)
                .ThenByDescending(sameTier.Contains)
                .ThenBy(id => id)
                .ToList();

            if (fitting.Count > 0)
            {
                return fitting[0];
            }

            var name = RequestarrProfiles.PermanentName(QualityTiers.OfQuality(instance.Implementation, 0, best).Label);

            return await EnsureAsync(instance, profiles, RequestarrProfiles.UpTo(instance.Implementation, temporary, name, best, upgrades: false));
        }

        // The profile by its name, made (and noted as Requestarr's) when the app has none.
        private async Task<int> EnsureAsync(BackendInstance instance, IReadOnlyList<JObject> profiles, JObject wanted)
        {
            var name = (string)wanted["name"];

            if (profiles.FirstOrDefault(p => string.Equals((string)p["name"], name, StringComparison.OrdinalIgnoreCase)) is { } there)
            {
                return (int)there["id"];
            }

            var id = await _backends.ApiFor(instance).CreateQualityProfileAsync(instance.Config, wanted);
            _profiles.Insert(new UpgradeProfile { BackendId = instance.Id, ProfileId = id, Name = name });

            return id;
        }

        // The temporary profiles no title is on any more, whoever put it there. One renamed in the app is the owner's now.
        private async Task CleanUpAsync(BackendInstance instance)
        {
            var idle = _profiles.On(instance.Id).Where(p => RequestarrProfiles.IsTemporary(p.Name) && !InUse(p)).ToList();

            if (idle.Count == 0)
            {
                return;
            }

            var api = _backends.ApiFor(instance);
            var there = await api.GetQualityProfilesAsync(instance.Config);
            var library = await api.GetLibraryAsync(instance.Config);

            // Asked again: an upgrade may have started on one while the app answered.
            foreach (var profile in idle.Where(p => !InUse(p) && library.All(t => t.QualityProfileId != p.ProfileId)))
            {
                // One the app won't delete (a list there uses it) doesn't keep the others.
                await TryAsync(instance, async () =>
                {
                    if (there.Any(p => p.Id == profile.ProfileId && p.Name == profile.Name))
                    {
                        await api.DeleteQualityProfileAsync(instance.Config, profile.ProfileId);
                    }

                    _profiles.Delete(profile);
                });
            }
        }

        private bool InUse(UpgradeProfile profile) => _upgrades.Running().Any(u => u.BackendId == profile.BackendId && u.TemporaryProfileId == profile.ProfileId);

        // The app failed part way: the title goes back where it was. When even that fails, the upgrade stays, and the check
        // brings the title back once its time is up.
        private Task TakeBackAsync(BackendInstance instance, TitleUpgrade upgrade, int profileId) => TryAsync(instance, async () =>
        {
            await _backends.ApiFor(instance).SetQualityProfileAsync(instance.Config, upgrade.ItemId, profileId);
            _upgrades.Delete(upgrade);
        });

        // False when the app failed.
        private async Task<bool> TryAsync(BackendInstance instance, Func<Task> action)
        {
            try
            {
                await action();
                return true;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Moving an upgraded title or removing a finished profile on {0} failed", instance.Name);
                return false;
            }
        }

        // Result: as the admins read it in their feed.
        private async Task EndAsync(TitleUpgrade upgrade, TitleUpgradeStatus status, string result)
        {
            upgrade.Status = status;
            upgrade.Finished = Clock();
            _upgrades.Update(upgrade);
            await _feed.ResultAsync(upgrade.FeedCardId, result);
        }

        private void Record(string action, TitleUpgrade upgrade, BackendInstance instance) =>
            _audit.Record(Actor.System, action, "title", UpgradeService.Subject(upgrade.BackendId, upgrade.ItemId), $"{upgrade.Title} on {instance.Name}: {upgrade.FromLabel} to {upgrade.ToLabel}");

        private static int PlaceOf(JObject profile, LibraryFile file) => RequestarrProfiles.Place(profile, RequestarrProfiles.IdOf(file.Quality));

        private static bool IsAtTop(JObject profile, LibraryFile file) => PlaceOf(profile, file) >= RequestarrProfiles.CutoffPlace(profile);

        private static JObject ById(IEnumerable<JObject> profiles, int id) => profiles.FirstOrDefault(p => (int)p["id"] == id);
    }
}
