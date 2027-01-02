using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Admin;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Qa;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;
using UserStatus = Requestarr.Core.Users.UserStatus;

namespace Requestarr.Core.Test.Requests
{
    // Live: the three channel groups and the members' feed on the dev server, under this lane's own names. A new install's
    // layout is read back; then the channels are put back the way the version before had them, with messages in them and
    // an admin feed naming who asked, and updated: the same layout, every message kept, the old feed gone. What the test
    // member's account can see and post in is Discord's own answer for it, with no role, as a member and as someone
    // blocked. Then a made-up person's show goes through the feed: its card, Follow pressed as the test member (through
    // the test harness: a user account is never automated), the update in the test member's channel, and the
    // admins' card about one of its episodes: none while another copy may still come, and gone once one does. Then a ready season, movie and album: followed and left again, each kind
    // of news a follower gets, and a card from before the update drawn again. Everything made here is removed
    // afterwards, pass or fail, and the running dev stack isn't touched.
    //   set -a; . docker/secrets.env; set +a; export QA_CHECKS_LANE=lane1-
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveMemberFeedFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveMemberFeedFixture : DbTest
    {
        private const string Requester = "Someone Else";
        private const int BackendId = 1;
        private const string OldAnnouncement = "An announcement from before the update";

        private DiscordSocketClient _client;
        private IDiscordGuildGateway _gateway;
        private IGuildSetupService _setup;
        private ulong _discordId;
        private RequestarrUser _member;
        private ulong _memberChannel;
        private int _requesterId;
        private Request _movie;

        [Test]
        public async Task members_get_a_feed_in_a_group_of_its_own_and_can_follow_from_it()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            ChannelLayout.CheckLane.Should().NotBeEmpty("without a lane's names it would move the dev stack's own channels");

            try
            {
                await ConnectAsync();
                await RemoveLayoutAsync();
                UseServices();
                await _setup.EnsureAsync();
                await LayoutAsync("[new install]");
                await OnboardAsync();
                await UpdateAsync();
                await VisibilityAsync();
                var show = await FollowAsync();
                await FollowReadyAsync(show);
                await RedrawnAsync();
            }
            finally
            {
                await CleanAsync();
            }
        }

        private DiscordGuildConfig Config => _setup.GetConfig();

