using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.TitleSettings;
using Requestarr.Core.Users;

namespace Requestarr.Core.SeriesFixes
{
    // A fix built in Sonarr or Radarr: the tag to add the title with, and the fix, for the request card's line.
    public record AppliedFix(int TagId, TitleFix Fix);

    // A title's fix and whether it's used on a connection: the admin's choice for the title (Choice), or else the
    // connection's Apply series fixes (ConnectionDefault: its own on or off, or the server's setting).
    public record FixState(TitleFix Fix, bool? Choice, bool ConnectionDefault)
    {
        public bool On => Choice ?? ConnectionDefault;
    }

    public interface ISeriesFixService
    {
        // The title's fix and how it's set on the connection (null: no connection, so the server's setting), or null when
        // it has none.
        FixState StateFor(ContentType type, int? externalId, BackendInstance instance);

        // The title's fix when it's used on the connection, or null.
        TitleFix For(ContentType type, int? externalId, BackendInstance instance);

        // Builds the title's fix in its app when it's used there: its tag and release profile, created or reused and
        // brought back in line with the fix. Null when it isn't used or the instance isn't the title's app.
        Task<AppliedFix> BuildAsync(BackendInstance instance, ContentType type, int? externalId);

        // A title with a fix already in the app: builds the fix and adds the tag, keeping every other tag.
        Task<AppliedFix> ApplyToLibraryAsync(BackendInstance instance, ContentType type, int? externalId, int itemId, IReadOnlyCollection<int> currentTags);

        // An admin's choice for the title: on, off, or null to follow each connection's Apply series fixes. Every app
        // that has the title gets or loses the fix's tag now, and it's audited.
        Task<ServiceResult> ChooseAsync(ContentType type, int externalId, bool? on, Actor admin);

        // A fix an admin added in the app before fixes shipped, taken away: its tag leaves the title and it's deleted.
        Task<ServiceResult> RemoveAddedAsync(ContentType type, int externalId, Actor admin);
    }

