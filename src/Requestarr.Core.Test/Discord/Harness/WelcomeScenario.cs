using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Requestarr.Core.Access;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Test.Discord.Harness
{
    // The welcome channel, its access requests and spam guard, from the point of view of someone new in the
    // server (Carol) and the admin. The clock is the test's, so cooldowns pass without waiting.
    public abstract class WelcomeScenario : DiscordScenario
    {
        public const ulong Carol = 900000000000001010;

        protected DateTime Now { get; set; } = new(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);

        protected AccessRequestService Access => (AccessRequestService)Mocker.Resolve<IAccessRequestService>();

        protected ulong WelcomeChannel => ulong.Parse(Config.WelcomeChannelId);

        protected ulong BlockedChannel => ulong.Parse(Config.BlockedChannelId);

        protected ulong BlockedRole => ulong.Parse(Config.BlockedRoleId);

        protected FakeDiscordGuild.FakeChannel AdminRoom => Discord.Channels[AdminChannel];

        [SetUp]
        public async Task SetUpWelcome()
        {
            Discord.AddMember(Carol, "carol");
            Access.Clock = () => Now;
            await Mocker.Resolve<IPanelService>().EnsureAllAsync();
        }

        // A button on the welcome message, pressed by someone in the server.
        protected Task<InteractionRun> Press(ulong member, string customId = WelcomeRoutes.Request) =>
            Harness.SendAsync(FakeInteraction.Button(customId).By(member, Discord.Members[member].Username).InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel).OnMessage(ulong.Parse(Config.WelcomeMessageId)));

        // A button of the private form or answer, by its route.
        protected Task<InteractionRun> PressOn(ulong member, InteractionReply shown, string route) =>
            Press(member, shown.Buttons.Single(b => b.CustomId.StartsWith(route + ":")).CustomId);

        // The form's menu, with these picked.
        protected async Task<InteractionReply> Pick(ulong member, InteractionReply form, params string[] types) =>
            (await Harness.SendAsync(FakeInteraction.SelectMenu(form.SelectMenu.CustomId, types).By(member).InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel))).LastReply;

        // Add a note, sent with this one.
        protected async Task<InteractionRun> SendWithNote(ulong member, InteractionReply form, string note)
        {
            var opened = await PressOn(member, form, WelcomeRoutes.Note);

            return await Harness.SendAsync(FakeInteraction.ModalSubmit(opened.Responder.LastModal.CustomId).WithField(WelcomeRoutes.NoteField, note)
                .By(member, Discord.Members[member].Username).InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel));
        }

        // The whole form: Request access, these picked (none given: as it opens), then Send, or Add a note and send that.
        protected async Task<InteractionRun> AskForAccess(ulong member, string note, params string[] types)
        {
            var click = await Press(member);

            if (click.LastReply.Buttons.All(b => !b.CustomId.StartsWith(WelcomeRoutes.Send + ":")))
            {
                return click;
            }

            var form = types.Length == 0 ? click.LastReply : await Pick(member, click.LastReply, types);

            return note == null ? await PressOn(member, form, WelcomeRoutes.Send) : await SendWithNote(member, form, note);
        }

        protected AccessRequest LastRequest => Mocker.Resolve<IAccessRequestRepository>().All().OrderBy(r => r.Id).LastOrDefault();

        // The admin's Approve…, the levels chosen per type ("movie", "approval"), then Add with this access.
        protected async Task<InteractionRun> Approve(int requestId, params (string Type, string Level)[] levels)
        {
            var chooser = (await Harness.SendAsync(AsAdmin(FakeInteraction.Button($"{AccessRoutes.Approve}:{requestId}")))).LastReply;

            foreach (var (type, level) in levels)
            {
                var menu = new[] { chooser.SelectMenu }.Concat(chooser.MoreMenus).Single(m => m.CustomId.EndsWith(":" + type));
                chooser = (await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu(menu.CustomId, level)))).LastReply;
            }

            return await Harness.SendAsync(AsAdmin(FakeInteraction.Button(chooser.Buttons.Single().CustomId)));
        }

        protected async Task<InteractionRun> Deny(int requestId, string reason)
        {
            await Harness.SendAsync(AsAdmin(FakeInteraction.Button($"{AccessRoutes.Deny}:{requestId}")));
            return await Harness.SendAsync(AsAdmin(FakeInteraction.ModalSubmit($"{AccessRoutes.DenyForm}:{requestId}").WithField(AccessRoutes.ReasonField, reason ?? string.Empty)));
        }

        protected InteractionReply LastDirectMessage(ulong member) => Discord.DirectMessages.TryGetValue(member, out var list) ? list.Last() : null;
    }
}
