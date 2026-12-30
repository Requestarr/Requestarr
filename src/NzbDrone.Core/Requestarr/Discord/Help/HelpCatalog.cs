using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Qa;

namespace Requestarr.Core.Discord.Help
{
    // A topic names the commands and buttons it explains; their usage and labels come from the
    // command definitions and the panel button registry, so help can't describe what's gone.
    public class HelpTopic
    {
        public string Key { get; init; }
        public string Title { get; init; }
        public string Summary { get; init; }
        public Func<HelpViewer, bool> Visible { get; init; } = _ => true;
        public Func<HelpViewer, string> Intro { get; init; }
        public IReadOnlyList<string> Commands { get; init; } = Array.Empty<string>();
        public IReadOnlyList<PanelButton> Buttons { get; init; } = Array.Empty<PanelButton>();

        // The credits topic carries The Movie Database's logo.
        public bool ShowsTmdbLogo { get; init; }
    }

    public static class HelpCatalog
    {
        public const string RouteTopic = "help";
        public const string RouteHome = "help-home";
        public const string UsersBranchKey = "users";
        public const string UsersBranchTitle = "What users see";

        // Entry points of the admins' help; they count as covered for the help test.
        public static readonly IReadOnlyList<string> AdminEntryCommands = new[] { "admin help" };
        public static readonly IReadOnlyList<PanelButton> AdminEntryButtons = new[] { PanelButtons.AdminHelp };

        // The about / credits area The Movie Database's terms ask for; only while a key is set.
        public static readonly HelpTopic Credits = new()
        {
            Key = "credits",
            Title = "Credits",
            Summary = "Where cast data comes from",
            Visible = v => v.HasTmdb,
            Intro = _ => DiscordText.TmdbNotice,
            ShowsTmdbLogo = true
        };

