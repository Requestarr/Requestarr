using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // The scheduled look at which invites were accepted: no media server says so by itself.
    public class MediaServerInviteCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // What a member does in the media server's own apps once they're in: a title, the steps, and links they open.
    public record MediaServerSetup(string Title, string Steps, IReadOnlyList<MediaServerSetupLink> Links)
    {
        public List<InteractionButton> Buttons() => Links.Select(l => new InteractionButton { Label = l.Label, Url = l.Url }).ToList();
    }

    public record MediaServerSetupLink(string Label, string Url);

    // Posts a member the server's setup steps in their own channel, once, when their invite was accepted. The account is
    // Active only after they're posted, so an invite accepted while the bot was off gets them when it's back.
    public interface IMediaServerInvites
    {
        // Called with the shares held still (MediaServerSharing).
        Task CheckAsync();
    }

    public class MediaServerInvites : IMediaServerInvites
    {
        // A channel that can't be posted in is tried again for this long.
        private static readonly TimeSpan TriedFor = TimeSpan.FromDays(1);

        // When posting to an account's member first failed.
        private readonly Dictionary<int, DateTime> _failing = new();

        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestarrUserRepository _users;
        private readonly IMediaServerFactory _servers;
        private readonly IDiscordGuildGateway _gateway;
        private readonly Logger _logger;

        public MediaServerInvites(IMediaServerAccountRepository accounts, IRequestarrUserRepository users, IMediaServerFactory servers, IDiscordGuildGateway gateway, Logger logger)
        {
            _accounts = accounts;
            _users = users;
            _servers = servers;
            _gateway = gateway;
            _logger = logger;
        }

        public async Task CheckAsync()
        {
            // The server is asked only while somebody's invite waits. Someone suspended meanwhile gets the steps once they're back.
            var waiting = _accounts.Linked().Where(a => a.ShareStatus == ShareStatus.Invited && a.HasOwnShare() && IsActive(a)).ToList();

            if (waiting.Count == 0 || !_gateway.IsConnected)
            {
                return;
            }

            foreach (var invites in waiting.GroupBy(a => a.Provider))
            {
                if (_servers.Connected(invites.Key) is { } server)
                {
                    await CheckAsync(server, invites);
                }
            }
        }

        private bool IsActive(MediaServerAccount account) => _users.Find(account.UserId.Value)?.Status == UserStatus.Active;

        private async Task CheckAsync(IMediaServer server, IEnumerable<MediaServerAccount> invites)
        {
            IReadOnlyList<MediaServerShare> shares;

            try
            {
                shares = server.Shares();
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "Could not ask {0} which invites were accepted; trying again soon", server.Provider);
                return;
            }

            foreach (var account in invites)
            {
                var share = shares.FirstOrDefault(s => s.Id == account.RemoteShareId) ?? shares.LastOrDefault(s => s.IsFor(account.SharedWith));

                if (share?.Accepted is { } accepted && await IsDoneAsync(server, account, share, accepted))
                {
                    _failing.Remove(account.Id);
                    account.ShareStatus = ShareStatus.Active;
                    account.SetupFrom = null;
                    _accounts.SetFields(account, a => a.ShareStatus, a => a.SetupFrom);
                }
            }
        }

        // Whether nothing is left to post: the steps are, there are none for this member, or their channel never took them.
        private async Task<bool> IsDoneAsync(IMediaServer server, MediaServerAccount account, MediaServerShare share, DateTime accepted)
        {
            // Accepted before the steps came: no news to them.
            if (accepted < account.SetupFrom)
            {
                return true;
            }

            if (!ulong.TryParse(_users.Find(account.UserId.Value)?.PrivateChannelId, out var channel) || server.Setup(share.Libraries) is not { } setup)
            {
                return true;
            }

            try
            {
                await _gateway.SendMessageAsync(channel, new InteractionReply { Content = $"**{setup.Title}**\n{setup.Steps}", Buttons = setup.Buttons() });
                return true;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post the {0} setup steps in channel {1}", server.Provider, channel);
                _failing.TryAdd(account.Id, DateTime.UtcNow);

                return _failing[account.Id] + TriedFor <= DateTime.UtcNow;
            }
        }
    }
}
