using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Help.Admins;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;
using ChannelPermissions = Requestarr.Core.Discord.Gateway.ChannelPermissions;

namespace Requestarr.Core.Test.Discord
{
    // Live: help's cards, one message changed in place in a hidden channel on the dev server (the bot's only), read back from
    // Discord: its text, its buttons, its menu, and the logo on the first card only. Of members' help for someone with
    // everything and of admins' help: every list and the longest guide. Of help for other readers: where it starts. What
    // every guide says is MemberHelpFixture's and AdminHelpFixture's. Nobody is messaged; the channel is removed
    // afterwards, pass or fail.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveHelpFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveHelpFixture
    {
        private static readonly MediaServerHelp Plex = new("Plex", true, PlexHelp.Own);

        private DiscordSocketClient _client;
        private IDiscordGuildGateway _gateway;
        private ulong _channel;
        private ulong _message;

        [Test]
        public async Task helps_cards_are_shown_as_they_are_written()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            try
            {
                await ConnectAsync();
                var everything = new HelpViewer { Server = Plex, HasOldRequests = true, HasSubtitles = true, Versions = new[] { ContentType.Movie, ContentType.Tv }, HasDubOrSub = true, HasTmdb = true };

                await ReadAsync("[everything]", MemberHelp.Book(everything), ListsAndTheLongestGuide);
                await ReadAsync("[another server]", MemberHelp.Book(everything with { Server = new MediaServerHelp("Shelfstream", false, MediaServerOwnHelp.None) }), Start);
                await ReadAsync("[no server]", MemberHelp.Book(everything with { Server = null }), Start);
                await ReadAsync("[tv only]", MemberHelp.Book(everything with { Kinds = new[] { ContentType.Tv } }), Start);
                await ReadAsync("[music only]", MemberHelp.Book(everything with { Kinds = new[] { ContentType.Music } }), Start);

                // What members see is the last page of admins' help: its own first card, with Back.
                var admins = new AdminHelpViewer(everything) { Apps = new[] { "Sonarr", "Radarr", "Lidarr" } };
                await ReadAsync("[admins]", AdminHelp.Book(admins), ListsAndTheLongestGuide);
                await ReadAsync("[admins, no server]", AdminHelp.Book(admins with { Members = everything with { Server = null } }), Start);
            }
            finally
            {
                if (_channel != 0)
                {
                    await _gateway.DeleteChannelAsync(_channel);
                }

                if (_client != null)
                {
                    await _client.StopAsync();
                    await _client.DisposeAsync();
                }

                CommandMentions.Learn(Array.Empty<(string, ulong)>());
                Log("[cleanup] its channel is gone");
            }
        }

        private static IEnumerable<string> ListsAndTheLongestGuide(Dictionary<string, InteractionReply> cards)
        {
            var guides = cards.ToLookup(c => c.Value.Cards.Single().Rows.Any());

            return guides[true].Append(guides[false].MaxBy(c => HelpWalk.Text(c.Value).Length)).Select(c => c.Key);
        }

        private static IEnumerable<string> Start(Dictionary<string, InteractionReply> cards) => new[] { HelpCards.FirstPage, HelpCards.AllGuides };

        private async Task ReadAsync(string reader, HelpBook book, Func<Dictionary<string, InteractionReply>, IEnumerable<string>> read)
        {
            var all = HelpWalk.Cards(book);
            var cards = read(all).ToDictionary(path => path, path => all[path]);

            foreach (var (path, reply) in cards)
            {
                await ShowAsync(reply);
                var shown = await ShownAsync();
                var card = reply.Cards.Single();

                shown.OfType<TextDisplayComponent>().Select(t => t.Content).Should().Equal(
                    new[] { card.Text }.Concat(card.Rows.Select(r => r.Text)).Concat(card.Credit == null ? Array.Empty<string>() : new[] { $"-# {card.Credit.Text}" }), path);
                shown.OfType<ButtonComponent>().Select(b => b.Label).Should().Equal(HelpWalk.Buttons(card).Select(b => b.Label), path);

                var menu = shown.OfType<SelectMenuComponent>().Single();
                menu.Options.Select(o => o.Label).Should().Equal(card.Menu.Options.Select(o => o.Label), path);
                menu.Options.Where(o => o.IsDefault == true).Select(o => o.Value).Should().Equal(card.Menu.Options.Where(o => o.Default).Select(o => o.Value), path);
                shown.OfType<ThumbnailComponent>().Should().HaveCount(card.Credit == null ? 0 : 1, path);
            }

            Log($"{reader} {cards.Count} cards shown and read back; most parts in one: {cards.Max(c => HelpWalk.Parts(DiscordNetResponder.Components(c.Value).Components))} of {DiscordLimits.CardParts}; longest text: {cards.Max(c => HelpWalk.Text(c.Value).Length)} of {DiscordLimits.CardTextLength}");
        }

        // Posted once, then the same message changed, as pressing its buttons does.
        private async Task ShowAsync(InteractionReply reply)
        {
            if (_message == 0)
            {
                _message = await _gateway.SendMessageAsync(_channel, reply);
                return;
            }

            (await _gateway.EditMessageAsync(_channel, _message, reply)).Should().BeTrue();
        }

        // Everything in the message, in order.
        private async Task<IReadOnlyList<IMessageComponent>> ShownAsync()
        {
            var channel = (IMessageChannel)await _client.Rest.GetChannelAsync(_channel);

            return Flat((await channel.GetMessageAsync(_message)).Components).ToList();
        }

        private static IEnumerable<IMessageComponent> Flat(IEnumerable<IMessageComponent> components) => components.SelectMany(c => c switch
        {
            ContainerComponent container => Flat(container.Components),
            ActionRowComponent row => row.Components,
            SectionComponent section => section.Components.Append(section.Accessory),
            _ => new[] { c }
        });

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
            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            _gateway = new DiscordNetGateway(host.Object, settings);
            const ChannelPermissions use = ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory | ChannelPermissions.EmbedLinks;
            _channel = await _gateway.CreateTextChannelAsync("help-check", null, null, new[]
            {
                new PermissionOverwrite(LiveDev.GuildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new PermissionOverwrite(_client.CurrentUser.Id, OverwriteTarget.Member, use, ChannelPermissions.None)
            });

            // The dev bot's own commands, so the cards mention them as people see them.
            var commands = await _client.GetGuild(LiveDev.GuildId).GetApplicationCommandsAsync();
            CommandMentions.Learn(commands.Select(c => (c.Name, c.Id)));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
