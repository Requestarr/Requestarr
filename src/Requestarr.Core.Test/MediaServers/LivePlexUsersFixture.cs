using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: Members, then Plex users, against the dev stack's stand-in for plex.tv. Three made-up accounts the test Plex is
    // already shared with (one named as a member is, one nearly, one nobody's) are listed with their suggested member; the
    // two suggested are linked from the page, and the sharing that follows keeps each account's own share: the stand-in
    // made no share and sent no invite, nobody was told of one, and both members read back as linked to that share.
    // Then links are changed and undone, each share read back from the stand-in: an account linked to the wrong member
    // goes to the right one on the same share, unlinked it holds what it held before, and one Requestarr invited has no
    // share left. The server's owner, who isn't anyone here, is listed first and linked to an admin's member and to an
    // ordinary one; access off, suspended, removed and unlinked, everything the stand-in shares reads back unchanged.
    // Downloads are switched for one account at a time, stay as they are while it's linked and unlinked, and are turned off
    // for everyone but the one the stand-in refuses, which is named. Accounts without a name say what's known of them. The
    // check's shares end afterwards, pass or fail. Never runs in CI (ManualTest). Needs the dev stack's Plex up
    // (docker\dev.ps1 -Stack dev up); Discord isn't used.
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LivePlexUsersFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LivePlexUsersFixture : DbTest
    {
        private const string Same = "automated-check-chad";
        private const string Near = "automated-check-zoee";
        private const string Nobody = "automated-check-stranger";
        private const string Invited = "automated-check-invited";
        private const string InvitedEmail = "automated-check@example.com";
        private static readonly Actor Admin = Actor.Web("qa-checks");

        [Test]
        public async Task plex_users_link_to_members_without_an_invite()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            try
            {
                var plexTv = ConnectPlex(out var token, out var serverId);
                var shared = Share(plexTv, token, serverId);
                var members = AddMembers();
                var linked = ListAndLink(members);
                await ReadBackAsync(shared, members, linked);
            }
            finally
            {
                foreach (var account in new[] { Same, Near, Nobody, Invited })
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("username", account);
                }

                Log("[cleanup] the check's shares are gone from the stand-in");
            }
        }

        [Test]
        public async Task links_are_changed_and_undone_and_each_share_ends_as_described()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            try
            {
                var plexTv = ConnectPlex(out var token, out var serverId);
                var share = Share(plexTv, token, serverId)[Same];
                var before = await SharedNowAsync("[before]", Same);
                var members = AddMembers();
                var links = Mocker.Resolve<IMediaServerLinks>();

                Do("[wrong link]", links.Link(members["Chad"], Same, Admin));
                (await SharedNowAsync("[wrong link]", Same)).Libraries.Should().HaveCountGreaterThan(before.Libraries.Count, "the member's movie access adds libraries");

                // The right member has no access to anything, so the account is left with its own.
                AllowMovies(members["Pat"], AccessState.Off);
                Do("[changed]", links.Move(members["Chad"], members["Pat"], Admin));
                var changed = await SharedNowAsync("[changed]", Same);
                changed.Id.Should().Be(share, "the account's own share, nobody invited again");
                changed.Libraries.Should().Equal(before.Libraries);
                links.Of(members["Chad"]).Should().BeNull();
                links.Of(members["Pat"]).Account.Should().Be(Same);

                AllowMovies(members["Pat"], AccessState.AutoApprove);
                await Mocker.Resolve<MediaServerSharing>().SyncAsync(members["Pat"]);
                (await SharedNowAsync("[access given]", Same)).Libraries.Should().HaveCountGreaterThan(before.Libraries.Count);
                Do("[unlinked]", links.Unlink(members["Pat"], Admin));
                var unlinked = await SharedNowAsync("[unlinked]", Same);
                unlinked.Id.Should().Be(share);
                unlinked.Libraries.Should().Equal(before.Libraries, "exactly the libraries they had before linking");
                links.All().Unlinked.Select(a => a.Account).Should().Contain(Same, "back in the list to match");

                Do("[invited]", links.Link(members["Zoë"], Invited, Admin));
                (await SharedNowAsync("[invited]", Invited)).Libraries.Should().NotBeEmpty();
                Do("[invited, unlinked]", links.Unlink(members["Zoë"], Admin));
                (await SharedNowAsync("[invited, unlinked]", Invited)).Id.Should().BeNull("a share Requestarr made ends with the link");
            }
            finally
            {
                foreach (var account in new[] { Same, Near, Nobody, Invited })
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("username", account);
                }

                Log("[cleanup] the check's shares are gone from the stand-in");
            }
        }

        [Test]
        public async Task downloads_are_switched_for_one_person_and_turned_off_for_everyone_past_a_refusal()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            var ours = new[] { Same, Near, Nobody, InvitedEmail };

            try
            {
                var plexTv = ConnectPlex(out var token, out var serverId);
                var shares = Share(plexTv, token, serverId);
                shares[InvitedEmail] = plexTv.Invite(token, serverId, InvitedEmail, plexTv.SectionIds(token, serverId).Values.Take(1).ToList(), false);
                var members = AddMembers();
                var downloads = Mocker.Resolve<MediaServerDownloads>();

                foreach (var account in ours.Except(new[] { Nobody }))
                {
                    Do("[downloads on]", downloads.Set(shares[account], true, Admin));
                }

                (await AllowedAsync("[downloads on]")).Should().BeEquivalentTo(Same, Near, InvitedEmail);
                Mocker.Resolve<PortalServerUsersService>().List().Users.Where(u => u.Downloads == true).Select(u => u.Id).Should().BeEquivalentTo(shares[Same], shares[Near], shares[InvitedEmail]);

                var links = Mocker.Resolve<IMediaServerLinks>();
                Do("[downloads linked]", links.Link(members["Chad"], Same, Admin));
                (await AllowedAsync("[downloads linked]")).Should().Contain(Same);
                Do("[downloads unlinked]", links.Unlink(members["Chad"], Admin));
                (await AllowedAsync("[downloads unlinked]")).Should().Contain(Same);

                await RefuseDownloadsAsync($"?username={Near}");
                var everyone = downloads.TurnOffForEveryone(Admin);
                Log($"[downloads off] {everyone.Message}");
                everyone.Message.Should().Contain("Downloads are off for 2 people.").And.Contain($"Not changed: {Near}:");
                (await AllowedAsync("[downloads off]")).Should().Equal(Near);
            }
            finally
            {
                await RefuseDownloadsAsync(string.Empty);

                foreach (var account in ours)
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("username", account);
                }

                Log("[cleanup] the check's shares are gone from the stand-in");
            }
        }

        private static async Task RefuseDownloadsAsync(string query)
        {
            using var answer = await LivePlexSharingFixture.StandIn.PostAsync("/stand-in/refuse-downloads" + query, null);
            answer.EnsureSuccessStatusCode();
        }

        // The accounts the stand-in lets download now.
        private static async Task<List<string>> AllowedAsync(string step)
        {
            using var read = JsonDocument.Parse(await SharesAsync());
            var allowed = read.RootElement.GetProperty("shares").EnumerateArray().Where(s => s.GetProperty("allowSync").GetString() == "1").Select(s => s.GetProperty("username").GetString()).ToList();
            Log($"{step} may download: {string.Join(", ", allowed)}");

            return allowed;
        }

        [Test]
        public async Task the_servers_owner_is_linked_and_unlinked_and_nothing_on_the_server_changes()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            var nameless = new List<string>();

            try
            {
                var plexTv = ConnectPlex(out var token, out var serverId);
                Share(plexTv, token, serverId);
                nameless.Add(await NamelessAsync("?title=Kids"));
                nameless.Add(await NamelessAsync(string.Empty));
                var members = AddMembers();
                var page = Mocker.Resolve<PortalServerUsersService>();
                var owner = Listed(page.List(), nameless);
                var before = await SharesAsync();

                await OwnerStaysAsAsync(members["Chad"], owner.Username, before);
                await OwnerStaysAsAsync(members["Pat"], owner.Email, before);

                page.List().Users[0].Should().Be(owner, "back in the list, first, and nobody's");
            }
            finally
            {
                foreach (var id in nameless)
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("id", id);
                }

                foreach (var account in new[] { Same, Near, Nobody })
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("username", account);
                }

                Log("[cleanup] the check's shares are gone from the stand-in");
            }
        }

        // The owner, first in the list and nobody's; the accounts without a name last, each saying what's known.
        private static PortalServerUser Listed(PortalServerUsers list, List<string> nameless)
        {
            var owner = list.Users[0];
            var unnamed = list.Users.Where(u => nameless.Contains(u.Id)).Select(u => u.Unnamed).ToList();
            Log($"[owner] {owner.Username}, {owner.Email}: owns the server {owner.OwnsServer}, member suggested {owner.MemberId?.ToString() ?? "none"}");
            Log($"[no name] {string.Join("; ", unnamed)}");

            list.OwnerKnown.Should().BeTrue();
            owner.Should().Match<PortalServerUser>(u => u.OwnsServer && u.Username != "" && u.Email != "" && u.MemberId == null);
            unnamed.Should().BeEquivalentTo("Kids", MediaServerText.InviteNotAccepted);

            return owner;
        }

        // Linked to this member by that name, then everything that changes a share for anyone else.
        private async Task OwnerStaysAsAsync(int member, string name, string before)
        {
            var links = Mocker.Resolve<IMediaServerLinks>();
            Do("[owner linked]", links.Link(member, name, Admin));
            links.Of(member).Owner.Should().NotBeNull();
            await UnchangedAsync("[owner linked]", before);

            AllowMovies(member, AccessState.Off);
            await FollowedAsync("[owner access off]", member, before);
            AllowMovies(member, AccessState.AutoApprove);
            await FollowedAsync("[owner access on]", member, before);
            SetStatus(member, UserStatus.Suspended);
            await FollowedAsync("[owner suspended]", member, before);
            SetStatus(member, UserStatus.Removed);
            await FollowedAsync("[owner removed]", member, before);

            Do("[owner unlinked]", links.Unlink(member, Admin));
            await UnchangedAsync("[owner unlinked]", before);
        }

        private async Task FollowedAsync(string step, int member, string before)
        {
            await Mocker.Resolve<MediaServerSharing>().SyncAsync(member);
            await UnchangedAsync(step, before);
        }

        private static async Task UnchangedAsync(string step, string before)
        {
            var now = await SharesAsync();
            Log($"{step} everything shared on the server: {(now == before ? "unchanged" : "CHANGED")}");
            now.Should().Be(before);
        }

        private static Task<string> SharesAsync() => LivePlexSharingFixture.StandIn.GetStringAsync("/stand-in/shares");

        private static async Task<string> NamelessAsync(string query)
        {
            using var made = await LivePlexSharingFixture.StandIn.PostAsync("/stand-in/nameless" + query, null);
            using var answer = JsonDocument.Parse(await made.Content.ReadAsStringAsync());

            return answer.RootElement.GetProperty("id").GetString();
        }

        private void SetStatus(int memberId, UserStatus status)
        {
            var users = Mocker.Resolve<IRequestarrUserRepository>();
            var user = users.Get(memberId);
            user.Status = status;
            users.Update(user);
        }

        private static void Do(string step, ServiceResult result)
        {
            Log($"{step} {result.Message}");
            result.Success.Should().BeTrue();
        }

        private void AllowMovies(int memberId, AccessState state)
        {
            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(memberId).Single();
            access.State = state;
            Mocker.Resolve<IUserMediaAccessRepository>().Update(access);
        }

        // The account's share as the stand-in holds it: no ID and no libraries once it's gone.
        private static async Task<(string Id, List<string> Libraries)> SharedNowAsync(string step, string account)
        {
            using var read = JsonDocument.Parse(await LivePlexSharingFixture.StandIn.GetStringAsync("/stand-in/shares"));
            var share = read.RootElement.GetProperty("shares").EnumerateArray().Where(s => s.GetProperty("username").GetString() == account).ToList();
            var id = share.SingleOrDefault() is { ValueKind: JsonValueKind.Object } one ? one.GetProperty("id").GetString() : null;
            var libraries = share.SelectMany(s => s.GetProperty("libraries").EnumerateArray()).Select(l => l.GetString()).Order().ToList();
            Log($"{step} {account}: {(id == null ? "no share" : $"share {id}, {string.Join(", ", libraries)}")}");

            return (id, libraries);
        }

        // Signed in at the stand-in with the test Plex picked and its movie library mapped, the way the app's settings do.
        private PlexTv ConnectPlex(out string token, out string serverId)
        {
            UseRealHttp();
            token = LivePlexSharingFixture.SignInAtStandIn(Mocker, out var plexTv);
            var server = plexTv.Servers(token).Single();
            serverId = server.Id;
            var libraries = plexTv.SectionIds(token, server.Id).Keys.Select(key => new PlexLibrary { Key = key, Title = key, Type = ContentType.Movie }).ToList();
            var definition = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Enable = true, Settings = new PlexSettings { AuthToken = token, ServerId = server.Id, Libraries = libraries } };
            var plex = Mocker.Resolve<Plex>();
            plex.Definition = definition;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(definition)).Returns(plex);
            Log($"[plex] signed in at the stand-in, {server.Name} picked, {libraries.Count} libraries shared with movie access");

            return plexTv;
        }

        // The accounts the server already shares, as the admin shared them in Plex before Requestarr and each accepted.
        private static Dictionary<string, string> Share(PlexTv plexTv, string token, string serverId)
        {
            var sections = plexTv.SectionIds(token, serverId).Values.Take(1).ToList();
            var shared = new[] { Same, Near, Nobody }.ToDictionary(a => a, a => plexTv.Invite(token, serverId, a, sections, false));
            LivePlexSharingFixture.AcceptAtStandIn(shared.Keys);
            Log($"[shared] {string.Join(", ", shared.Select(s => $"{s.Key} (share {s.Value})"))}");

            return shared;
        }

        // Onboarded members (a channel and a Discord account each; Discord itself isn't reached), every type allowed.
        private Dictionary<string, int> AddMembers()
        {
            UseRealRepositories();
            var members = new Dictionary<string, int>();

            foreach (var (name, discordName) in new[] { ("Chad", Same), ("Zoë", "automated-check-zoe"), ("Pat", "pat") })
            {
                var user = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = name, Status = UserStatus.Active, PrivateChannelId = (1000 + members.Count).ToString(), Added = DateTime.UtcNow });
                Mocker.Resolve<IUserIdentityRepository>().Insert(new UserIdentity { UserId = user.Id, Provider = UserIdentity.DiscordProvider, ExternalId = (2000 + members.Count).ToString(), Username = discordName, Linked = DateTime.UtcNow });
                Mocker.Resolve<IUserMediaAccessRepository>().Insert(new UserMediaAccess { UserId = user.Id, ContentType = ContentType.Movie, State = AccessState.AutoApprove });
                members[name] = user.Id;
            }

            return members;
        }

        // The page's list, then Link confirmed for the two suggested, as the page sends them.
        private Dictionary<string, int> ListAndLink(Dictionary<string, int> members)
        {
            var page = Mocker.Resolve<PortalServerUsersService>();
            var list = page.List();
            var ours = list.Users.Where(u => u.Username.StartsWith("automated-check-")).ToList();
            Log($"[list] {list.Server} users: {string.Join("; ", ours.Select(u => $"{u.Username} → {Name(members, u.MemberId)} ({u.Match})"))}");

            ours.Single(u => u.Username == Same).Should().Match<PortalServerUser>(u => u.MemberId == members["Chad"] && u.Match == ServerUserMatch.Same);
            ours.Single(u => u.Username == Near).Should().Match<PortalServerUser>(u => u.MemberId == members["Zoë"] && u.Match == ServerUserMatch.Close);
            ours.Single(u => u.Username == Nobody).Should().Match<PortalServerUser>(u => u.MemberId == null && u.Match == ServerUserMatch.None);

            var linked = ours.Where(u => u.MemberId != null).ToDictionary(u => u.Username, u => u.MemberId.Value);

            foreach (var (account, memberId) in linked)
            {
                var result = page.Link(memberId, account, Admin);
                Log($"[link] {account} → {Name(members, memberId)}: {result.Message}");
                result.Success.Should().BeTrue();
            }

            return linked;
        }

        // The stand-in holds the same three shares it had (no new one), nobody was told of an invite, and each member is
        // linked to the share their account already had; the page no longer lists them.
        private async Task ReadBackAsync(Dictionary<string, string> shared, Dictionary<string, int> members, Dictionary<string, int> linked)
        {
            using var read = JsonDocument.Parse(await LivePlexSharingFixture.StandIn.GetStringAsync("/stand-in/shares"));
            var now = read.RootElement.GetProperty("shares").EnumerateArray()
                .Where(s => s.GetProperty("username").GetString()?.StartsWith("automated-check-") == true)
                .ToDictionary(s => s.GetProperty("username").GetString(), s => s.GetProperty("id").GetString());
            Log($"[no invite] the stand-in's shares for the check's accounts: {string.Join(", ", now.Select(s => $"{s.Key} (share {s.Value})"))}");
            now.Should().BeEquivalentTo(shared, "linking keeps each account's own share: none made, nobody invited again");

            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.SendMessageAsync(It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never(), "nobody hears of an invite");

            foreach (var (account, memberId) in linked)
            {
                var link = Mocker.Resolve<IMediaServerAccountRepository>().Find(memberId, MediaServerProvider.Plex);
                Log($"[linked] {Name(members, memberId)}: {link.Username}, share {link.RemoteShareId}, {link.ShareStatus}");
                link.RemoteShareId.Should().Be(shared[account]);
                link.ShareStatus.Should().Be(ShareStatus.Active);
            }

            var left = Mocker.Resolve<PortalServerUsersService>().List().Users.Where(u => u.Username.StartsWith("automated-check-")).Select(u => u.Username).ToList();
            Log($"[list] after linking: {string.Join(", ", left)}");
            left.Should().Equal(Nobody);
        }

        private void UseRealRepositories()
        {
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IMediaServerDirectory>(Mocker.Resolve<MediaServerDirectory>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());
            Mocker.SetConstant<IMediaServerConnections>(Mocker.Resolve<MediaServerConnections>());
            Mocker.SetConstant<IMediaServerLinks>(Mocker.Resolve<MediaServerLinks>());

            // A link is shared as the app does it: the sharing hears of it at once.
            var sharing = Mocker.Resolve<MediaServerSharing>();
            sharing.QuietPeriod = TimeSpan.Zero;
            Mocker.SetConstant(sharing);
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>())).Callback<MediaServerLinkedEvent>(sharing.HandleAsync);
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerUnlinkedEvent>())).Callback<MediaServerUnlinkedEvent>(sharing.HandleAsync);
            Mocker.GetMock<Backends.IBackendService>().Setup(b => b.DefaultAccess(It.IsAny<ContentType>())).Returns(AccessState.Off);
        }

        private static string Name(Dictionary<string, int> members, int? id) => members.FirstOrDefault(m => m.Value == id).Key ?? "nobody";

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