        public static readonly IReadOnlyList<HelpTopic> AdminTopics = new[]
        {
            new HelpTopic
            {
                Key = "onboarding",
                Title = "Members: adding and managing",
                Summary = "Add people, set access, suspend, remove",
                Intro = _ => $"**{DiscordText.PanelMembers}** on the admin panel opens Discord's member picker; `/admin user` opens one member's card directly. The card shows only what applies now: **{DiscordText.AddMemberLabel}** for someone new (their role, private channel and panel; each type starts at its instance's default access for new members, set in the web app's Connections), " +
                             $"then one menu per content type showing its level (off, needs approval, auto-approve), a **{DiscordText.MorePlaceholder}** menu, and buttons for their media server account, **{DiscordText.SuspendLabel}** or **{DiscordText.UnsuspendLabel}** and **{DiscordText.RemoveLabel}** (it asks first). " +
                             "Users only see a content type once one of its media managers has connected; you can grant it before that, and the card tells you. " +
                             $"**{DiscordText.PanelUsers}** lists everyone and opens the same card. Every change shows on the card at once.",
                Commands = new[] { "admin user" },
                Buttons = new[] { PanelButtons.Members, PanelButtons.Users }
            },
            new HelpTopic
            {
                Key = "history",
                Title = "Imported requests",
                Summary = "Post people's requests from before",
                Intro = _ => "After an import, a member's requests from before are posted in their own channel, oldest first and silently, once: when they type `/history`, when they're onboarded if that's switched on for the server in the web app's Connections (the web app's Onboard asks each time), or when you post them with `/admin history` or the web app's member page. " +
                             "`/admin history` without a member does the whole server: everyone's, in their own channels. Running it again only posts what's new.",
                Commands = new[] { "admin history" }
            },
            new HelpTopic
            {
                Key = "access",
                Title = "Access requests and the welcome channel",
                Summary = "Newcomers ask; you approve",
                Intro = _ => $"#{ChannelLayout.WelcomeChannelName} is open to everyone in the server and only Requestarr posts there: it says how to join, with **{DiscordText.RequestAccessLabel}**. " +
                             $"That opens a short private form: what they want to be able to ask for (everything you've connected, until they remove some) and a note if they like. It posts a card here and joins `/admin requests`. While it waits they can change it, and the same card changes. " +
                             $"**{DiscordText.ApproveAccessLabel}** lets you choose their real access levels, then adds them exactly like **{DiscordText.AddMemberLabel}** does; **{DiscordText.DenyLabel}** takes an optional reason. They get the answer as a private message. " +
                             $"One open request per person; after a denial they can ask again after {Access.AccessSettings.DefaultDenialCooldownDays} days (`accessRequests.denialCooldownDays`). Members already in are told where their channel is.\n" +
                             $"Spam: only clicks that can't do anything count, within an hour. {Access.AccessSettings.DefaultShortCooldownClicks} make them wait {Access.AccessSettings.DefaultShortCooldownMinutes} minute, {Access.AccessSettings.DefaultLongCooldownClicks} make them wait {Access.AccessSettings.DefaultLongCooldownHours} hours, " +
                             $"and {Access.AccessSettings.DefaultBlockClicks} more within {Access.AccessSettings.DefaultBlockWithinHours} hours pause their access requests: the **{ChannelLayout.BlockedRoleName}** role hides the welcome channel and shows #{ChannelLayout.BlockedChannelName}, which tells them an admin can lift the pause and to message you. " +
                             $"You get one notice here; **{DiscordText.UnblockLabel}** on it or on their member card lifts the pause, and so does removing the role in Discord. The numbers are under `accessRequests.spam` in provisioning."
            },
            new HelpTopic
            {
                Key = "approvals",
                Title = "Approvals and the queue",
                Summary = "Approve or deny requests",
                Intro = _ => $"Requests that need approval post a card here with **{DiscordText.ApproveLabel}** and **{DiscordText.DenyLabel}**; the reason you give is shown to the user. Use **{DiscordText.AlreadyAvailableLabel}** when the title is already there; a request whose title is already in the library always ends as already available, never denied. When a request is approved, denied or cancelled, the user's request message and this card both change to show it. " +
                             $"`/admin requests` (or **{DiscordText.PanelPendingQueue}** on the panel, which shows how many) goes through everything waiting on you, oldest first, one private card at a time: requests to approve, access requests from the welcome channel, downloads that failed or got stuck, media server requests, and instances that are down. Each card has that item's actions plus **{DiscordText.SkipLabel}** and **{DiscordText.BackLabel}**; acting moves straight to the next. **{DiscordText.CancelLabel}** asks for an optional reason shown to the user. `/request` in this channel requests as you, skipping approval and limits.",
                Commands = new[] { "admin requests" },
                Buttons = new[] { PanelButtons.PendingQueue }
            },
            new HelpTopic
            {
                Key = "cards",
                Title = "Request cards and the feed",
                Summary = "What you can do to a request, and where",
                Intro = _ => $"A request's card opens from `/admin requests` or from its requester's member card. Its buttons are only the ones that make sense now: **{DiscordText.ApproveLabel}**, **{DiscordText.DenyLabel}** and **{DiscordText.AlreadyAvailableLabel}** while it waits; **{DiscordText.CancelLabel}** while it waits or until something starts downloading (a sent title is then unmonitored in the app that downloads it, never deleted); **{DiscordText.AddSeasonsLabel}** on TV; **{DiscordText.DeleteLabel}** once it's downloaded. The request's page in the web app has the same.\n" +
                             "In this channel by themselves: requests to approve, one that gets stuck or fails (its card changes where it is until that's over), and every removal.\n" +
                             $"#{ChannelLayout.AdminFeedChannelName} is for admins to read: each repair, replacement and upgrade somebody asked for, who asked, why and how it ended, and each invite sent to the media server.\n" +
                             $"#{ChannelLayout.AdminUpdatesChannelName} is for admins to read too: what's new in each version.\n" +
                             $"#{ChannelLayout.FeedChannelName} is for every member: what's being added and how far along it is, with **{DiscordText.FeedFollowLabel}**. It never says who asked or who follows."
            },
            new HelpTopic
            {
                Key = "removing",
                Title = "Removing titles",
                Summary = "Votes, Force, and the settings",
                Intro = v => $"**{DiscordText.DeleteLabel}** on a downloaded title's request card, or **{DiscordText.RemoveTitleLabel}** on the panel (it searches every connected library, including titles nobody requested here), starts a removal of the whole title or chosen seasons{(v.Music ? " (or an artist's albums)" : string.Empty)}. " +
                             $"A title someone requested asks them first (silence counts as yes after the requester window, with a reminder); otherwise it goes straight to a vote of everyone with access, and any one **{DiscordText.RemovalKeepLabel}** keeps it. Nothing changes during a vote. " +
                             $"**{DiscordText.ForceRemovalLabel}** deletes at any stage (it asks first, and is audited); **{DiscordText.DropRemovalLabel}** leaves it. A requester's No, a vote kept by keeps, and a removal waiting on its requester show in `/admin requests`, where you see who pressed Keep it. " +
                             $"Removing deletes the files and the title from the app that has it without adding it to the exclusion list; {(v.Music ? "seasons and albums" : "seasons")} have their files deleted and are unmonitored. " +
                             $"Settings (days): vote {Removals.RemovalSettings.DefaultVoteDays}, requester answer {Removals.RemovalSettings.DefaultRequesterTimeoutDays}, reminder on day {Removals.RemovalSettings.DefaultReminderDay} by default; set them under `removal:` in provisioning.",
                Buttons = new[] { PanelButtons.RemoveTitle }
            },
            new HelpTopic
            {
                Key = "announcements",
                Title = "Announcements and outages",
                Summary = "News for every member",
                Intro = _ => $"#{ChannelLayout.AnnouncementsChannelName} is for every member: they can read it but not post; admins can post there directly. Members get it through one shared role, **{ChannelLayout.MembersRoleName}**, given when they're added or unsuspended and taken when they're suspended or removed. " +
                             $"Outages: a media manager that can't be reached gets an alert here after {DiscordText.Duration(Backends.ConnectionMonitor.DefaultAlertAfter)}; still down after {DiscordText.Duration(Backends.ConnectionMonitor.DefaultAnnounceAfter)}, the alert offers **{DiscordText.AnnounceLabel}**, which posts a plain notice for users. If you announced it, the recovery is announced too; if not, users never hear about it. " +
                             "While it lasts, the alert (and the notice, if you announced it) is pinned; when the instance is back both are removed and the \"back\" messages are posted. Every outage is also kept in Requestarr's own record: when it started and ended, and whether and by whom it was announced.\n" +
                             $"Upgrades: when Requestarr starts on a new version, a one-line card in #{ChannelLayout.AdminUpdatesChannelName} shows its version and date, then the main change and how many more (admins' and users' lines together), and a card in the announcements channel does the same with the users' lines. **{DiscordText.ReadChangesLabel}** shows the full list privately. A version that needs a new compose file says so in this channel too."
            },
            new HelpTopic
            {
                Key = "downloads",
                Title = "Downloads, webhooks and polling",
                Summary = "How Requestarr hears about downloads",
                Intro = _ => $"With `availability.webhookUrl` set (the address your media managers use to reach Requestarr), Requestarr adds its own connection, \"{Requestarr.Core.Backends.ArrApiBase.WebhookName}\" (on beta \"{Requestarr.Core.Backends.ArrApiBase.WebhookNameFor("beta")}\", so each server's is told apart), to each media manager; it never changes your own connections. " +
                             "It also checks every few minutes (`availability.pollMinutes`, 15 by default) in case a call is missed, and `pollingOnly: true` on an instance skips the webhook. If an instance can't reach Requestarr, System → Status says so and the poll still works. " +
                             "A download counts as stuck when the app downloading it flags it (stalled, import blocked) or it doesn't move for 6 hours."
            },
            new HelpTopic
            {
                Key = "limits",
                Title = "Limits",
                Summary = "Requests per rolling window",
                Intro = _ => $"A limit is per member and per type, over a rolling window (7 days unless you set the days). Set it from the member card's **{DiscordText.MorePlaceholder}** menu; 0 removes it. Users see theirs under My limits.",
                Commands = new[] { "admin user" }
            },
            new HelpTopic
            {
                Key = "mediaserver",
                Title = "Media server requests",
                Summary = "Link members' accounts",
                Intro = v => $"Users ask with **{DiscordText.PanelLink(v.ServerName)}** on their panel; the card here has Approve and Deny, and the member's card shows the waiting request with **{DiscordText.ApproveLinkLabel(v.ServerName)}** and **{DiscordText.DenyLinkLabel(v.ServerName)}**. **{DiscordText.MediaAccountLabel(v.ServerName, false)}** on a member card links an account directly; once linked, **{DiscordText.MediaAccountLabel(v.ServerName, true)}** changes or unlinks it.\n" +
                             $"Who can download from it is set in the web app, under **Members**, then **{v.ServerName} users**.\n" +
                             "These buttons only show for a media server you've connected.",
                Commands = new[] { "admin user" }
            },
            new HelpTopic
            {
                Key = "anime",
                Title = "Anime, sub/dub and the default language",
                Summary = "How anime requests are set up in Sonarr",
                Intro = _ => $"On each Sonarr, Requestarr creates two tags (`{Anime.AnimeDefaults.DubTag}`, `{Anime.AnimeDefaults.SubTag}`) and two release profiles (\"{Anime.AnimeDefaults.DubProfile}\", \"{Anime.AnimeDefaults.SubProfile}\"). It never touches anything else. " +
                             "Anime is always added as Sonarr's Anime series type; you can switch a series to Standard in Sonarr.\n" +
                             "Each Sonarr has a Default language for new anime requests, Dub or Sub (`anime.language` in provisioning), and adjustable release terms; `anime.enabled: false` turns sub/dub off there. " +
                             "Members ask to switch a show: the ask waits in /admin requests and the web app's Queue for you to approve or deny. You can also switch a show yourself from its request card or its request's page in the web app.\n" +
                             "Separate sub and dub instances work through per-user instances, but need different root folders (and ideally separate media server libraries), or the show appears twice."
            },
            new HelpTopic
            {
                Key = "channels",
                Title = "Channel groups and panels",
                Summary = "Where Requestarr's channels live",
                Intro = _ => $"Requestarr keeps three channel groups and recreates them if they're deleted. **{ChannelLayout.AdminCategoryName}**: this channel, #{ChannelLayout.AdminFeedChannelName} and #{ChannelLayout.AdminUpdatesChannelName}; only admins and the bot see them. " +
                             $"**{ChannelLayout.InfoCategoryName}**: #{ChannelLayout.WelcomeChannelName} for everyone, #{ChannelLayout.AnnouncementsChannelName}, #{ChannelLayout.FeedChannelName} and #{QaText.BugReportsChannelName} for members, and #{ChannelLayout.BlockedChannelName} for blocked people. " +
                             $"**{ChannelLayout.UsersCategoryName}**: every member's private channel; when it's full, new channels go to a new group named for a place from fantasy or science fiction, such as \"{ChannelLayout.NamedCategory("Rivendell")}\".\n" +
                             "Every panel (this one, each member's, the welcome and blocked messages) is always the newest message in its channel: when Requestarr posts something there, the panel moves below it. Panels aren't pinned, so there are no \"pinned a message\" notices."
            },
            new HelpTopic
            {
                Key = "visibility",
                Title = "The admin role and command visibility",
                Summary = "Who is an admin, who sees /admin",
                Intro = _ => $"Admins are the server owner and anyone with the **{DiscordSettings.DefaultAdminRoleName}** role (or the role set in provisioning). `/admin` only shows to members with Manage Server; to show it to the role, use Server Settings, Integrations, Requestarr. Requestarr re-checks the admin and the channel on every use either way."
            },
            Credits
        };

        public static IReadOnlyList<HelpTopic> Topics(HelpViewer viewer) => AdminTopics.Where(t => t.Visible(viewer)).ToList();

        public static InteractionReply Home(HelpViewer viewer) =>
            Page(viewer, $"**Requestarr admin help**\nYou run Requestarr from this channel. Pick a topic, or **{UsersBranchTitle}** to walk someone through their help.");

        public static InteractionReply Topic(HelpViewer viewer, string key)
        {
            var topic = Topics(viewer).FirstOrDefault(t => t.Key == key);

            return topic == null ? Home(viewer) : Page(viewer, $"**{topic.Title}**\n{Body(topic, viewer)}", topic);
        }

        public static string Body(HelpTopic topic, HelpViewer viewer)
        {
            var lines = new List<string> { topic.Intro(viewer) };
            var leaves = DiscordCommandDefinitions.Leaves().ToDictionary(l => l.Path);

            foreach (var path in topic.Commands)
            {
                var leaf = leaves[path];
                lines.Add($"• `{leaf.Usage}`: {leaf.Description}");
            }

            lines.AddRange(topic.Buttons.Select(b => $"• **{b.Label(viewer.ServerName)}** on the admin panel"));

            return DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength - 100);
        }

        private static InteractionReply Page(HelpViewer viewer, string content, HelpTopic topic = null)
        {
            var options = Topics(viewer).Select(t => new InteractionSelectOption(t.Title, t.Key, t.Summary))
                .Append(new InteractionSelectOption(UsersBranchTitle, UsersBranchKey, "Walk a user through their help")).ToList();
            var tree = HelpTrees.Key(HelpTree.Admin);

            return new InteractionReply
            {
                Content = content,
                Ephemeral = true,
                Embeds = topic?.ShowsTmdbLogo == true
                    ? new List<InteractionEmbed> { new() { Title = DiscordText.TmdbName, Url = DiscordText.TmdbSite, ThumbnailUrl = DiscordText.TmdbLogoUrl } }
                    : new List<InteractionEmbed>(),
                SelectMenu = new InteractionSelectMenu { CustomId = $"{RouteTopic}:{tree}", Placeholder = "Pick a topic", Options = options },
                Buttons = topic == null
                    ? new List<InteractionButton>()
                    : new List<InteractionButton> { new() { CustomId = $"{RouteHome}:{tree}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary } }
            };
        }
    }
}
