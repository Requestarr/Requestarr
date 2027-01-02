using System;
using System.Linq;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Discord.Waiting
{
    // A search or a card a member still has to pick or press something on, in the channel it's shown in.
    public class OpenCard : ModelBase
    {
        public string ChannelId { get; set; }
        public string MessageId { get; set; }

        // Only the member sees it: Discord lets it be changed only through the press or command that showed it.
        public bool IsPrivate { get; set; }
        public DateTime LastPress { get; set; }

        // Nothing was pressed on it for a while: its edge is gray, and updates no longer wait for it. It still works.
        public bool IsLeft { get; set; }

        // The card as it's shown, so its edge can change color in place.
        public string Shown { get; set; }
    }

    public interface IOpenCardRepository : IBasicRepository<OpenCard>
    {
    }

    public class OpenCardRepository : BasicRepository<OpenCard>, IOpenCardRepository
    {
        public OpenCardRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    // How a message waiting for the member looks: a pink edge, which nothing else in Requestarr has, and a gray one once
    // it's been left.
    public static class OpenCardLook
    {
        public const uint Color = 0xEB459E;
        public const uint LeftColor = 0x95A5A6;

        // A text with its menus and buttons, in a box of its own.
        public static InteractionReply Box(string text, InteractionReply controls) => new()
        {
            Ephemeral = controls.Ephemeral,
            IsOpen = true,
            Cards = { new InteractionCard { Color = Color, Text = text, Menu = controls.SelectMenu, MoreMenus = controls.MoreMenus, Buttons = controls.Buttons } }
        };

        // What was in a box and no longer waits for anything: the same words with no box, as a message can't go back to
        // the older layout.
        public static InteractionReply Unboxed(InteractionReply reply) => new()
        {
            Ephemeral = reply.Ephemeral,
            Cards = { new InteractionCard { HasBox = false, Text = reply.Content, Menu = reply.SelectMenu, MoreMenus = reply.MoreMenus, Buttons = reply.Buttons } }
        };

        public static InteractionReply With(InteractionReply card, uint color) => card with
        {
            Embeds = card.Embeds.Select(e => e with { Color = color }).ToList(),
            Cards = card.Cards.Select(c => c with { Color = color }).ToList()
        };

        // What follows an open card and keeps its picture and details: they stay, without the edge only an open card has.
        public static InteractionReply Finished(InteractionReply reply, InteractionReply shown) =>
            reply.KeepEmbeds && !reply.IsOpen && shown?.Embeds.Any() == true
                ? With(reply with { KeepEmbeds = false, Embeds = shown.Embeds }, reply.EdgeColor ?? RequestCards.DetailColor)
                : reply;

        public static string Store(InteractionReply reply) => STJson.ToJson(reply);

        public static InteractionReply Read(string stored) => STJson.Deserialize<InteractionReply>(stored);
    }
}
