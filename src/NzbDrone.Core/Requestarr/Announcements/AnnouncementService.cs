using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Announcements
{
    // Published once the bot is connected and the server is set up (channels, commands, panels).
    public class DiscordReadyEvent : IEvent
    {
    }

    public interface IAnnouncementService
    {
        // Every active member holds the members role (so they see the announcements channel); nobody else does.
        Task SyncMembersAsync();

        // Posts in the announcements channel; null when there is none or Discord refused.
        Task<ulong?> PostAsync(string content);

        // What's new, per version, as one-line cards: both sections counted in the admins' updates channel, the users' lines
        // in the announcements channel. Every server posts a version's card once and never edits or posts it again. Which
        // versions a server shows depends on its environment (VersionPostMode): production and staging keep every
        // version for good, QA shows what staging doesn't have yet, dev only the version running now.
        Task PostVersionNotesAsync();

        // Every version with something in it, newest first, labelled as its card is: the web app's What's new.
        IReadOnlyList<(ChangelogVersion Version, string Shown)> VersionNotes();

        // The full card a Read changes button shows, privately; long versions take more than one message.
        IReadOnlyList<InteractionReply> FullCard(VersionAudience audience, Version version);
    }

    public class AnnouncementService : IAnnouncementService, IHandleAsync<DiscordReadyEvent>
    {
        private readonly IDiscordGuildGateway _gateway;
        private readonly IReleaseEnvironment _environment;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildConfigRepository _configs;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IConfigService _config;
        private readonly IMediaServerConnections _servers;
        private readonly VersionPosts _posts;
        private readonly Logger _logger;

        // One start at a time: a server chosen while the bot connects never moves or posts a card twice.
        private readonly SemaphoreSlim _posting = new(1, 1);

        public AnnouncementService(IDiscordGuildGateway gateway, IReleaseEnvironment environment, IGuildSetupService guildSetup, IDiscordGuildConfigRepository configs, IRequestarrUserRepository users, IUserIdentityRepository identities, IConfigService config, IMediaServerConnections servers, Logger logger)
        {
            _gateway = gateway;
            _environment = environment;
            _guildSetup = guildSetup;
            _configs = configs;
            _users = users;
            _identities = identities;
            _config = config;
            _servers = servers;
            _posts = new VersionPosts(gateway);
            _logger = logger;
        }

        // Settable so tests (and the live check) can simulate an upgrade.
        public Func<Version> CurrentVersion { get; set; } = () => BuildInfo.Version;
        public Func<ChangelogSource> Changelog { get; set; } = ChangelogSource.Embedded;

        public void HandleAsync(DiscordReadyEvent message)
        {
            SyncMembersAsync().GetAwaiter().GetResult();
            PostVersionNotesAsync().GetAwaiter().GetResult();
        }

        public async Task SyncMembersAsync()
        {
            if (_guildSetup.MembersRoleId is not { } role)
            {
                return;
            }

            foreach (var user in _users.All().Where(u => u.PrivateChannelId != null))
            {
                var identity = _identities.GetForUser(user.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider);

                if (identity == null || !ulong.TryParse(identity.ExternalId, out var discordId))
                {
                    continue;
                }

                var member = await _gateway.GetMemberAsync(discordId);

                if (member == null)
                {
                    continue;
                }

                var should = user.Status == UserStatus.Active;
                var has = member.RoleIds.Contains(role);

                try
                {
                    if (should && !has)
                    {
                        await _gateway.AddRoleToMemberAsync(discordId, role);
                        _logger.Info("Gave {0} the members role", user.DisplayName);
                    }
                    else if (!should && has)
                    {
                        await _gateway.RemoveRoleFromMemberAsync(discordId, role);
                        _logger.Info("Took the members role from {0} ({1})", user.DisplayName, user.Status);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Could not update the members role for {0}", user.DisplayName);
                }
            }
        }

        public async Task<ulong?> PostAsync(string content)
        {
            if (_guildSetup.AnnouncementsChannelId is not { } channel)
            {
                return null;
            }

            try
            {
                return await _gateway.SendMessageAsync(channel, new InteractionReply { Content = content });
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post in the announcements channel");
                return null;
            }
        }

        public async Task PostVersionNotesAsync()
        {
            await _posting.WaitAsync();

            try
            {
                await PostNotesAsync();
            }
            finally
            {
                _posting.Release();
            }
        }

        private async Task PostNotesAsync()
        {
            var config = _guildSetup.GetConfig();

            if (config == null || !ulong.TryParse(config.AdminChannelId, out var adminChannel))
            {
                return;
            }

            // While Discord won't let the bot make the updates channel, the admin channel has the cards.
            var channels = new AdminChannels(adminChannel, ulong.TryParse(config.AdminUpdatesChannelId, out var updates) ? updates : adminChannel);
            var current = Announcements.Changelog.Release(CurrentVersion());
            var versions = Versions().Where(v => v.Version <= current).OrderBy(v => v.Version).ToList();
            var mode = _environment.VersionPosts;

            try
            {
                if (mode == VersionPostMode.Standing)
                {
                    await PostStandingAsync(config, channels, versions, current);
                    return;
                }

                await PostPreviewAsync(config, channels, versions, current, mode);
            }
            catch (Exception ex)
            {
                // Whatever wasn't posted is tried again on the next start.
                _logger.Warn(ex, "Could not post what's new in {0}", BuildInfo.Display(current));
            }
        }

        // Where the admins act, and where their version cards are: the same channel while there is no updates channel.
        private record AdminChannels(ulong Admin, ulong Updates)
        {
            public bool AreSeparate => Updates != Admin;
        }

        // The version posts still in the admin channel; none once they have all left it for the updates channel.
        private async Task<IReadOnlyList<FoundPost>> LeavingAsync(DiscordGuildConfig config, AdminChannels channels)
        {
            if (channels.AreSeparate)
            {
                return config.AdminCardsMoved ? Array.Empty<FoundPost>() : await _posts.LeavingAsync(channels.Admin);
            }

            SaveMoved(config, false);
            return Array.Empty<FoundPost>();
        }

        private void SaveMoved(DiscordGuildConfig config, bool areMoved)
        {
            if (config.AdminCardsMoved != areMoved)
            {
                config.AdminCardsMoved = areMoved;
                _configs.SetFields(config, c => c.AdminCardsMoved);
            }
        }

        // The newest build that needs a new compose file, of those this start announces and those whose cards leave the admin
        // channel: its file replaces the ones before it. Told before any card moves, so a start cut short still tells it.
        private async Task TellComposeAsync(AdminChannels channels, IEnumerable<ChangelogVersion> versions)
        {
            if (channels.AreSeparate && versions.Where(VersionCards.NeedsCompose).MaxBy(v => v.Version) is { } build)
            {
                await _posts.TellComposeAsync(channels.Admin, Shown(build), VersionCards.ComposeFile(build.Version, IsProduction));
            }
        }

        public IReadOnlyList<InteractionReply> FullCard(VersionAudience audience, Version version)
        {
            var found = Versions().FirstOrDefault(v => v.Version == version);

            return found == null || !found.HasNews
                ? new[] { new InteractionReply { Content = DiscordText.VersionNotFound(version), Ephemeral = true } }
                : VersionCards.Full(found, audience, Shown(found), IsProduction);
        }

        public IReadOnlyList<(ChangelogVersion Version, string Shown)> VersionNotes() =>
            Versions().Where(v => v.HasNews).OrderByDescending(v => v.Version).Select(v => (v, Shown(v))).ToList();

        // Dev and QA read Unreleased as the build they run (the next number); staging and production run numbered builds.
        // Each version's lines are as this server's readers should see them, given what it has already posted.
        private IReadOnlyList<ChangelogVersion> Versions()
        {
            var current = Announcements.Changelog.Release(CurrentVersion());

            var standing = _environment.VersionPosts == VersionPostMode.Standing;

            return Changelog().For(_servers.ToLinkOn()?.ToString()).Versions(standing ? Posted() : PreviewedAgainst(), standing ? null : current, current);
        }

        // The entries this server has posted. A server that posted versions before entries were recorded counts every
        // entry of the versions it announced as posted, once.
        private HashSet<string> Posted()
        {
            var posted = Recorded();

            if (posted.Count == 0 && _guildSetup.GetConfig() is { } config && Announced.Parse(config.AnnouncedVersion) is { IsEmpty: false } announced)
            {
                var hasUsers = _guildSetup.AnnouncementsChannelId.HasValue;
                posted.UnionWith(Changelog().Entries
                    .Where(e => e.Build != null && announced.Contains(e.Build) && (hasUsers || e.Audience == VersionAudience.Admins))
                    .Select(e => e.Id));
                Record(posted);
            }

            return posted;
        }

        // Dev and QA show testers' next build: their readers have every released build, whatever this server posted.
        private HashSet<string> PreviewedAgainst()
        {
            var posted = Recorded();
            posted.UnionWith(Changelog().Entries.Where(e => e.Build != null).Select(e => e.Id));
            return posted;
        }

        private HashSet<string> Recorded() =>
            (_config.ChangelogPostedEntries ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

        private void Record(IEnumerable<string> posted) =>
            _config.ChangelogPostedEntries = string.Join(",", posted.Order(StringComparer.Ordinal));

        // Records the entries a card shows as posted (the run's start has already counted what was posted before the
        // record existed). A card that couldn't be sent records nothing, so its entries still count as never posted.
        private void RecordPosted(ChangelogVersion version, VersionAudience audience)
        {
            var posted = Recorded();
            var lines = audience == VersionAudience.Admins ? version.Admins : version.Users;

            var added = false;

            foreach (var line in lines)
            {
                added |= posted.Add(line.Id);
            }

            if (added)
            {
                Record(posted);
            }
        }

        private bool IsProduction => _environment.IconSet == ReleaseEnvironment.Production;

        private VersionCard Card(ChangelogVersion version, VersionAudience audience) =>
            VersionCards.Collapsed(version, audience, DateTime.UtcNow.Year, Shown(version), IsProduction);

        // The version running is shown as its build label (0.7.0004-dev.4f2a9c1 on dev). On QA that's Unreleased: what the
        // testers will read in the next build, everything since the last one they got, which its title says.
        private string Shown(ChangelogVersion version)
        {
            var shown = _environment.Shown(version.Version);
            var unreleased = version.Date == null && version.Version == Announcements.Changelog.Release(CurrentVersion());

            return _environment.VersionPosts == VersionPostMode.NotYetStaged && unreleased ? $"{shown} · {DiscordText.SinceLastBeta}" : shown;
        }

        // Production and staging: each version with something in it gets a card, oldest first, and keeps it. A card
        // already in the channel isn't posted again (a server set up again with its channels kept), and stays as it was
        // posted, whatever its version's words are now. Posts from before version cards are replaced once by cards for
        // the whole history.
        private async Task PostStandingAsync(DiscordGuildConfig config, AdminChannels channels, List<ChangelogVersion> versions, Version current)
        {
            var announced = Announced.Parse(config.AnnouncedVersion);
            var leaving = await LeavingAsync(config, channels);

            // A new server was made with the newest compose file.
            await TellComposeAsync(channels, versions.Where(v => leaving.Any(p => p.Version == v.Version) || (!announced.IsEmpty && !announced.Contains(v.Version))));

            var users = _guildSetup.AnnouncementsChannelId;
            var hasOldPosts = leaving.Any(p => p.Card == null);

            if (!hasOldPosts)
            {
                SaveMoved(config, await _posts.MoveAsync(leaving, channels.Admin, channels.Updates) && channels.AreSeparate);
            }

            var inAdmin = await _posts.FindAsync(channels.Updates, VersionAudience.Admins);
            var inUsers = users.HasValue ? await _posts.FindAsync(users.Value, VersionAudience.Users) : new List<FoundPost>();

            if (hasOldPosts || inAdmin.Concat(inUsers).Any(p => p.Card == null))
            {
                await ShowHistoryAsync(versions.Where(v => v.HasNews).ToList(), channels.Updates, inAdmin, inUsers);
                SaveMoved(config, await _posts.DeleteAllAsync(channels.Admin, leaving) && channels.AreSeparate);
                config.AnnouncedVersion = announced.With(versions.Select(v => v.Version).Append(current)).ToString();
                _configs.Upsert(config);
                return;
            }

            var shownAdmin = inAdmin.Select(p => p.Version).ToHashSet();
            var shownUsers = inUsers.Select(p => p.Version).ToHashSet();

            foreach (var version in versions.Where(v => !announced.Contains(v.Version)))
            {
                if (version.HasNews)
                {
                    await AnnounceAsync(version, channels.Updates, VersionAudience.Admins, shownAdmin.Contains(version.Version));
                    await AnnounceAsync(version, users, VersionAudience.Users, version.Users.Count == 0 || shownUsers.Contains(version.Version));
                    _logger.Info("Announced what's new in {0} ({1} for users, {2} for admins)", BuildInfo.Display(version.Version), version.Users.Count, version.Admins.Count);
                }

                // Recorded one version at a time, so a failure part way never posts a version twice.
                announced = announced.With(new[] { version.Version });
                config.AnnouncedVersion = announced.ToString();
                _configs.Upsert(config);
            }

            if (!announced.Contains(current))
            {
                config.AnnouncedVersion = announced.With(new[] { current }).ToString();
                _configs.Upsert(config);
            }
        }

        private async Task ShowHistoryAsync(List<ChangelogVersion> history, ulong updates, List<FoundPost> inAdmin, List<FoundPost> inUsers)
        {
            // What the admins have read before comes back as cards without a notification.
            var cards = history.Select(v => Card(v, VersionAudience.Admins)).Select(c => c with { Reply = VersionCards.Again(c) }).ToList();
            await KeepExactlyAsync(updates, inAdmin, cards);
            history.ForEach(v => RecordPosted(v, VersionAudience.Admins));

            if (_guildSetup.AnnouncementsChannelId is { } users)
            {
                await KeepExactlyAsync(users, inUsers, history.Where(v => v.Users.Count > 0).Select(v => Card(v, VersionAudience.Users)).ToList());
                history.ForEach(v => RecordPosted(v, VersionAudience.Users));
            }

            _logger.Info("What's new: the history is now shown as cards ({0} versions)", history.Count);
        }

        // Dev and QA: each card is posted once and then stays as posted, whatever its words become, as on staging. The
        // cards each channel got are recorded (a reset wipes the record with the channels, so it all posts again). Which
        // versions show still follows the environment: cards for versions that no longer apply (dev's earlier builds,
        // versions promoted to staging) and posts from before cards are removed. A card already in a channel that the
        // record doesn't list (posted before QA and dev kept one) is recorded, not posted again.
        private async Task PostPreviewAsync(DiscordGuildConfig config, AdminChannels channels, List<ChangelogVersion> versions, Version current, VersionPostMode mode)
        {
            var staged = _environment.Staged ?? new HashSet<Version>();
            var news = versions.Where(v => v.HasNews && (mode == VersionPostMode.CurrentOnly ? v.Version == current : !staged.Contains(v.Version))).ToList();
            var shown = news.Select(v => v.Version).ToHashSet();
            var users = _guildSetup.AnnouncementsChannelId;
            var posted = PostedCards.Parse(_config.ChangelogPostedCards);
            var leaving = await LeavingAsync(config, channels);
            var newestFile = news.Where(VersionCards.NeedsCompose).MaxBy(v => v.Version);
            await _posts.ForgetComposeAsync(channels.Admin, newestFile == null ? null : VersionCards.ComposeFile(newestFile.Version, IsProduction));
            await TellComposeAsync(channels, news.Where(v => leaving.Any(p => p.Version == v.Version) || (!posted.IsEmpty && !posted.Has(channels.Updates, v.Version))));

            var kept = StillShown(leaving, shown);
            var isCleared = await _posts.DeleteAllAsync(channels.Admin, leaving.Except(kept));
            SaveMoved(config, await _posts.MoveAsync(kept, channels.Admin, channels.Updates) && isCleared && channels.AreSeparate);

            var inAdmin = await ShownInAsync(channels.Updates, VersionAudience.Admins, shown);
            var inUsers = users.HasValue ? await ShownInAsync(users.Value, VersionAudience.Users, shown) : new HashSet<Version>();

            foreach (var version in news)
            {
                await PostOnceAsync(posted, version, channels.Updates, VersionAudience.Admins, inAdmin);

                if (users.HasValue && version.Users.Count > 0)
                {
                    await PostOnceAsync(posted, version, users.Value, VersionAudience.Users, inUsers);
                }
            }

            _logger.Info("What's new ({0}): {1}", mode, news.Count == 0 ? "no versions to show" : string.Join(", ", news.Select(v => BuildInfo.Display(v.Version))));
        }

        // One version's card in one channel, unless the channel got it before; recorded one card at a time, so a failure
        // part way never posts a card twice.
        private async Task PostOnceAsync(PostedCards posted, ChangelogVersion version, ulong channel, VersionAudience audience, IReadOnlySet<Version> inChannel)
        {
            if (posted.Has(channel, version.Version))
            {
                return;
            }

            await AnnounceAsync(version, channel, audience, inChannel.Contains(version.Version));
            posted.Add(channel, version.Version);
            _config.ChangelogPostedCards = posted.ToString();
        }

        private async Task<HashSet<Version>> ShownInAsync(ulong channel, VersionAudience audience, IReadOnlySet<Version> shown) =>
            (await KeepOnlyAsync(channel, await _posts.FindAsync(channel, audience), shown)).Select(p => p.Version).ToHashSet();

        // Removes a channel's version posts other than the cards of the versions shown (posts from before cards too), and
        // returns the cards that stay.
        private async Task<List<FoundPost>> KeepOnlyAsync(ulong channel, IReadOnlyList<FoundPost> found, IReadOnlySet<Version> shown)
        {
            var kept = StillShown(found, shown);
            await _posts.DeleteAllAsync(channel, found.Except(kept));

            return kept;
        }

        private static List<FoundPost> StillShown(IReadOnlyList<FoundPost> found, IReadOnlySet<Version> shown) =>
            found.Where(p => p.Card != null && shown.Contains(p.Version)).ToList();

        // One version's card in one channel (none when there is no such channel), unless it's there already, and its
        // lines recorded as posted. The announcements channel's cards hold the users' lines, the admins' the rest.
        private async Task AnnounceAsync(ChangelogVersion version, ulong? channel, VersionAudience audience, bool alreadyThere)
        {
            if (!channel.HasValue)
            {
                return;
            }

            if (!alreadyThere)
            {
                await _posts.SendAsync(channel.Value, Card(version, audience));
            }

            RecordPosted(version, audience);
        }

        // Makes a channel's version cards exactly `wanted`, oldest first: anything else that is a version post (another
        // version's card, or a post from before cards) is removed, and from the first card that's out of order or says
        // something else on, everything is posted again: a card already sent is never edited.
        private async Task KeepExactlyAsync(ulong channel, List<FoundPost> found, IReadOnlyList<VersionCard> wanted)
        {
            var versions = wanted.Select(c => c.Version).ToHashSet();

            foreach (var post in found.Where(p => p.Card == null || !versions.Contains(p.Version)))
            {
                await _posts.DeleteAsync(channel, post);
            }

            var kept = found.Where(p => p.Card != null && versions.Contains(p.Version)).ToList();
            var inOrder = 0;

            while (inOrder < kept.Count && inOrder < wanted.Count && SaysTheSame(kept[inOrder].Card, wanted[inOrder]))
            {
                inOrder++;
            }

            foreach (var post in kept.Skip(inOrder))
            {
                await _posts.DeleteAsync(channel, post);
            }

            foreach (var card in wanted.Skip(inOrder))
            {
                await _posts.SendAsync(channel, card);
            }
        }

        private static bool SaysTheSame(VersionCard posted, VersionCard wanted) =>
            posted.Version == wanted.Version && posted.Title == wanted.Title && posted.Description == wanted.Description;
    }
}
