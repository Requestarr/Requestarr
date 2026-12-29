using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.BadEpisodes
{
    // Live: the real dev bot in the dev Discord server and the dev stack's TEST Sonarr (in the automated run, its lane's
    // own). The test Sonarr gets a Torrent Blackhole download client (no indexer needed): a release for Severance S01E01
    // pushed to Sonarr is grabbed through it, so its history has a real grab. dev.ps1 fake-download's helper then imports
    // season 1, each file named as its release, so the S01E01 import is that grab's; S01E02 has no grab. A made-up member
    // has a request for the show, so the test member replacing S01E01 with /replace becomes a follower.
    // Read back for S01E01: the file is gone, Sonarr's blocklist has the release (Mark as failed on the grab), the episode
    // search ran, the member's message and the admin channel's card say the release is blocked, and the audit log. For
    // S01E02: the file is gone, nothing more is blocked, and both say there was no record. Then each search's outcome
    // told to both (no indexers, so no other version is found), and Unfollow. Then a show nobody requested, added straight
    // to the test Sonarr: flagging its S01E01 records it with no requester, and the member follows it (read back: the
    // record, the follow, the message's Unfollow, the card for admins, nothing counted against the member), then Unfollow.
    // Flagging its S01E02 follows it again; the show is then deleted from the test Sonarr by hand, and the availability
    // poll's library check ends the record as removed (read back: the record, the member told, the audit log); the member
    // asking for it again makes a new request, sent to the test Sonarr (read back there).
    // Removes the blocklist entries, the download client and its folders, the shows and their files, and the posts. Only
    // the test accounts in DISCORD_TEST_MEMBERS. Never runs in CI (ManualTest). Outside the automated run's lanes it needs
    // the stack's Requestarr stopped: docker\dev.ps1 reset-dev --stopped.
    [TestFixture]
    [ManualTest]
    public class LiveReplaceEpisodeFixture : DbTest
    {
        private const int Severance = 371980;
        private const int BreakingBad = 81189;
        private const int Season = 1;
        private const int Grabbed = 1;
        private const int NotGrabbed = 2;

        // The name fake-download gives S01E01's file (docker/fake-download.py), and so the release pushed for it.
        private const string Release = "Severance.S01E01.1080p.WEB-DL.x264-FAKE";
        private const string ReleaseQuality = "WEBDL-1080p";
        private const long ReleaseSize = 1_500_000_000;

        // The check's download client in the test Sonarr, and the folders fake-download's helper makes for it.
        private const string ClientName = "Requestarr automated check";
        private const string TorrentFolder = "/data/blackhole/torrents";
        private const string WatchFolder = "/data/blackhole/watch";

        // How long Sonarr's grab and episode searches are waited for, and how often they're asked.
        private const int Checks = 60;

        // How many of the member's newest messages are read for the notice that a show was removed.
        private const int RecentMessages = 5;
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan OfferedWithin = TimeSpan.FromSeconds(75);

        [Test]
        public async Task a_flagged_episode_is_dropped_searched_for_and_told()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN / SONARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            var (host, gateway, dispatcher) = Build(settings);
            var sonarr = Mocker.Resolve<IBackendService>().Default(ContentType.Tv);
            var http = Mocker.Resolve<IHttpClient>();
            LiveLeftovers leftovers = null;
            var shows = new List<(int SeriesId, string Name)>();
            int? clientId = null;

            try
            {
                await host.StartAsync(settings.Current);
                await host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);

                var guild = host.Client.GetGuild(settings.Current.GuildId);
                var config = Mocker.Resolve<IGuildSetupService>().GetConfig();
                var adminChannel = ulong.Parse(config.AdminChannelId);
                var adminFeed = ulong.Parse(config.AdminFeedChannelId);

                // The only test account: it flags. Everyone else in the server is left alone.
                var member = LiveTestMembers.Pick(await (await host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync())[0];
                await Send(dispatcher, FakeInteraction.Button($"{AdminRoutes.Add}:{member.Id}").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                await Send(dispatcher, FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{member.Id}:tv", "auto").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                var channel = ulong.Parse(Mocker.Resolve<IUserManagementService>().FindByDiscordId(member.Id).PrivateChannelId);
                leftovers = new LiveLeftovers(gateway);
                await leftovers.NoteAsync(channel, adminChannel, ulong.Parse(config.MemberFeedChannelId));
                Log($"[setup] {member.Username} added with TV auto-approve");

                clientId = await AddBlackholeClientAsync(http, sonarr);
                var seriesId = await AddShowAsync(http, sonarr, Severance);
                shows.Add((seriesId, "Severance"));
                await GrabReleaseAsync(http, sonarr, seriesId);
                LiveFakeDownload.Run("tv", "Severance", Season.ToString());
                var requested = MadeUpRequest(sonarr, seriesId);
                var episodes = (await Mocker.Resolve<ISonarrApi>().GetEpisodesAsync(sonarr.Config, seriesId)).Where(e => e.SeasonNumber == Season).ToList();
                var grabbed = episodes.Single(e => e.EpisodeNumber == Grabbed);
                var notGrabbed = episodes.Single(e => e.EpisodeNumber == NotGrabbed);
                Log($"[setup] Severance S01E01 file {grabbed.EpisodeFileId} (grabbed as {Release}), S01E02 file {notGrabbed.EpisodeFileId} (no grab); a made-up member's request #{requested.Id} for the show");

                var blockedFlag = await FlagAsync(dispatcher, guild.Id, channel, member, "Severance", Grabbed, "picture");
                await ReadBackBlockedAsync(http, sonarr, host, blockedFlag, grabbed, channel, adminFeed);
                var unblockedFlag = await FlagAsync(dispatcher, guild.Id, channel, member, "Severance", NotGrabbed, "audio");
                await ReadBackNoRecordAsync(http, sonarr, host, unblockedFlag, notGrabbed, channel, adminFeed);

                await WaitForSearchesAsync(http, sonarr, blockedFlag, unblockedFlag);
                await Mocker.Resolve<IEpisodeFlagService>().CheckAsync();
                await ReadBackOutcomeAsync(sonarr, host, blockedFlag, channel, adminFeed);
                await ReadBackOutcomeAsync(sonarr, host, unblockedFlag, channel, adminFeed);
                await UnfollowAsync(dispatcher, gateway, host, guild.Id, channel, member, blockedFlag, requested);

                var unrequested = await AddShowAsync(http, sonarr, BreakingBad);
                shows.Add((unrequested, "Breaking Bad"));
                LiveFakeDownload.Run("tv", "Breaking Bad", Season.ToString());
                var recordedFlag = await FlagAsync(dispatcher, guild.Id, channel, member, "Breaking Bad", Grabbed, "picture");
                var record = await ReadBackRecordedAsync(host, recordedFlag, member, channel);
                await UnfollowAsync(dispatcher, gateway, host, guild.Id, channel, member, recordedFlag, record);

                await FlagAsync(dispatcher, guild.Id, channel, member, "Breaking Bad", NotGrabbed, "picture");
                await Mocker.Resolve<ISonarrApi>().DeleteItemAsync(sonarr.Config, unrequested);
                shows.Remove((unrequested, "Breaking Bad"));
                Log($"[gone] the member follows request #{record.Id} again; Breaking Bad (series {unrequested}) deleted from {sonarr.Name} by hand");
                await ReadBackGoneAsync(host, record, channel);
                await RequestAgainAsync(sonarr, member, record, shows);
            }
            finally
            {
                await CleanUpAsync(http, sonarr, shows, clientId, leftovers);
                await host.StopAsync();
                Log("[cleanup] bot disconnected (run docker/dev.ps1 reset-dev to restore the dev stack)");
            }
        }

        // A Torrent Blackhole download client in the test Sonarr, saving magnet links to its folder: Sonarr can grab a
        // pushed release with no indexer and no real download client. Its folders come from fake-download's helper.
        private async Task<int> AddBlackholeClientAsync(IHttpClient http, BackendInstance sonarr)
        {
            // An earlier run that stopped halfway may have left one (outside the automated run's lanes, which start empty).
            foreach (var left in ((JArray)await Sonarr(http, sonarr, HttpMethod.Get, "downloadclient")).Where(c => (string)c["name"] == ClientName))
            {
                await Sonarr(http, sonarr, HttpMethod.Delete, $"downloadclient/{(int)left["id"]}");
            }

            LiveFakeDownload.Run("blackhole", "on");
            var client = ((JArray)await Sonarr(http, sonarr, HttpMethod.Get, "downloadclient/schema")).OfType<JObject>().Single(c => (string)c["implementation"] == "TorrentBlackhole");
            client.Remove("id");
            client["name"] = ClientName;
            client["enable"] = true;
            client["tags"] = new JArray();

            foreach (var (field, value) in new (string, JToken)[] { ("torrentFolder", TorrentFolder), ("watchFolder", WatchFolder), ("saveMagnetFiles", true), ("readOnly", true) })
            {
                client["fields"].OfType<JObject>().Single(f => (string)f["name"] == field)["value"] = value;
            }

            var id = (int)(await Sonarr(http, sonarr, HttpMethod.Post, "downloadclient", client))["id"];
            Log($"[grab] download client {id} in {sonarr.Name}: Torrent Blackhole, magnet links saved to {TorrentFolder}");
            return id;
        }

        // A show added to the test Sonarr with season 1, its quality profile allowing the release's quality.
        private async Task<int> AddShowAsync(IHttpClient http, BackendInstance sonarr, int tvdbId)
        {
            var api = Mocker.Resolve<ISonarrApi>();

            foreach (var left in (await api.GetLibraryAsync(sonarr.Config)).Where(t => t.TvdbId == tvdbId))
            {
                await api.DeleteItemAsync(sonarr.Config, left.Id);
                Log($"[setup] {left.Title} left by an earlier run removed from {sonarr.Name}");
            }

            var profile = BackendService.ResolveProfile(await api.GetQualityProfilesAsync(sonarr.Config), "HD-1080p");
            var series = await api.AddSeriesAsync(sonarr.Config, await api.LookupTvdbAsync(sonarr.Config, tvdbId), profile.Id, "/data/tv", "standard", new[] { Season }, false);

            var allowed = Allowed(await Sonarr(http, sonarr, HttpMethod.Get, $"qualityprofile/{profile.Id}"));
            Log($"[setup] TVDB {tvdbId} is series {series} in {sonarr.Name}; its profile {profile.Name} allows {string.Join(", ", allowed)}");
            allowed.Should().Contain(ReleaseQuality);
            return series;
        }

        // A release for S01E01 pushed to Sonarr (its release push, as an indexer's would come), grabbed through the
        // blackhole client: the grab is in Sonarr's history, read back.
        private async Task GrabReleaseAsync(IHttpClient http, BackendInstance sonarr, int seriesId)
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Release + Guid.NewGuid()))).ToLowerInvariant();
            var magnet = $"magnet:?xt=urn:btih:{hash}&dn={Release}";
            var push = new JObject
            {
                ["title"] = Release, ["downloadUrl"] = magnet, ["magnetUrl"] = magnet, ["protocol"] = "torrent", ["indexer"] = ClientName,
                ["publishDate"] = DateTime.UtcNow.ToString("o"), ["size"] = ReleaseSize, ["tvdbId"] = Severance
            };

            var decisions = await Sonarr(http, sonarr, HttpMethod.Post, "release/push", push);
            Log($"[grab] release push {Release}: {decisions?.ToString(Newtonsoft.Json.Formatting.None)}");

            EpisodeHistoryEvent grab = null;

            for (var i = 0; i < Checks; i++)
            {
                grab = (await Mocker.Resolve<ISonarrApi>().GetSeasonHistoryAsync(sonarr.Config, seriesId, Season))
                    .FirstOrDefault(e => string.Equals(e.EventType, EpisodeHistoryEvents.Grabbed, StringComparison.OrdinalIgnoreCase) && e.SourceTitle == Release);

                if (grab != null)
                {
                    break;
                }

                await Task.Delay(CheckEvery);
            }

            Log($"[grab] {sonarr.Name}'s history, read back: {(grab == null ? "no grab" : $"grab {grab.Id} of {grab.SourceTitle} for episode {grab.EpisodeId}, download ID {grab.DownloadId ?? "none"}")}");
            grab.Should().NotBeNull("the pushed release is grabbed through the blackhole client");
        }

        // Every quality the profile allows, in groups or alone.
        private static List<string> Allowed(JToken profile) =>
            profile["items"].SelectMany(i => i["items"] is JArray { Count: > 0 } group ? group.Select(g => (Item: g, Allowed: (bool)i["allowed"])) : new[] { (Item: i, Allowed: (bool)i["allowed"]) })
                .Where(x => x.Allowed && (bool?)x.Item["allowed"] != false)
                .Select(x => (string)x.Item["quality"]?["name"])
                .Where(n => n != null)
                .ToList();

        // Someone else's request for the show: a made-up imported member's, in this run's database only.
        private Request MadeUpRequest(BackendInstance sonarr, int seriesId)
        {
            var owner = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "made-up requester", Status = Requestarr.Core.Users.UserStatus.Imported, Added = DateTime.UtcNow });

            return Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = owner.Id, ContentType = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = Severance, BackendId = sonarr.Id,
                ExternalItemId = seriesId, Seasons = new List<int> { Season }, Status = RequestStatus.Available, Requested = DateTime.UtcNow
            });
        }

        // /replace as the member in their channel: the title from the list as they type, then the card's season, episode
        // and reason, then Replace, which posts the replacement's message in their channel as the bot.
        private async Task<EpisodeFlag> FlagAsync(InteractionDispatcher dispatcher, ulong guild, ulong channel, IGuildUser member, string title, int episode, string reason)
        {
            async Task<RecordingResponder> Send(FakeInteraction interaction)
            {
                var responder = new RecordingResponder();
                await dispatcher.DispatchAsync(interaction.By(member.Id, member.Username).InGuild(guild).InChannel(channel).Build(), responder);
                return responder;
            }

            // A show that just arrived is offered within a minute or so.
            async Task<InteractionChoice> OfferedAsync()
            {
                var typing = Stopwatch.StartNew();

                while (true)
                {
                    var offered = (await Send(FakeInteraction.Autocomplete(ReplaceRoutes.Command, LibraryTitleOption.Name, title))).Suggestions;

                    if (offered.Count > 0 || typing.Elapsed > OfferedWithin)
                    {
                        Log($"[list] \"{title}\" offered after {typing.Elapsed.TotalSeconds:0} s");
                        return offered.Single();
                    }

                    await Task.Delay(CheckEvery);
                }
            }

            var show = await OfferedAsync();
            var card = (await Send(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption(LibraryTitleOption.Name, show.Value))).LastReply;
            card = (await Send(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, Season.ToString()))).LastReply;
            card = (await Send(FakeInteraction.SelectMenu(card.MoreMenus[0].CustomId, episode.ToString()))).LastReply;
            card = (await Send(FakeInteraction.SelectMenu(card.MoreMenus[1].CustomId, reason))).LastReply;
            var pressed = await Send(FakeInteraction.Button(card.Buttons[0].CustomId));

            var flag = Mocker.Resolve<IEpisodeFlagRepository>().All().OrderBy(f => f.Id).Last();
            Log($"[flag] /replace \"{show.Name}\", the card's Season {Season}, episode {episode}, reason {reason}, Replace -> card closed: {pressed.OriginalDeleted}; posted as message {flag.MessageId}");
            pressed.OriginalDeleted.Should().BeTrue();

            return flag;
        }

        private string FeedMessageOf(EpisodeFlag flag) => Mocker.Resolve<Requestarr.Core.Admin.IAdminFeedCardRepository>().Get(flag.FeedCardId.Value).MessageId;

        // The file is gone and Sonarr ran an episode search for it: either way.
        private async Task ReadBackDroppedAsync(IHttpClient http, BackendInstance sonarr, EpisodeFlag flag, EpisodeInfo episode)
        {
            var files = (JArray)await Sonarr(http, sonarr, HttpMethod.Get, $"episodefile?seriesId={flag.SeriesId}");
            var search = await Sonarr(http, sonarr, HttpMethod.Get, $"command/{flag.SearchCommandId}");
            Log($"[flag] S01E{episode.EpisodeNumber:00} in {sonarr.Name}, read back: file {episode.EpisodeFileId} {(files.Any(f => (int)f["id"] == episode.EpisodeFileId) ? "still there" : "gone")}; command {flag.SearchCommandId} {search["name"]} {search["status"]} for episodes {search["body"]?["episodeIds"]?.ToString(Newtonsoft.Json.Formatting.None)}");
            files.Should().NotContain(f => (int)f["id"] == episode.EpisodeFileId);
            ((string)search["name"]).Should().Be("EpisodeSearch");
            search["body"]["episodeIds"].Select(i => (int)i).Should().Contain(episode.Id);
        }

        // S01E01 came from the pushed release: its grab is marked failed, Sonarr's blocklist has the release, and the
        // member's message says it's blocked, and the admins' feed who asked and why. The member now follows the made-up member's request.
        private async Task ReadBackBlockedAsync(IHttpClient http, BackendInstance sonarr, DiscordClientHost host, EpisodeFlag flag, EpisodeInfo episode, ulong channel, ulong adminFeed)
        {
            await ReadBackDroppedAsync(http, sonarr, flag, episode);
            var blocked = await BlocklistAsync(http, sonarr, flag.SeriesId);
            Log($"[flag] {sonarr.Name}'s blocklist, read back: {string.Join(", ", blocked.Select(b => b.Title))}; the flag: {flag.Block}, {flag.BlockedRelease}");
            flag.Block.Should().Be(BlockOutcome.Blocked);
            flag.BlockedRelease.Should().Be(Release);
            blocked.Select(b => b.Title).Should().Equal(Release);

            var message = await Read(host, channel, flag.MessageId);
            var card = await Read(host, adminFeed, FeedMessageOf(flag));
            Log($"[flag] the member's message, read back: \"{Lines(message)}\" buttons {string.Join(", ", Labels(message))}");
            Log($"[flag] the admins' feed, read back: \"{Lines(card)}\"");
            message.Content.Should().StartWith(DiscordText.FlagHeader(FlagState.Searching)).And.Contain("The bad copy is removed and blocked, and a new one is on its way.")
                .And.EndWith(DiscordText.NowFollowing(flag.Show));
            Labels(message).Should().Equal(DiscordText.UnfollowLabel);
            card.Content.Should().Contain("asked to replace").And.Contain($"Why: {ReplaceFeedText.Why(flag)}").And.EndWith("Result: searching");

            var audit = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action is "episode.flag" or "request.subscribe").Select(a => $"{a.Action}: {a.Detail}").ToList();
            Log($"[flag] audit log: {string.Join(" // ", audit)}");
            audit.Should().Contain(a => a.StartsWith("episode.flag:") && a.EndsWith("picture problem. Result: searching")).And.Contain(a => a.StartsWith("request.subscribe:"));
        }

        // S01E02 has no grab in Sonarr's history: its file still goes and it's searched for, nothing more is blocked, and
        // both posts say so. The member follows already, so it says nothing about following.
        private async Task ReadBackNoRecordAsync(IHttpClient http, BackendInstance sonarr, DiscordClientHost host, EpisodeFlag flag, EpisodeInfo episode, ulong channel, ulong adminFeed)
        {
            await ReadBackDroppedAsync(http, sonarr, flag, episode);
            var blocked = await BlocklistAsync(http, sonarr, flag.SeriesId);
            Log($"[flag] {sonarr.Name}'s blocklist, read back: {string.Join(", ", blocked.Select(b => b.Title))}; the flag: {flag.Block}");
            flag.Block.Should().Be(BlockOutcome.NoRecord);
            blocked.Select(b => b.Title).Should().Equal(Release);

            var noRecord = DiscordText.FlagBlockLine(BlockOutcome.NoRecord, sonarr.Name);
            var message = await Read(host, channel, flag.MessageId);
            var card = await Read(host, adminFeed, FeedMessageOf(flag));
            Log($"[flag] the member's message, read back: \"{Lines(message)}\" buttons {Labels(message).Count}");
            Log($"[flag] the admins' feed, read back: \"{Lines(card)}\"");
            message.Content.Should().Contain(noRecord).And.NotContain(DiscordText.NowFollowing(flag.Show));
            Labels(message).Should().BeEmpty();
            card.Content.Should().Contain("Not blocked:");
        }

        // A show nobody requested: the flag records it with no requester, Available and linked to the show, and the
        // member follows it. The message says so with Unfollow, its card for admins says it wasn't requested through Requestarr,
        // and nothing counts against the member.
        private async Task<Request> ReadBackRecordedAsync(DiscordClientHost host, EpisodeFlag flag, IGuildUser member, ulong channel)
        {
            var requests = Mocker.Resolve<IRequestRepository>();
            var user = Mocker.Resolve<IUserManagementService>().FindByDiscordId(member.Id);
            var record = requests.ForTitle(ContentType.Tv, BreakingBad).Single();
            var followers = Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(record.Id).Select(s => s.UserId).ToList();
            var owned = requests.OwnedBy(user.Id).Count;
            Log($"[record] request #{record.Id}, read back: has a requester {record.HasRequester}, {record.Status}, series {record.ExternalItemId}, seasons {string.Join(",", record.Seasons)}; followers {string.Join(",", followers)}; requests owned by {member.Username}: {owned}");
            record.HasRequester.Should().BeFalse();
            record.Status.Should().Be(RequestStatus.Available);
            record.ExternalItemId.Should().Be(flag.SeriesId);
            followers.Should().Equal(user.Id);
            owned.Should().Be(0);

            var message = await Read(host, channel, flag.MessageId);
            var card = Mocker.Resolve<IAdminCards>().CardFor(record).Embeds.Single().Description;
            Log($"[record] the member's message, read back: \"{Lines(message)}\" buttons {string.Join(", ", Labels(message))}");
            Log($"[record] the record's card for admins: \"{card.Replace("\n", " | ")}\"");
            message.Content.Should().EndWith(DiscordText.NowFollowing(flag.Show));
            Labels(message).Should().Equal(DiscordText.UnfollowLabel);
            card.Should().Contain(DiscordText.NotRequested);

            var audit = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action == RequestService.RecordedAction).Select(a => a.Detail).ToList();
            Log($"[record] audit log: {string.Join(" // ", audit)}");
            audit.Should().ContainSingle();

            return record;
        }

        // The availability poll's library check finds the show gone from Sonarr: the record ends as removed, the member is
        // told in their channel, and the audit log says why.
        private async Task ReadBackGoneAsync(DiscordClientHost host, Request record, ulong channel)
        {
            await Mocker.Resolve<AvailabilityService>().CheckAllAsync();
            var closed = Mocker.Resolve<IRequestRepository>().Get(record.Id);

            // Among the newest few: the member's welcome message may be moved below it meanwhile.
            var recent = await ((IMessageChannel)await host.Client.Rest.GetChannelAsync(channel)).GetMessagesAsync(RecentMessages).FlattenAsync();
            var told = recent.Where(m => m.Content.Contains(DiscordText.RequestRemovedStatus(closed))).ToList();
            var audit = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action == RequestService.RemovedAction).Select(a => a.Detail).ToList();
            Log($"[gone] request #{record.Id}, read back: {closed.Status}; the member's channel, read back: {string.Join(" // ", told.Select(m => $"\"{Lines(m)}\""))}; audit log: {string.Join(" // ", audit)}");
            closed.Status.Should().Be(RequestStatus.Removed);
            told.Should().ContainSingle("they're told once").Which.Content.Should().Contain(DiscordText.FinalRemoved);
            audit.Should().ContainSingle().Which.Should().Contain("outside Requestarr");
        }

        // The member asks for the show again: a new request, theirs, sent to Sonarr (TV auto-approve), read back there.
        // Its series in Sonarr goes on the cleanup's list before anything is checked, so a failed check still removes it.
        private async Task RequestAgainAsync(BackendInstance sonarr, IGuildUser member, Request record, List<(int SeriesId, string Name)> shows)
        {
            var user = Mocker.Resolve<IUserManagementService>().FindByDiscordId(member.Id);
            var caller = new RequestCaller(user, false, Actor.Discord(member.Id, member.Username, user.Id), member.Username);
            var result = await Mocker.Resolve<IRequestService>().RequestAsync(caller, ContentType.Tv, BreakingBad, new SeasonChoice(false, new[] { Season }, false));
            var series = await Mocker.Resolve<ISonarrApi>().FindTaggedAsync(sonarr.Config, BreakingBad);

            if (series != null)
            {
                shows.Add((series.Id, "Breaking Bad"));
            }

            Log($"[gone] requested again -> \"{result.Message?.Replace("\n", " | ")}\"; request #{result.Request?.Id} {result.Request?.Status}, owned by the member {result.Request?.OwnerUserId == user.Id}; {sonarr.Name}, read back: {(series == null ? "not there" : $"series {series.Id}")}");
            result.Request.Id.Should().NotBe(record.Id);
            result.Request.Status.Should().Be(RequestStatus.Approved);
            result.Request.OwnerUserId.Should().Be(user.Id);
            series.Should().NotBeNull();
        }

        // The test Sonarr has no indexers: each search ends with nothing found.
        private static async Task WaitForSearchesAsync(IHttpClient http, BackendInstance sonarr, params EpisodeFlag[] flags)
        {
            foreach (var flag in flags)
            {
                for (var i = 0; i < Checks && (string)(await Sonarr(http, sonarr, HttpMethod.Get, $"command/{flag.SearchCommandId}"))["status"] is "queued" or "started"; i++)
                {
                    await Task.Delay(CheckEvery);
                }
            }
        }

        // The check after the searches ended told the member and the admins.
        private async Task ReadBackOutcomeAsync(BackendInstance sonarr, DiscordClientHost host, EpisodeFlag flag, ulong channel, ulong adminFeed)
        {
            var now = Mocker.Resolve<IEpisodeFlagRepository>().Get(flag.Id);
            var message = await Read(host, channel, now.MessageId);
            var card = await Read(host, adminFeed, FeedMessageOf(now));
            Log($"[outcome] flag {now.State}; the member's message, read back: \"{Lines(message)}\"");
            Log($"[outcome] the admins' feed, read back: \"{Lines(card)}\"");
            now.State.Should().Be(FlagState.NotFound);
            message.Content.Should().Contain(DiscordText.FlagHeader(FlagState.NotFound)).And.Contain(DiscordText.FlagStatus(FlagState.NotFound, sonarr.Name, (int)EpisodeFlagService.GiveUpAfter.TotalDays));
            card.Content.Should().Contain("found no other copy");
        }

        private async Task UnfollowAsync(InteractionDispatcher dispatcher, IDiscordGuildGateway gateway, DiscordClientHost host, ulong guild, ulong channel, IGuildUser member, EpisodeFlag flag, Request requested)
        {
            var current = Mocker.Resolve<IEpisodeFlagRepository>().Get(flag.Id);
            var messageId = ulong.Parse(current.MessageId);
            var responder = new RecordingResponder(null, channel, messageId, false);
            await dispatcher.DispatchAsync(FakeInteraction.Button($"{ReplaceRoutes.Unfollow}:{flag.Id}").By(member.Id, member.Username).InGuild(guild).InChannel(channel).OnMessage(messageId).Build(), responder);
            await gateway.EditMessageAsync(channel, messageId, responder.Replies.First());

            var message = await Read(host, channel, current.MessageId);
            var followers = Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(requested.Id).Count;
            Log($"[follow] Unfollow -> \"{responder.LastReply.Content}\"; the message, read back: \"{Lines(message)}\" buttons {Labels(message).Count}; followers of request #{requested.Id}: {followers}");
            followers.Should().Be(0);
            Labels(message).Should().BeEmpty();
            responder.LastReply.Content.Should().Be(DiscordText.NoLongerFollowing(flag.Show));
        }

        // The blocklist entries, the download client and its folders (with the magnet files), each show and its files leave
        // the test Sonarr, and every post this check made goes.
        private async Task CleanUpAsync(IHttpClient http, BackendInstance sonarr, List<(int SeriesId, string Name)> shows, int? clientId, LiveLeftovers leftovers)
        {
            try
            {
                foreach (var (series, name) in shows)
                {
                    var blocked = await BlocklistAsync(http, sonarr, series);

                    foreach (var entry in blocked)
                    {
                        await Sonarr(http, sonarr, HttpMethod.Delete, $"blocklist/{entry.Id}");
                    }

                    await Mocker.Resolve<ISonarrApi>().DeleteItemAsync(sonarr.Config, series);
                    Log($"[cleanup] {name} and its files removed from {sonarr.Name}; blocklist entries removed: {blocked.Count}");
                }

                if (clientId is { } client)
                {
                    await Sonarr(http, sonarr, HttpMethod.Delete, $"downloadclient/{client}");
                    LiveFakeDownload.Run("blackhole", "off");
                    Log($"[cleanup] download client {client} and its folders removed from {sonarr.Name}");
                }

                if (leftovers != null)
                {
                    var (removed, left) = await leftovers.RemoveAsync();
                    Log($"[cleanup] posts removed: {removed}; left: {left}");
                }
            }
            catch (Exception ex)
            {
                Log($"[cleanup] failed: {ex.Message}");
                throw;
            }
        }

        private (DiscordClientHost Host, IDiscordGuildGateway Gateway, InteractionDispatcher Dispatcher) Build(DiscordSettingsStore settings)
        {
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalProposalRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalProposalRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalFlagRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalFlagRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalPromptRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalPromptRepository>());
            Mocker.SetConstant<IEpisodeFlagRepository>(Mocker.Resolve<EpisodeFlagRepository>());
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/tv", SeriesType = "standard", Default = true }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
            Mocker.SetConstant<ITmdbSettingsStore>(new TmdbSettingsStore());
            Mocker.SetConstant<IMetadataService>(Mocker.Resolve<MetadataService>());
            Mocker.SetConstant<IMediaServerConnections>(new Requestarr.Core.Test.Discord.Harness.FakeMediaServers());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IAccessRequestRepository>(Mocker.Resolve<Requestarr.Core.Access.AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IWelcomeGuardRepository>(Mocker.Resolve<Requestarr.Core.Access.WelcomeGuardRepository>());

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            Requestarr.Core.Admin.IAdminCards adminCards = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Admin.IAdminCards>(() => adminCards),
                new Lazy<Requestarr.Core.Access.IAccessRequestService>(() => null),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                new Lazy<IOptionalCommandCheck>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));

            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(guildSetup);
            Mocker.SetConstant<IRequestFeed>(Mocker.Resolve<RequestFeed>());
            adminCards = Mocker.Resolve<Requestarr.Core.Admin.AdminCards>();
            Mocker.SetConstant(adminCards);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            Mocker.UseRequestService();
            Mocker.SetConstant<IEnumerable<IReplaceTarget>>(new IReplaceTarget[] { Mocker.Resolve<EpisodeReplaceTarget>() });
            Mocker.SetConstant<IEpisodeFlagService>(Mocker.Resolve<EpisodeFlagService>());
            Mocker.SetConstant<ISavedLibraryRepository>(Mocker.Resolve<SavedLibraryRepository>());
            Mocker.SetConstant<ILibraryTitles>(Mocker.Resolve<LibraryTitles>());
            Mocker.SetConstant<ILibraryPicker>(Mocker.Resolve<LibraryPicker>());

            var handlers = new IInteractionHandler[] { Mocker.Resolve<AdminConsoleHandler>(), Mocker.Resolve<ReplaceHandler>() };
            return (host, gateway, new InteractionDispatcher(handlers, LogManager.GetLogger("LiveDiscord")));
        }

        private static async Task<JToken> Sonarr(IHttpClient http, BackendInstance sonarr, HttpMethod method, string resource, JToken body = null)
        {
            var request = new HttpRequestBuilder($"{sonarr.Config.Url}/api/v3/{resource}").SetHeader("X-Api-Key", sonarr.Config.ApiKey).Build();
            request.Method = method;

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(body.ToString(Newtonsoft.Json.Formatting.None));
            }

            var content = (await http.ExecuteAsync(request)).Content;

            return string.IsNullOrWhiteSpace(content) ? null : JToken.Parse(content);
        }

        // Sonarr's blocklist for the show: each entry and the release it blocks.
        private static async Task<List<(int Id, string Title)>> BlocklistAsync(IHttpClient http, BackendInstance sonarr, int seriesId) =>
            (await Sonarr(http, sonarr, HttpMethod.Get, $"blocklist?seriesIds={seriesId}&pageSize=50"))?["records"]?
                .Select(r => ((int)r["id"], (string)r["sourceTitle"])).ToList() ?? new List<(int, string)>();

        private static async Task<IMessage> Read(DiscordClientHost host, ulong channel, string messageId) =>
            await ((IMessageChannel)await host.Client.Rest.GetChannelAsync(channel)).GetMessageAsync(ulong.Parse(messageId));

        private static string Lines(IMessage message) => message.Content.Replace("\n", " | ");

        private static List<string> Labels(IMessage message) =>
            message.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().Select(b => b.Label).ToList();

        private static async Task Send(InteractionDispatcher dispatcher, FakeInteraction interaction)
        {
            var built = interaction.Build();
            await dispatcher.DispatchAsync(built, new RecordingResponder(null, built.ChannelId, built.MessageId, false));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