        private async Task ConnectAsync()
        {
            var ready = new TaskCompletionSource();
            _client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
            _client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            await _client.LoginAsync(TokenType.Bot, LiveDev.Token);
            await _client.StartAsync();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));

            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            Mocker.SetConstant(host.Object);
            _gateway = new DiscordNetGateway(host.Object, settings);
            Mocker.SetConstant(_gateway);
        }

        private void UseServices()
        {
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<IRemovalProposalRepository>(Mocker.Resolve<RemovalProposalRepository>());
            Mocker.SetConstant<IRemovalFlagRepository>(Mocker.Resolve<RemovalFlagRepository>());
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.GetMock<IBackendService>().Setup(b => b.EverConnected(It.IsAny<ContentType>())).Returns(true);
            _setup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(_setup);
            Mocker.SetConstant<IRequestFeed>(Mocker.Resolve<RequestFeed>());
            Mocker.SetConstant<IAdminCards>(Mocker.Resolve<AdminCards>());
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.UseRequestService();
        }

        // The three groups in their order and what's in each, as Discord lists them.
        private async Task LayoutAsync(string step)
        {
            var channels = await ChannelsAsync();
            var groups = channels.OfType<ICategoryChannel>().OrderBy(c => c.Position).ToList();
            groups.Select(g => g.Name).Should().Equal(ChannelLayout.AdminCategoryName, ChannelLayout.InfoCategoryName, ChannelLayout.UsersCategoryName);

            foreach (var group in groups)
            {
                Log($"{step} {group.Name}: {string.Join(", ", In(channels, group).Select(c => "#" + c.Name))}");
            }

            In(channels, groups[0]).Select(c => c.Name).Should().Equal(ChannelLayout.AdminChannelName, ChannelLayout.AdminFeedChannelName, ChannelLayout.AdminUpdatesChannelName);
            In(channels, groups[1]).Select(c => c.Id.ToString()).Should().Equal(Config.WelcomeChannelId, Config.AnnouncementsChannelId, Config.MemberFeedChannelId, Config.BugReportsChannelId, Config.BlockedChannelId);
            In(channels, groups[2]).Select(c => c.Id).Should().Equal(_memberChannel == 0 ? Array.Empty<ulong>() : new[] { _memberChannel });
        }

        private async Task OnboardAsync()
        {
            var members = await (await _client.Rest.GetGuildAsync(LiveDev.GuildId)).GetUsersAsync().FlattenAsync();
            var target = LiveTestMembers.Pick(members)[0];
            _discordId = target.Id;
            _memberChannel = await _gateway.CreateTextChannelAsync(
                ChannelLayout.UserChannelName(target.Username),
                ulong.Parse(Config.RequestCategoryIds.Single()),
                ChannelLayout.UserChannelTopic(target.Username),
                ChannelLayout.UserChannel(LiveDev.GuildId, _client.CurrentUser.Id, _setup.AdminRoleId, _discordId, false));
            _member = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = target.Username, Status = UserStatus.Active, PrivateChannelId = _memberChannel.ToString(), Added = DateTime.UtcNow });
            Mocker.Resolve<IUserIdentityRepository>().Insert(new UserIdentity { UserId = _member.Id, Provider = UserIdentity.DiscordProvider, ExternalId = _discordId.ToString(), Username = target.Username, Linked = DateTime.UtcNow });

            foreach (var type in new[] { ContentType.Tv, ContentType.Movie, ContentType.Music })
            {
                Mocker.Resolve<IUserMediaAccessRepository>().Insert(new UserMediaAccess { UserId = _member.Id, ContentType = type, State = AccessState.NeedsApproval });
            }
        }

        // The layout of the version before, with the messages it would have, then the update's first start.
        private async Task UpdateAsync()
        {
            var config = Config;
            var usersGroup = ulong.Parse(config.RequestCategoryIds.Single());
            var kept = new[] { config.WelcomeChannelId, config.AnnouncementsChannelId, config.BugReportsChannelId, config.BlockedChannelId }.Select(ulong.Parse).ToList();

            foreach (var channel in kept)
            {
                await _gateway.MoveChannelAsync(channel, usersGroup);
            }

            await _gateway.DeleteChannelAsync(ulong.Parse(config.MemberFeedChannelId));
            await _gateway.DeleteChannelAsync(ulong.Parse(config.InfoCategoryId));
            var oldFeed = await _gateway.CreateTextChannelAsync(ChannelLayout.FeedChannelName, ulong.Parse(config.AdminCategoryId), null, ChannelLayout.Group(LiveDev.GuildId, _client.CurrentUser.Id, _setup.AdminRoleId));
            await _gateway.SendMessageAsync(oldFeed, new InteractionReply { Content = $"{Requester} asked for a title", Quiet = true });
            var announcement = await _gateway.SendMessageAsync(kept[1], new InteractionReply { Content = OldAnnouncement, Quiet = true });
            config.FeedChannelId = oldFeed.ToString();
            config.MemberFeedChannelId = null;
            config.InfoCategoryId = null;
            Mocker.Resolve<IDiscordGuildConfigRepository>().Upsert(config);
            Log($"[before] two groups, #{ChannelLayout.FeedChannelName} for admins with a message naming who asked");

            await _setup.EnsureAsync();

            await LayoutAsync("[updated]");
            new[] { Config.WelcomeChannelId, Config.AnnouncementsChannelId, Config.BugReportsChannelId, Config.BlockedChannelId }.Select(ulong.Parse).Should().Equal(kept, "moved, not made again");
            (await MessagesAsync(kept[1])).Should().ContainSingle(m => m.Id == announcement && m.Content == OldAnnouncement);
            (await ChannelsAsync()).Should().NotContain(c => c.Id == oldFeed, "the old feed names who asked");
            (await MessagesAsync(ulong.Parse(Config.MemberFeedChannelId))).Should().BeEmpty();
            Log("[updated] the same channels, their messages kept; the admins' feed is gone and the members' starts empty");
        }

        // Each channel, as the test member's account sees it: with neither role, as a member, and as someone blocked.
        private async Task VisibilityAsync()
        {
            var membersRole = ulong.Parse(Config.MembersRoleId);
            var blockedRole = ulong.Parse(Config.BlockedRoleId);
            var info = new[] { ChannelLayout.AnnouncementsChannelName, ChannelLayout.FeedChannelName, QaText.BugReportsChannelName };
            var own = ChannelLayout.UserChannelName(_member.DisplayName);

            // Not a member yet: they have no channel of their own.
            await _gateway.SetChannelOverwritesAsync(_memberChannel, ChannelLayout.Group(LiveDev.GuildId, _client.CurrentUser.Id, _setup.AdminRoleId));
            await SeesAsync("not a member", new[] { ChannelLayout.WelcomeChannelName }, Array.Empty<string>());

            await _gateway.AddRoleToMemberAsync(_discordId, blockedRole);
            await SeesAsync("blocked", new[] { ChannelLayout.BlockedChannelName }, Array.Empty<string>());
            await _gateway.RemoveRoleFromMemberAsync(_discordId, blockedRole);

            await _gateway.AddRoleToMemberAsync(_discordId, membersRole);
            await _gateway.SetChannelOverwritesAsync(_memberChannel, ChannelLayout.UserChannel(LiveDev.GuildId, _client.CurrentUser.Id, _setup.AdminRoleId, _discordId, false));
            await SeesAsync("a member", info.Append(ChannelLayout.WelcomeChannelName).Append(own).ToArray(), new[] { own });
        }

        private async Task SeesAsync(string who, string[] seen, string[] posts)
        {
            var guild = await _client.Rest.GetGuildAsync(LiveDev.GuildId);
            var account = await guild.GetUserAsync(_discordId);
            var channels = (await ChannelsAsync()).OfType<ITextChannel>().ToList();
            var visible = channels.Where(c => account.GetPermissions(c).ViewChannel).Select(c => c.Name).ToList();
            var open = channels.Where(c => account.GetPermissions(c) is { ViewChannel: true, SendMessages: true }).Select(c => c.Name).ToList();
            Log($"[visibility] {who} sees {string.Join(", ", visible.Select(c => "#" + c))}; can post in {(open.Any() ? string.Join(", ", open.Select(c => "#" + c)) : "none")}");
            visible.Should().BeEquivalentTo(seen);
            open.Should().BeEquivalentTo(posts);
        }

        // Someone else's show: its card, followed, stopped and followed again as the test member, then its episodes come.
        private async Task<Request> FollowAsync()
        {
            _requesterId = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = Requester, Status = UserStatus.Active, Added = DateTime.UtcNow }).Id;
            var request = await ApprovedAsync(new Request { Title = "Severance", Year = 2022, TvdbId = 371980, ContentType = ContentType.Tv, Seasons = new List<int> { 1 }, ExternalItemId = 1 });
            var requests = Mocker.Resolve<IRequestService>();
            var posted = await CardAsync(request, "approved");

            await requests.ApplyProgressAsync(request, new ProgressSnapshot(false, Array.Empty<int>(), DownloadProgress.Downloading, null, null) { Have = 4, Total = 10 });
            (await CardAsync(request, "downloading")).Embeds.Single().Description.Should().Be("TV · Downloading, 4 of 10 episodes");

            await FollowAndStopAsync(posted, "Severance (2022)");
            await PressAsync(posted);

            await TroubleAsync(request.Id);

            request = requests.Find(request.Id);
            await requests.ApplyProgressAsync(request, new ProgressSnapshot(true, new[] { 1 }, DownloadProgress.Imported, null, null) { Have = 10, Total = 10, Episodes = new[] { Request.EpisodeKey(1, 1) } });
            (await CardAsync(request, "ready")).Id.Should().Be(posted.Id, "one card, edited where it is");

            var update = (await MessagesAsync(_memberChannel)).Should().ContainSingle().Subject;
            Log($"[follow] in the test member's channel: \"{update.Content.Replace("\n", " | ")}\"");
            update.Content.Should().Contain($"<@{_discordId}>").And.Contain("Severance");

            return requests.Find(request.Id);
        }

        // One episode's download fails while the others go on. Nobody hears of it while another copy may still come; then the
        // admins get one card that names it, gone once another copy is on its way, as is one an earlier version left.
        private async Task TroubleAsync(int requestId)
        {
            var missing = Enumerable.Range(5, 6).Select(e => new MissingPart(e, $"S1E{e}", 1)).ToList();
            var queue = missing.Select(m => Downloading(m, "first")).ToList();
            queue[0] = queue[0] with { Status = "failed", TrackedState = "failedPending", Message = "Unpacking failed" };
            var failed = DateTime.UtcNow;

            await LookAsync(requestId, missing, queue, failed);
            (await AdminCardsAsync("just failed")).Should().BeEmpty();

            await LookAsync(requestId, missing, queue, failed + DownloadJudge.ReplaceWithin);
            var card = (await AdminCardsAsync("nothing else came")).Should().ContainSingle().Subject;
            card.Embeds.Single().Description.Should().StartWith($"{DiscordText.FinalDownloadFailed}: S1E5 (Unpacking failed)");
            Buttons(card).Should().NotBeEmpty();

            var leftOver = new InteractionReply { Embeds = Mocker.Resolve<IAdminCards>().CardFor(Mocker.Resolve<IRequestRepository>().Get(requestId)).Embeds };
            await _gateway.SendMessageAsync(ulong.Parse(Config.AdminChannelId), leftOver);
            Mocker.Resolve<AdminCards>().HandleAsync(new DiscordReadyEvent());
            (await AdminCardsAsync("an old card was left behind, then a start")).Should().ContainSingle().Which.Id.Should().Be(card.Id);

            queue.Add(Downloading(missing[0], "another"));
            await LookAsync(requestId, missing, queue, failed + DownloadJudge.ReplaceWithin);
            (await AdminCardsAsync("another copy is on its way")).Should().BeEmpty();
        }

        private static QueueEntry Downloading(MissingPart part, string download) =>
            new(1, "Release", "downloading", "ok", "downloading", 1000, 600, null) { PartId = part.Id, DownloadId = $"{download}-{part.Id}" };

        private async Task LookAsync(int requestId, IReadOnlyList<MissingPart> missing, IReadOnlyList<QueueEntry> queue, DateTime now)
        {
            var requests = Mocker.Resolve<IRequestService>();
            var request = requests.Find(requestId);
            await requests.ApplyProgressAsync(request, DownloadJudge.Judge(request, missing, queue, Array.Empty<EpisodeHistoryEvent>(), Array.Empty<int>(), now) with { Have = 4, Total = 10 });
        }

        // A ready season, movie and album: each followed and left again, then the news of each kind, one message each.
        private async Task FollowReadyAsync(Request show)
        {
            var requests = Mocker.Resolve<IRequestService>();
            var showCard = await CardAsync(show, "ready season");
            (await PressAsync(showCard)).Should().Be(DiscordText.FeedNotFollowing("Severance (2022)"), "it was followed while it downloaded");
            await FollowAndStopAsync(showCard, "Severance (2022)");
            await PressAsync(showCard);

            _movie = await ReadyAsync(new Request { Title = "Dune", Year = 2021, TmdbId = 438631, ContentType = ContentType.Movie, ExternalItemId = 2 });
            var album = await ReadyAsync(new Request { Title = "Radiohead", TmdbId = 1, ContentType = ContentType.Music, ExternalItemId = 3, Seasons = new List<int> { 1 }, Albums = new List<RequestAlbum> { new() { Key = 1, Title = "Kid A", Year = 2000 } } });
            await FollowAndStopAsync(await CardAsync(album, "ready album"), album.Label);
            var movieCard = await CardAsync(_movie, "ready movie");
            await FollowAndStopAsync(movieCard, "Dune (2021)");
            await PressAsync(movieCard);

            var newSeason = new ProgressSnapshot(true, new[] { 1 }, DownloadProgress.Imported, null, null) { Have = 10, Total = 10, Episodes = new[] { Request.EpisodeKey(1, 1), Request.EpisodeKey(2, 1), Request.EpisodeKey(2, 2) } };
            await NewsAsync("a new season", DiscordText.NewEpisodes(2), async () => await requests.ApplyProgressAsync(requests.Find(show.Id), newSeason));
            await NewsAsync("an upgrade", "is now 4K", () => requests.TellFollowersAsync(BackendId, 2, _requesterId, UpgradeText.Finished("Dune (2021)", "4K")));
            await NewsAsync("a replacement", "The new version is ready.", () => requests.TellFollowersAsync(BackendId, 2, _requesterId, DiscordText.NewCopyIn("Dune (2021)", null)));
            await NewsAsync("a removal", DiscordText.FinalRemoved, () => requests.ApplyRemovalAsync(requests.Find(show.Id), null, null, Array.Empty<int>()));
        }

        // A card as the version before left it, without the button: drawn again where it is.
        private async Task RedrawnAsync()
        {
            var card = await CardAsync(_movie, "before the update");
            var requests = Mocker.Resolve<IRequestRepository>();
            var request = requests.Get(_movie.Id);
            var before = RequestCards.FeedCard(request);
            before.Buttons.Clear();
            var feed = ulong.Parse(Config.MemberFeedChannelId);
            await _gateway.EditMessageAsync(feed, card.Id, before);
            Buttons((await MessagesAsync(feed)).Single(m => m.Id == card.Id)).Should().BeEmpty();
            var count = (await MessagesAsync(feed)).Count;
            request.FeedCardDue = true;
            requests.SetFields(request, r => r.FeedCardDue);

            await Mocker.Resolve<IRequestFeed>().CatchUpAsync();

            (await CardAsync(request, "after the update")).Id.Should().Be(card.Id);
            (await MessagesAsync(feed)).Should().HaveCount(count, "nothing is posted again");
        }

        private async Task<Request> ApprovedAsync(Request request)
        {
            request.OwnerUserId = _requesterId;
            request.BackendId = BackendId;
            request.Status = RequestStatus.Approved;
            request.Requested = DateTime.UtcNow;
            request.Decided = DateTime.UtcNow;
            request = Mocker.Resolve<IRequestRepository>().Insert(request);
            await Mocker.Resolve<IRequestFeed>().UpdateAsync(request);

            return request;
        }

        private async Task<Request> ReadyAsync(Request request)
        {
            request = await ApprovedAsync(request);
            var requests = Mocker.Resolve<IRequestService>();
            await requests.ApplyProgressAsync(requests.Find(request.Id), new ProgressSnapshot(true, request.Seasons, DownloadProgress.Imported, null, null));

            return requests.Find(request.Id);
        }

        private async Task FollowAndStopAsync(IMessage card, string title)
        {
            (await PressAsync(card)).Should().Be(DiscordText.FeedFollowing(title));
            (await PressAsync(card)).Should().Be(DiscordText.FeedNotFollowing(title));
        }

        // One new message in the test member's channel, mentioning them and naming nobody else.
        private async Task NewsAsync(string what, string expected, Func<Task> happens)
        {
            var before = (await MessagesAsync(_memberChannel)).Select(m => m.Id).ToList();
            await happens();
            var news = (await MessagesAsync(_memberChannel)).Where(m => !before.Contains(m.Id)).Should().ContainSingle(what).Subject;
            Log($"[follow] {what}: \"{news.Content.Replace("\n", " | ")}\"");
            news.Content.Should().Contain($"<@{_discordId}>").And.Contain(expected).And.NotContain(Requester);
        }

        // A request's card in the feed as Discord has it: silent, mentioning and naming nobody, with Follow.
        private async Task<IMessage> CardAsync(Request request, string when)
        {
            var id = Mocker.Resolve<IRequestRepository>().Get(request.Id).FeedMessageId;
            var card = (await MessagesAsync(ulong.Parse(Config.MemberFeedChannelId))).Should().ContainSingle(m => m.Id.ToString() == id).Subject;
            var embed = card.Embeds.Single();
            Log($"[feed] {when}: \"{embed.Title}\" \"{embed.Description}\" buttons [{string.Join(", ", Buttons(card).Select(b => b.Label))}]");
            Buttons(card).Should().ContainSingle(b => b.Label == DiscordText.FeedFollowLabel);
            card.Content.Should().BeEmpty();
            card.MentionedUserIds.Should().BeEmpty();
            card.Flags.Should().HaveFlag(MessageFlags.SuppressNotification);
            $"{embed.Title}{embed.Description}{embed.Footer}{embed.Author}{string.Concat(embed.Fields)}".Should().NotContain(Requester).And.NotContain(_member.DisplayName);
            return card;
        }

        private async Task<IReadOnlyList<IMessage>> AdminCardsAsync(string when)
        {
            var cards = (await MessagesAsync(ulong.Parse(Config.AdminChannelId))).Where(m => m.Embeds.Any()).ToList();
            var described = cards.Select(c => $"\"{c.Embeds.Single().Title}\" \"{c.Embeds.Single().Description?.Replace("\n", " | ")}\" buttons [{string.Join(", ", Buttons(c).Select(b => b.Label))}]");
            Log($"[admin card] {when}: {(cards.Count == 0 ? "none" : string.Join("; ", described))}");
            return cards;
        }

        private async Task<string> PressAsync(IMessage card)
        {
            var dispatcher = new InteractionDispatcher(new IInteractionHandler[] { Mocker.Resolve<FeedHandler>() }, NLog.LogManager.GetLogger("LiveDiscord"));
            var built = FakeInteraction.Button(Buttons(card).Single().CustomId).By(_discordId).InGuild(LiveDev.GuildId).InChannel(ulong.Parse(Config.MemberFeedChannelId)).Build();
            var responder = new RecordingResponder(null, built.ChannelId, built.MessageId, false);
            await dispatcher.DispatchAsync(built, responder);
            Log($"[follow] pressed as the test member: \"{responder.LastReply.Content}\"");
            responder.LastReply.Ephemeral.Should().BeTrue("only whoever pressed sees it");
            return responder.LastReply.Content;
        }

        private static List<ButtonComponent> Buttons(IMessage message) =>
            message.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();

        // This lane's channels and groups, as Discord has them now.
        private async Task<IReadOnlyList<IGuildChannel>> ChannelsAsync() =>
            (await ServerChannelsAsync()).Where(c => IsThisLanes(c.Name)).ToList();

        private async Task<IReadOnlyList<IGuildChannel>> ServerChannelsAsync() =>
            (await (await _client.Rest.GetGuildAsync(LiveDev.GuildId)).GetChannelsAsync()).ToList<IGuildChannel>();

        private static List<ITextChannel> In(IEnumerable<IGuildChannel> channels, ICategoryChannel group) =>
            channels.OfType<ITextChannel>().Where(c => c.CategoryId == group.Id).OrderBy(c => c.Position).ThenBy(c => c.Id).ToList();

        // Oldest first.
        private async Task<IReadOnlyList<IMessage>> MessagesAsync(ulong channel) =>
            (await ((IMessageChannel)await _client.Rest.GetChannelAsync(channel)).GetMessagesAsync(50).FlattenAsync()).OrderBy(m => m.Id).ToList();

        // Every channel, group and role with this lane's names, at the start too: a new install finds none, and the lane's
        // earlier checks leave theirs. The roles leave the test member with them.
        private async Task RemoveLayoutAsync()
        {
            foreach (var channel in (await ChannelsAsync()).OrderBy(c => c is ICategoryChannel))
            {
                await channel.DeleteAsync();
            }

            foreach (var role in new[] { ChannelLayout.MembersRoleName, ChannelLayout.BlockedRoleName })
            {
                if (await _gateway.FindRoleAsync(role) is { } id)
                {
                    await _gateway.DeleteRoleAsync(id);
                }
            }

            var guild = _client.GetGuild(LiveDev.GuildId);
            await LiveLeftovers.GoneAsync(() => Task.FromResult(!guild.Channels.Any(c => IsThisLanes(c.Name)) && !guild.Roles.Any(r => IsThisLanes(r.Name))));
        }

        private static bool IsThisLanes(string name) => name.StartsWith(ChannelLayout.CheckLane, StringComparison.OrdinalIgnoreCase);

        private async Task CleanAsync()
        {
            if (_client == null)
            {
                return;
            }

            await RemoveLayoutAsync();
            Log($"[cleanup] this check's channels left on the server: {(await ChannelsAsync()).Count}");
            Log($"[cleanup] every channel on the server now: {string.Join(", ", (await ServerChannelsAsync()).Where(c => c is not ICategoryChannel).Select(c => c.Name).Order())}");
            await _client.StopAsync();
            await _client.DisposeAsync();
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