    // Three levels decide whether a title gets its fix: the server's Automatically apply series fixes (the Series Fixes
    // page), each Sonarr's or Radarr's Apply series fixes (Global Default, On or Off), and the title's own choice
    // (Connection Default, On or Off). A change at any level brings the titles that follow it into line in their app at
    // once, and it's audited.
    public class SeriesFixService : ISeriesFixService, IHandleAsync<ConfigSavedEvent>, IHandleAsync<ProviderAddedEvent<IMediaManager>>,
        IHandleAsync<ProviderUpdatedEvent<IMediaManager>>, IHandleAsync<ProvisioningCompletedEvent>
    {
        private const string ChoiceAction = "seriesfix.choice";
        private const string NoFix = "That title has no series fix.";

        private readonly ISeriesFixCatalog _catalog;
        private readonly ISeriesFixRepository _added;
        private readonly ITitleSettingRepository _settings;
        private readonly IConfigService _config;
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly IRadarrApi _radarr;
        private readonly IRequestRepository _requests;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public SeriesFixService(ISeriesFixCatalog catalog,
                                ISeriesFixRepository added,
                                ITitleSettingRepository settings,
                                IConfigService config,
                                IBackendService backends,
                                ISonarrApi sonarr,
                                IRadarrApi radarr,
                                IRequestRepository requests,
                                IAuditService audit,
                                Logger logger)
        {
            _catalog = catalog;
            _added = added;
            _settings = settings;
            _config = config;
            _backends = backends;
            _sonarr = sonarr;
            _radarr = radarr;
            _requests = requests;
            _audit = audit;
            _logger = logger;
        }

        public FixState StateFor(ContentType type, int? externalId, BackendInstance instance) =>
            _catalog.For(type, externalId) is { } fix ? new FixState(fix, Choice(fix), ConnectionDefault(instance)) : null;

        public TitleFix For(ContentType type, int? externalId, BackendInstance instance) =>
            StateFor(type, externalId, instance) is { On: true } state ? state.Fix : null;

        public async Task<AppliedFix> BuildAsync(BackendInstance instance, ContentType type, int? externalId)
        {
            if (instance?.Implementation != BackendImplementations.ForContentType(type) || For(type, externalId, instance) is not { } fix)
            {
                return null;
            }

            return await BuildAsync(instance, fix);
        }

        public async Task<AppliedFix> ApplyToLibraryAsync(BackendInstance instance, ContentType type, int? externalId, int itemId, IReadOnlyCollection<int> currentTags)
        {
            var applied = await BuildAsync(instance, type, externalId);

            if (applied != null && !currentTags.Contains(applied.TagId))
            {
                await ApiFor(instance).SetTagsAsync(instance.Config, itemId, currentTags.Append(applied.TagId).ToList());
                _audit.Record(Actor.System, "seriesfix.applied", "title", Key(applied.Fix), $"{applied.Fix.Name} on {instance.Name}, already in the library");
            }

            return applied;
        }

        public async Task<ServiceResult> ChooseAsync(ContentType type, int externalId, bool? on, Actor admin)
        {
            if (_catalog.For(type, externalId) is not { } fix)
            {
                return ServiceResult.Fail(NoFix);
            }

            var changed = await ApplyAsync(fix, Instances(fix), instance => on ?? ConnectionDefault(instance));

            if (changed.Problem != null)
            {
                return ServiceResult.Fail(changed.Problem);
            }

            KeepChoice(type, externalId, on);
            KeepCardLines(fix);
            _audit.Record(admin, ChoiceAction, "title", Key(fix), $"{fix.Name}: {ChoiceWords(on)}{Where(changed.Changes)}");

            return ServiceResult.Ok($"{fix.Name}: {ChoiceWords(on)}.{Changed(changed.Changes)}");
        }

        public async Task<ServiceResult> RemoveAddedAsync(ContentType type, int externalId, Actor admin)
        {
            if (_catalog.For(type, externalId) is not { AddedId: { } id } fix)
            {
                return ServiceResult.Fail(NoFix);
            }

            var changed = await ApplyAsync(fix, Instances(fix), _ => false);

            if (changed.Problem != null)
            {
                return ServiceResult.Fail(changed.Problem);
            }

            _added.Delete(id);
            KeepCardLines(fix, removed: true);
            KeepChoice(type, externalId, null);
            _audit.Record(admin, "seriesfix.removed", "title", Key(fix), $"{fix.Name}: removed{Where(changed.Changes)}");

            return ServiceResult.Ok($"{fix.Name} was removed.{Changed(changed.Changes)}");
        }

        // Settings were saved: the titles that follow a connection which follows the server's setting are brought into
        // line. A title already in line isn't touched, so an app that couldn't be reached gets the change on a later save.
        public void HandleAsync(ConfigSavedEvent message)
        {
            LineUpAsync(fix => Instances(fix), "the global default").GetAwaiter().GetResult();
        }

        // A Sonarr or Radarr was added or saved: the titles there that follow its Apply series fixes are brought into line.
        public void HandleAsync(ProviderAddedEvent<IMediaManager> message) => LineUpConnection(message.Definition.Id);

        public void HandleAsync(ProviderUpdatedEvent<IMediaManager> message) => LineUpConnection(message.Definition.Id);

        // The provisioning file may have changed a connection's Apply series fixes since the last start.
        public void HandleAsync(ProvisioningCompletedEvent message)
        {
            LineUpAsync(fix => Instances(fix), "the provisioning file").GetAwaiter().GetResult();
        }

        private void LineUpConnection(int id)
        {
            if (_backends.Find(id) is not { } instance)
            {
                return;
            }

            LineUpAsync(fix => Instances(fix).Where(i => i.Id == instance.Id), $"{instance.Name}'s Apply series fixes").GetAwaiter().GetResult();
        }

        // Every title with no choice of its own, on the connections given: its fix's tag as each connection's default says.
        private async Task LineUpAsync(Func<TitleFix, IEnumerable<BackendInstance>> instances, string cause)
        {
            foreach (var fix in _catalog.All().Where(f => Choice(f) == null))
            {
                var changed = await ApplyAsync(fix, instances(fix), ConnectionDefault);

                if (changed.Problem != null)
                {
                    _logger.Warn("Series fix for {0} not brought into line everywhere: {1}", fix.Title, changed.Problem);
                }
                else
                {
                    KeepCardLines(fix);
                }

                if (changed.Changes.Any())
                {
                    _audit.Record(Actor.System, ChoiceAction, "title", Key(fix), $"{fix.Name}: brought into line with {cause}{Where(changed.Changes)}");
                }
            }
        }

        private async Task<AppliedFix> BuildAsync(BackendInstance instance, TitleFix fix)
        {
            var api = ApiFor(instance);
            var tag = await TagAsync(instance, fix, create: true);
            var profiles = await api.GetReleaseProfilesAsync(instance.Config);

            // Its profile by name, or (after the title was renamed in the list) Requestarr's profile on its tag.
            var ours = profiles.FirstOrDefault(p => string.Equals(p.Name, fix.ProfileName, StringComparison.OrdinalIgnoreCase))
                       ?? profiles.FirstOrDefault(p => p.Name.StartsWith(SeriesFixNames.ProfilePrefix, StringComparison.OrdinalIgnoreCase) && p.Tags.Contains(tag.Id));

            if (ours == null)
            {
                await api.SaveReleaseProfileAsync(instance.Config, InLine(new ReleaseProfile(), fix, tag.Id));
                _logger.Info("Series fix for {0} built on {1}", fix.Title, instance.Name);
            }
            else if (!IsInLine(ours, fix, tag.Id))
            {
                // Ours (named as Requestarr's): brought back in line with the fix, as the anime profiles are.
                await api.SaveReleaseProfileAsync(instance.Config, InLine(ours, fix, tag.Id));
            }

            return new AppliedFix(tag.Id, fix);
        }

        // The fix's tag on the title, or off it, in each app given that has it, as on says for that app: what changed
        // ("on in Sonarr"), and the problem when one couldn't be reached (the others are still changed).
        private async Task<(IReadOnlyList<string> Changes, string Problem)> ApplyAsync(TitleFix fix, IEnumerable<BackendInstance> instances, Func<BackendInstance, bool> on)
        {
            var changed = new List<string>();
            var unreachable = new List<string>();

            foreach (var instance in instances)
            {
                try
                {
                    var wanted = on(instance);

                    if (await ApplyAsync(instance, fix, wanted))
                    {
                        changed.Add($"{ChoiceWords(wanted).ToLowerInvariant()} in {instance.Name}");
                    }
                }
                catch (BackendException ex)
                {
                    _logger.Warn(ex, "Series fix for {0} on {1} failed", fix.Title, instance.Name);
                    unreachable.Add(instance.Name);
                }
            }

            return unreachable.Any()
                ? (changed, $"{string.Join(", ", unreachable)} couldn't be reached, so the series fix wasn't changed there. Try again once it's back.")
                : (changed, null);
        }

        private async Task<bool> ApplyAsync(BackendInstance instance, TitleFix fix, bool on)
        {
            var api = ApiFor(instance);

            if (await api.FindTaggedAsync(instance.Config, fix.ExternalId) is not { } item)
            {
                return false;
            }

            var tag = on ? (await BuildAsync(instance, fix)).TagId : (await TagAsync(instance, fix, create: false))?.Id;

            if (tag is not { } tagId || item.Tags.Contains(tagId) == on)
            {
                return false;
            }

            var tags = on ? item.Tags.Append(tagId) : item.Tags.Where(t => t != tagId);
            await api.SetTagsAsync(instance.Config, item.Id, tags.ToList());

            return true;
        }

        private async Task<NamedItem> TagAsync(BackendInstance instance, TitleFix fix, bool create)
        {
            var api = ApiFor(instance);
            var tag = (await api.GetTagsAsync(instance.Config)).FirstOrDefault(t => string.Equals(t.Name, fix.TagName, StringComparison.OrdinalIgnoreCase));

            return tag ?? (create ? await api.CreateTagAsync(instance.Config, fix.TagName) : null);
        }

        // The enabled connections of the title's app.
        private IEnumerable<BackendInstance> Instances(TitleFix fix) =>
            _backends.All().Where(b => b.Enable && b.Implementation == BackendImplementations.ForContentType(fix.ContentType)).ToList();

        private bool? Choice(TitleFix fix) => _settings.For(fix.ContentType, fix.ExternalId).SeriesFix;

        // The connection's Apply series fixes: its own on or off, or the server's setting (also with no connection).
        private bool ConnectionDefault(BackendInstance instance) =>
            SeriesFixDefaults.Choice(instance?.Config.ApplySeriesFixes) ?? _config.AutoApplySeriesFixes;

        // The admin's choice for the title: on, off, or null to follow its connection's.
        private void KeepChoice(ContentType type, int externalId, bool? on)
        {
            var setting = _settings.For(type, externalId);
            setting.SeriesFix = on;
            _settings.Keep(setting);
        }

        // The requests for the title say on their card whether they have the fix, as it's now set for their connection.
        private void KeepCardLines(TitleFix fix, bool removed = false)
        {
            foreach (var request in _requests.ForTitle(fix.ContentType, fix.ExternalId).Where(r => r.IsActive && r.ExternalItemId.HasValue))
            {
                var on = !removed && StateFor(fix.ContentType, fix.ExternalId, _backends.Find(request.BackendId ?? 0)) is { On: true };
                var line = on ? fix.Description : null;

                if (request.AppliedFix != line)
                {
                    request.AppliedFix = line;
                    _requests.Update(request);
                }
            }
        }

        private IReleaseProfileApi ApiFor(BackendInstance instance) =>
            instance.Implementation == BackendImplementations.Radarr ? _radarr : _sonarr;

        private static string Key(TitleFix fix) => $"{(fix.ContentType == ContentType.Movie ? "movie" : "tv")}:{fix.ExternalId}";

        private static ReleaseProfile InLine(ReleaseProfile profile, TitleFix fix, int tagId)
        {
            profile.Name = fix.ProfileName;
            profile.Enabled = true;
            profile.Required = fix.MustContain.ToList();
            profile.Ignored = fix.MustNotContain.ToList();
            profile.Tags = new List<int> { tagId };
            return profile;
        }

        private static bool IsInLine(ReleaseProfile profile, TitleFix fix, int tagId) =>
            profile.Name == fix.ProfileName && profile.Enabled && Same(profile.Required, fix.MustContain) && Same(profile.Ignored, fix.MustNotContain) && profile.Tags.SequenceEqual(new[] { tagId });

        private static bool Same(IEnumerable<string> a, IEnumerable<string> b) =>
            a.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).SequenceEqual(b.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

        // In the Edit window's words.
        private static string ChoiceWords(bool? on) => on switch
        {
            true => "On",
            false => "Off",
            null => "Connection Default"
        };

        private static string Where(IReadOnlyList<string> changes) => changes.Any() ? $" ({string.Join(", ", changes)})" : string.Empty;

        private static string Changed(IReadOnlyList<string> changes) =>
            changes.Any() ? $" Now {string.Join(", ", changes)}." : " Nothing to change in its app.";
    }
}
