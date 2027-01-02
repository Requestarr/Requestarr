using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: nobody loses their libraries, against real plex.tv with the two throwaway Plex accounts (PlexTvTestAccounts). The
    // test member is connected to the test server owner already, and is linked with every type off; then access is given,
    // an update's checks run, the link goes by their email and back, a move to another account is refused and then goes through, all access is
    // turned off and on, they're suspended and back, unlinked and linked again, and a share Plex no longer has comes back,
    // also for one an earlier version left failed. After each step what plex.tv shares with them is read back. At the end
    // every share and invite the check made is ended; the accounts stay connected, for the QA stack's share. Discord isn't
    // used. Never runs in CI (ManualTest). Needs the dev stack's test Plex claimed by the test server owner.
    [TestFixture]
    [ManualTest]
    public class LivePlexTvAccessFixture : DbTest
    {
        // An address nobody has (example.com is kept for that), so its invite only ever waits.
        private const string AnotherAccount = "requestarr-check@example.com";

        private const ulong MemberChannel = 1000;
        private const ulong AdminChannel = 3000;
        private static readonly string[] MovieAndTv = { "Movies", "TV Shows", "Anime" };

        private PlexTv _plexTv;
        private Plex _plex;
        private PlexSettings _settings;
        private string _member;
        private MediaServerSharing _sharing;
        private int _user;
        private int _told;

        [Test]
        public async Task nobody_loses_their_libraries_on_plex_tv()
        {
            if (PlexTvTestAccounts.NotReady() is { } why)
            {
                Assert.Ignore(why);
            }

            var serverId = PlexTvTestAccounts.DevServerId();
            if (serverId == null)
            {
                Assert.Ignore("the dev stack's test Plex isn't claimed by the test server owner (docker\\dev.ps1 -Stack dev up)");
            }

            _member = PlexTvTestAccounts.MemberUsername();
            var downloadsBefore = PlexTvTestAccounts.MemberDownloads();
            ConnectPlex(serverId);

            try
            {
                EndEverything();
                AddMember();

                await GivenAccessAsync();
                Updated();
                await ByTheirOtherNameAsync();
                await MovedAsync();
                await OffAndBackAsync();
                await GoneFromPlexAsync();
            }
            finally
            {
                EndEverything();
                if (downloadsBefore is { } before)
                {
                    PlexTvTestAccounts.SetMemberDownloads(before);
                }

                Log($"[cleanup] shares of the dev test Plex left: {_plex.EveryShare().Count}");
            }
        }

        // As beta's member: linked while no type was on, access given later.
        private async Task GivenAccessAsync()
        {
            SetAccess(AccessState.Off);
            await LinkAsync(_member);
            Shared("[access]", "linked with every type off");

            SetAccess(AccessState.NeedsApproval);
            await _sharing.SyncAsync(_user);
            Shared("[access]", "access given", MovieAndTv);
            Posted(MemberChannel).Should().ContainSingle().Which.Should().Contain("They're in your Plex now", "someone connected has nothing to accept");
        }

        // An update from a version before the setup steps marks the share as an invite that may wait, then checks it.
        private void Updated()
        {
            var account = Account();
            (account.ShareStatus, account.SetupFrom) = (ShareStatus.Invited, DateTime.UtcNow);
            Accounts.Update(account);
            _sharing.Execute(new MediaServerInviteCheckCommand());
            _sharing.Execute(new MediaServerShareCheckCommand());
            Shared("[updated]", "after an update", MovieAndTv);
            Account().RemoteShareId.Should().Be(account.RemoteShareId);
        }

        private async Task ByTheirOtherNameAsync()
        {
            var share = Account().RemoteShareId;

            foreach (var (step, name) in new[] { ("by their email", PlexTvTestAccounts.MemberEmail()), ("by their username again", _member) })
            {
                await LinkAsync(name);
                Shared("[other name]", step, MovieAndTv);
                Account().RemoteShareId.Should().Be(share, "it's the same account");
            }
        }

        // Plex refuses a second invite to an address whose first one waits, which the space keeps Requestarr from finding by
        // its name; once that one is gone it takes a new one.
        private async Task MovedAsync()
        {
            var waiting = _plex.Share(AnotherAccount, null, new[] { _settings.Libraries[0].Key }, null);
            await LinkAsync(AnotherAccount + " ");
            Shared("[refused]", "moved to an account Plex refuses", MovieAndTv);
            Account().SharedWith.Should().Be(_member);

            _plex.Share(AnotherAccount, waiting, Array.Empty<string>(), null);
            await LinkAsync(AnotherAccount);
            Shared("[moved]", "moved to an account Plex takes");
            Account().SharedWith.Should().Be(AnotherAccount);

            await LinkAsync(_member);
            Shared("[moved]", "moved back", MovieAndTv);
            _plex.EveryShare().Should().ContainSingle("the other account's invite ended");
        }

        private async Task OffAndBackAsync()
        {
            foreach (var (step, leave, back) in new (string, Action, Action)[]
            {
                ("every type off", () => SetAccess(AccessState.Off), () => SetAccess(AccessState.AutoApprove)),
                ("suspended", () => SetStatus(UserStatus.Suspended), () => SetStatus(UserStatus.Active))
            })
            {
                leave();
                await _sharing.SyncAsync(_user);
                Shared("[off and back]", step);
                back();
                await _sharing.SyncAsync(_user);
                Shared("[off and back]", $"{step}, then back", MovieAndTv);
            }

            var account = Account();
            account.UserId = null;
            Accounts.Update(account);
            _sharing.HandleAsync(new MediaServerUnlinkedEvent(_user));
            Shared("[off and back]", "unlinked");
            await LinkAsync(_member);
            Shared("[off and back]", "linked again", MovieAndTv);
        }

        // The share ended or was made anew in Plex itself, and what Requestarr 0.7.0067 kept of one.
        private async Task GoneFromPlexAsync()
        {
            var stale = Account().RemoteShareId;
            EndEverything();
            var made = _plex.Share(_member, null, new[] { _settings.Libraries[0].Key }, null);
            SetAccess(AccessState.NeedsApproval, ContentType.Music);
            await _sharing.SyncAsync(_user);
            Shared("[gone]", "the share has another ID in Plex", MovieAndTv.Append("Music").ToArray());
            Account().RemoteShareId.Should().Be(made).And.NotBe(stale);

            EndEverything();
            var stuck = Account();
            (stuck.RemoteShareId, stuck.SharedWith, stuck.SharedLibraries, stuck.ShareStatus) = (null, null, new List<string>(), ShareStatus.None);
            stuck.ShareError = "Plex's account service refused the request (400).";
            Accounts.Update(stuck);
            Shared("[gone]", "no share, and an earlier failure");
            _sharing.Execute(new MediaServerShareCheckCommand());
            Shared("[gone]", "the next check", MovieAndTv.Append("Music").ToArray());
            Account().ShareError.Should().BeNull();
        }

        private void Shared(string tag, string step, params string[] libraries) => Shared(tag, step, _told, libraries);

        // What plex.tv shares with the test member now, and how often an admin was told of a failure so far.
        private void Shared(string tag, string step, int told, params string[] libraries)
        {
            _told = told;
            var share = _plex.EveryShare().SingleOrDefault(s => s.IsFor(_member));
            var titles = (share?.Libraries ?? Array.Empty<string>()).Select(k => _settings.Libraries.Single(l => l.Key == k).Title).ToList();
            Log($"{tag} {step}: {(titles.Count == 0 ? "no libraries" : string.Join(", ", titles))}; Requestarr has it as {Account()?.ShareStatus.ToString() ?? "unlinked"}{(Account()?.ShareError is { } error ? $", {error}" : string.Empty)}");

            titles.Should().BeEquivalentTo(libraries);
            Posted(AdminChannel).Should().HaveCount(told);
        }

        private List<string> Posted(ulong channel) =>
            Mocker.GetMock<IDiscordGuildGateway>().Invocations
                .Where(i => i.Method.Name == nameof(IDiscordGuildGateway.SendMessageAsync) && (ulong)i.Arguments[0] == channel)
                .Select(i => ((InteractionReply)i.Arguments[1]).Content)
                .ToList();

        private IMediaServerAccountRepository Accounts => Mocker.Resolve<IMediaServerAccountRepository>();

        private MediaServerAccount Account() => Accounts.Find(_user, MediaServerProvider.Plex);

        private async Task LinkAsync(string username)
        {
            if (Account() is { } account)
            {
                account.Username = username;
                Accounts.Update(account);
            }
            else
            {
                Accounts.Insert(new MediaServerAccount { UserId = _user, Provider = MediaServerProvider.Plex, Username = username, Added = DateTime.UtcNow });
            }

            await _sharing.SyncAsync(_user);
        }

        private void SetAccess(AccessState state, params ContentType[] types)
        {
            var repository = Mocker.Resolve<IUserMediaAccessRepository>();

            foreach (var access in repository.GetForUser(_user).Where(a => types.Length == 0 ? a.ContentType != ContentType.Music : types.Contains(a.ContentType)))
            {
                access.State = state;
                repository.Update(access);
            }
        }

        private void SetStatus(UserStatus status)
        {
            var user = Mocker.Resolve<IRequestarrUserRepository>().Find(_user);
            user.Status = status;
            Mocker.Resolve<IRequestarrUserRepository>().Update(user);
        }

        // On real plex.tv only the checks share this test Plex.
        private void EndEverything()
        {
            foreach (var share in _plex.EveryShare())
            {
                _plexTv.Unshare(_settings.AuthToken, _settings.ServerId, share.Id);
            }
        }

        private void ConnectPlex(string serverId)
        {
            UseRealHttp();
            Mocker.GetMock<IConfigService>().SetupGet(c => c.PlexClientIdentifier).Returns(PlexTvTestAccounts.ClientId);
            _plexTv = Mocker.Resolve<PlexTv>();
            _plexTv.Variable = _ => null;
            Mocker.SetConstant<IPlexTv>(_plexTv);
            Mocker.SetConstant<IPlexServerApi>(Mocker.Resolve<PlexServerApi>());
            _settings = new PlexSettings { AuthToken = PlexTvTestAccounts.OwnerToken, ServerId = serverId, Url = PlexTvTestAccounts.DevPlexUrl };
            _plex = Mocker.Resolve<Plex>();
            _plex.Definition = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Enable = true, Settings = _settings };
            var listed = _plex.RequestAction(MediaServerActions.Libraries, new Dictionary<string, string>());
            _settings.Libraries = ((IEnumerable<PlexLibrary>)listed.GetType().GetProperty("options").GetValue(listed)).ToList();
            var definition = (MediaServerDefinition)_plex.Definition;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(definition)).Returns(_plex);
        }

        private void AddMember()
        {
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.GetMock<IGuildSetupService>().Setup(g => g.GetConfig()).Returns(new DiscordGuildConfig { AdminChannelId = AdminChannel.ToString() });
            _user = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "Test member", Status = UserStatus.Active, PrivateChannelId = MemberChannel.ToString(), Added = DateTime.UtcNow }).Id;

            foreach (var type in ContentTypes.Offered)
            {
                Mocker.Resolve<IUserMediaAccessRepository>().Insert(new UserMediaAccess { UserId = _user, ContentType = type, State = AccessState.Off });
            }

            _sharing = Mocker.Resolve<MediaServerSharing>();
            _sharing.QuietPeriod = TimeSpan.Zero;
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
