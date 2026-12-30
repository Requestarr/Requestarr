using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Qa;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Help
{
    public enum HelpTree
    {
        User,
        Admin,

        // The admin's "What users see" branch: the user tree, unfiltered.
        AdminUser
    }

    // Who is reading: the content types they can request and whether their media server account is linked.
    // Everything is the admin's view of user help and an admin who isn't a user.
    // Tmdb: a The Movie Database key is set, so its credits are shown. MediaServer: the connected one's
    // name, which their panel's link button and what's said of it have; null while none is.
    // Imported: an import brought requests of theirs. Subtitles and Repair: what /subtitles and /repair need is
    // connected, so they're there. Setup: the connected media server's steps for someone who accepted its invite; null when
    // it has none or they aren't linked.
    public record HelpViewer(IReadOnlyCollection<ContentType> Types, bool Linked, bool Tmdb = false, string MediaServer = null, bool Imported = true, bool Subtitles = true, bool Repair = true, MediaServerSetup Setup = null)
    {
        public static HelpViewer Everything => new(ContentTypes.Requestable, false, MediaServer: DiscordText.AnyMediaServer, Setup: PlexSetup.InGeneral);

        public string ServerName => MediaServer ?? DiscordText.AnyMediaServer;

        public HelpViewer WithTmdb(bool on) => this with { Tmdb = on };

        public HelpViewer With(OptionalCommands commands) => this with { Repair = commands.Repair, Subtitles = commands.Subtitles };
    }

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

        // Pages it sends people to, as buttons.
        public Func<HelpViewer, IEnumerable<InteractionButton>> Links { get; init; } = _ => Array.Empty<InteractionButton>();

        // The credits topic carries The Movie Database's logo.
        public bool ShowsTmdbLogo { get; init; }
    }

    public static class HelpCatalog
    {
        public const string RouteTopic = "help";
        public const string RouteHome = "help-home";
        public const string UsersBranchKey = "users";
        public const string UsersBranchTitle = "What users see";

        // Entry points of each tree; they count as covered for the help test.
        public static readonly IReadOnlyList<string> UserEntryCommands = new[] { "help" };
        public static readonly IReadOnlyList<string> AdminEntryCommands = new[] { "admin help" };
        public static readonly IReadOnlyList<PanelButton> UserEntryButtons = new[] { PanelButtons.Help };
        public static readonly IReadOnlyList<PanelButton> AdminEntryButtons = new[] { PanelButtons.AdminHelp };

        // The about / credits area The Movie Database's terms ask for; only while a key is set.
        public static readonly HelpTopic Credits = new()
        {
            Key = "credits",
            Title = "Credits",
            Summary = "Where cast data comes from",
            Visible = v => v.Tmdb,
            Intro = _ => DiscordText.TmdbNotice,
            ShowsTmdbLogo = true
        };

        public static readonly IReadOnlyList<HelpTopic> UserTopics = new[]
        {
            new HelpTopic
            {
                Key = "request",
                Title = "Requesting and searching by ID",
                Summary = "Find a title and request it",
                Visible = v => v.Types.Any(),
                Intro = v => $"Type `/request`, pick a type ({string.Join(", ", v.Types.Select(DiscordText.Label))}), then a title. " +
                             $"To search by ID, use {string.Join(" or ", v.Types.Select(IdHint))}.\n" +
                             "Each request stays in one message: results, details, then a clear final status.",
                Commands = new[] { "request" }
            },
            new HelpTopic
            {
                Key = "seasons",
                Title = "TV seasons",
                Summary = "All seasons or choose your own",
                Visible = v => v.Types.Contains(ContentType.Tv),
                Intro = _ => $"**{DiscordText.AllSeasons}**: requests every season now, and new seasons as they air, straight away. Specials aren't included.\n" +
                             $"**{DiscordText.ChooseSeasonsLabel}**: pick the seasons you want, and optionally \"{DiscordText.AlsoFutureSeasons}\". Specials are only included if you pick them. " +
                             $"Requestarr then says what you chose in plain words; press **{DiscordText.RequestLabel}** to send it or **{DiscordText.BackLabel}** to change it.\n" +
                             "Either way, the final status says exactly which seasons were requested.\n" +
                             $"Later, **{DiscordText.AddSeasonsLabel}** on the request's message adds more seasons (or new seasons as they air) at any time. No approval and no limit; it works on requests you follow too. Seasons are never removed there."
            },
            new HelpTopic
            {
                Key = "albums",
                Title = "Music: artists and albums",
                Summary = "All albums or choose your own",
                Visible = v => v.Types.Contains(ContentType.Music),
                Intro = _ => $"Search for an artist. **{MusicText.AllAlbums}** asks for everything the server keeps for that artist, and new releases as they come out.\n" +
                             $"**{MusicText.ChooseAlbumsLabel}** lists the artist's releases one kind at a time (studio albums, live albums, EPs and so on). Pick from as many kinds as you like, then press **{DiscordText.ContinueLabel}**. " +
                             $"Requestarr says what you chose in plain words; press **{DiscordText.RequestLabel}** to send it or **{DiscordText.BackLabel}** to change it.\n" +
                             $"The card also has a quality to pick. {MusicText.PerArtist}\n" +
                             $"For an artist the server has already, pick another quality on its card. A higher one switches at once: **{MusicText.SwitchQualityLabel}**. " +
                             $"A lower one needs an admin (**{MusicText.AskQualityLabel}**), because everyone on the artist gets it and its files are downloaded again." +
                             OutsideDefault +
                             $"\nRemoving works as for shows: **{DiscordText.RemoveRequestLabel}** asks to remove the whole artist or some of its albums, and everyone who can listen to it gets a **Still listening?** message."
            },
            new HelpTopic
            {
                Key = "anime",
                Title = "Anime: sub or dub",
                Summary = "Dubbed or subtitled anime",
                Visible = v => v.Types.Contains(ContentType.Tv),
                Intro = _ => $"New anime requests get the server's default language: **{DiscordText.Label(Requests.AnimeLanguage.Dub)}** (English audio) or **{DiscordText.Label(Requests.AnimeLanguage.Sub)}** (original audio with subtitles). There's nothing to pick.\n" +
                             $"A series is one language on the server, and its card says which. To change it, press **{DiscordText.AskSwitchLabel(Requests.AnimeLanguage.Dub)}** (or Sub): an admin decides, because it means a new download. " +
                             "You're told either way. Once it's switched, episodes already downloaded stay; new and missing ones come in the new language."
            },
            new HelpTopic
            {
                Key = "follow",
                Title = "Following an existing request",
                Summary = "Someone already asked for it",
                Visible = v => v.Types.Any(),
                Intro = _ => $"If someone already requested a title, its card shows **{DiscordText.FollowLabel}**. Following doesn't use your limit, and you're told when it's added."
            },
            new HelpTopic
            {
                Key = "feed",
                Title = "The feed",
                Summary = "See what's being added, and follow it",
                Visible = v => v.Types.Any(),
                Intro = _ => $"#{ChannelLayout.FeedChannelName} has a card for each title being added: what it is and how far along. It never says who asked. **{DiscordText.FeedFollowLabel}** sends you its updates in your own channel; press it again to stop."
            },
            new HelpTopic
            {
                Key = "downloads",
                Title = "Downloads and availability",
                Summary = "Downloading, stuck, ready to watch",
                Visible = v => v.Types.Any(),
                Intro = _ => $"Once a request is sent, its message keeps you posted: {DiscordText.FinalDownloading}, {DiscordText.FinalStalled} or {DiscordText.FinalDownloadFailed} (the app that downloads it usually tries another release by itself), and {DiscordText.FinalReady} when it's ready to watch.\n" +
                             "For TV, a season counts as available when every episode that has aired is there, and the message says which seasons are ready. Each update replaces the message at the bottom of your channel and mentions you; people following the request get the same."
            },
            new HelpTopic
            {
                Key = "replace",
                Title = "Replacing a bad copy",
                Summary = "Wrong version, picture or sound",
                Visible = v => v.Types.Any(),
                Intro = v => "If an episode, a movie or a song is the wrong version (a different cut or edition) or its picture or sound is broken, `/replace` in your channel replaces it: pick the title, then on the card only you see, the season and episode for TV or the album and track for music, and what's wrong. " +
                             "The bad file goes at once, the release it came from is blocked so it isn't picked again, and a search for another version starts. Your channel says when the new version is in, or that none was found.\n" +
                             (v.Repair ? "If the copy is fine but the media server shows it wrong or not at all, use `/repair`.\n" : string.Empty) +
                             $"If someone requested the title and you don't follow it yet, you start following it; **{DiscordText.UnfollowLabel}** on that message undoes it.",
                Commands = new[] { BadEpisodes.ReplaceRoutes.Command }
            },
            new HelpTopic
            {
                Key = "repair",
                Title = "Repairing a title",
                Summary = "Missing or wrong in the media server",
                Visible = v => v.Repair && v.Types.Any(),
                Intro = _ => "`/repair` in your channel puts right a downloaded title that's missing, shows as something else, has the wrong picture or description, or is there twice: pick the title, then on the card only you see, what's wrong, and for a show which episodes. " +
                             "No file is removed or downloaded. Your channel says what was done, or that nothing was wrong. What can't be repaired by itself goes to the admins, and you hear when they've settled it.",
                Commands = new[] { MediaServers.RepairRoutes.Command }
            },
            new HelpTopic
            {
                Key = "upgrade",
                Title = "Getting a better copy",
                Summary = "A higher quality of something downloaded",
                Visible = v => v.Types.Any(),
                Intro = _ => "`/upgrade` in your channel asks for a better-quality copy of a title in the library: pick the title, then on the card only you see, the resolution and quality you want. " +
                             "The best one allowed is picked to start with. Some upgrades start at once and the new files swap in when they're found; others need an admin's OK, and your channel hears back. It says when the better copy is in, or when nothing better turns up. " +
                             "If the title is already the best this server keeps, it says so.",
                Commands = new[] { Upgrades.UpgradeRoutes.Command }
            },
            new HelpTopic
            {
                Key = "subtitles",
                Title = "Getting subtitles",
                Summary = "In any language",
                Visible = v => v.Subtitles && v.Types.Any(t => t != ContentType.Music),
                Intro = _ => "`/subtitles` in your channel gets subtitles for a movie or show that's downloaded: pick the title, then on the card only you see, the season and episode for a show, the language and the type. " +
                             $"The server's usual language and type are picked to start with; **{Subtitles.SubtitleText.AnotherLanguage}** takes any language you type.\n" +
                             $"{Subtitles.SubtitleText.KindsExplained}\n**{Subtitles.SubtitleText.AllTypes}:** all three. Your channel says when they're in, or that none turned up.",
                Commands = new[] { Subtitles.SubtitleRoutes.Command }
            },
            new HelpTopic
            {
                Key = "mine",
                Title = "My requests and cancelling",
                Summary = "See and cancel your requests",
                Intro = _ => $"A request that's waiting for approval has a **{DiscordText.CancelLabel}** button on its message.",
                Buttons = new[] { PanelButtons.MyRequests }
            },
            new HelpTopic
            {
                Key = "history",
                Title = "Your requests from before",
                Summary = "Imported from the old bot",
                Visible = v => v.Imported,
                Intro = _ => "When the admin has imported what people asked for before Requestarr, `/history` posts yours in your channel, oldest first, without pinging anyone. It's posted once.",
                Commands = new[] { "history" }
            },
            new HelpTopic
            {
                Key = "limits",
                Title = "Limits",
                Summary = "How many requests you have left",
                Intro = _ => "The admin can limit how many requests you make per type in a rolling window. Following someone else's request doesn't count.",
                Buttons = new[] { PanelButtons.MyLimits }
            },
            new HelpTopic
            {
                Key = "plex",
                Title = "Linking your account",
                Summary = "Ask for access to the media server",
                Visible = v => v.MediaServer != null && !v.Linked,
                Intro = v => $"Enter your {v.ServerName} username or email. The admin approves it, and the button disappears once your account is linked.",
                Buttons = new[] { PanelButtons.LinkAccount }
            },
            new HelpTopic
            {
                Key = "setup",
                Title = "Setting up the media server",
                Summary = "After you accept its invite",
                Visible = v => v.Setup != null,
                Intro = v => v.Setup.Steps,
                Links = v => v.Setup.Buttons()
            },
            new HelpTopic
            {
                Key = "removals",
                Title = "Removing and keeping titles",
                Summary = "Votes on what leaves the library",
                Intro = _ => $"Nothing is removed from the library without asking the people who can watch it. On a title you requested, **{DiscordText.RemoveRequestLabel}** on its message (once it's downloaded) asks to remove it, or some seasons of a show; " +
                             $"everyone who can watch that type then gets a **Still watching?** message with **{DiscordText.RemovalKeepLabel}**. One keep is enough to keep it, nobody sees who pressed it, and you can take yours back while the vote is open. " +
                             $"Nothing changes until the vote closes. If the admin wants to remove something you requested, you're asked first: **{DiscordText.RemovalYesLabel}** or **{DiscordText.RemovalNoLabel}**, and no answer by the date shown counts as yes. " +
                             "Everyone who was asked sees the outcome. A removed title can be requested again any time."
            },
            new HelpTopic
            {
                Key = "news",
                Title = "Announcements",
                Summary = "News for everyone",
                Intro = _ => $"#{ChannelLayout.AnnouncementsChannelName} is where Requestarr and the admin post news for everyone: new things you can do after an update, and outages that pause requests (and when they're over). You can read it but not post there.\n" +
                             $"Each update is one line with its version and the day it came out, then the main change and how many more; **{DiscordText.ReadChangesLabel}** shows you the full list, just for you. An outage notice stays pinned at the top while it lasts and goes when it's over.\n" +
                             $"It's in the **{ChannelLayout.InfoCategoryName}** group; your own channel is in **{ChannelLayout.UsersCategoryName}**. Your panel is always the newest message in your channel, so it's where you look."
            },
            Credits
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
                Intro = v => $"**{DiscordText.DeleteLabel}** on a downloaded title's request card, or **{DiscordText.RemoveTitleLabel}** on the panel (it searches every connected library, including titles nobody requested here), starts a removal of the whole title or chosen seasons{(v.Types.Contains(ContentType.Music) ? " (or an artist's albums)" : string.Empty)}. " +
                             $"A title someone requested asks them first (silence counts as yes after the requester window, with a reminder); otherwise it goes straight to a vote of everyone with access, and any one **{DiscordText.RemovalKeepLabel}** keeps it. Nothing changes during a vote. " +
                             $"**{DiscordText.ForceRemovalLabel}** deletes at any stage (it asks first, and is audited); **{DiscordText.DropRemovalLabel}** leaves it. A requester's No, a vote kept by keeps, and a removal waiting on its requester show in `/admin requests`, where you see who pressed Keep it. " +
                             $"Removing deletes the files and the title from the app that has it without adding it to the exclusion list; {(v.Types.Contains(ContentType.Music) ? "seasons and albums" : "seasons")} have their files deleted and are unmonitored. " +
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

        public static IReadOnlyList<HelpTopic> Topics(HelpTree tree, HelpViewer viewer) =>
            (tree == HelpTree.Admin ? AdminTopics : UserTopics).Where(t => t.Visible(viewer)).ToList();

        public static InteractionReply Home(HelpTree tree, HelpViewer viewer)
        {
            var overview = tree switch
            {
                HelpTree.Admin => $"**Requestarr admin help**\nYou run Requestarr from this channel. Pick a topic, or **{UsersBranchTitle}** to walk someone through their help.",
                HelpTree.AdminUser => $"**{UsersBranchTitle}**\nThis is user help as a user with access to everything sees it. Each user only sees the topics they can use.",
                _ => viewer.Types.Any()
                    ? $"**Requestarr help**\nYou can request {string.Join(" and ", viewer.Types.Select(t => DiscordText.Label(t).ToLowerInvariant()))} here. Pick a topic."
                    : "**Requestarr help**\nYou can't request anything yet; ask the admin for access. Pick a topic."
            };

            return Page(tree, viewer, overview, home: true);
        }

        public static InteractionReply Topic(HelpTree tree, HelpViewer viewer, string key)
        {
            var topic = Topics(tree, viewer).FirstOrDefault(t => t.Key == key);

            return topic == null ? Home(tree, viewer) : Page(tree, viewer, $"**{topic.Title}**\n{Body(topic, viewer)}", home: false, topic);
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

            foreach (var button in topic.Buttons)
            {
                lines.Add($"• **{button.Label(viewer.ServerName)}** on {(PanelButtons.Admin.Contains(button) ? "the admin panel" : "your panel")}");
            }

            return DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength - 100);
        }

        private static InteractionReply Page(HelpTree tree, HelpViewer viewer, string content, bool home, HelpTopic topic = null)
        {
            var options = Topics(tree, viewer).Select(t => new InteractionSelectOption(t.Title, t.Key, t.Summary)).ToList();

            if (tree == HelpTree.Admin)
            {
                options.Add(new InteractionSelectOption(UsersBranchTitle, UsersBranchKey, "Walk a user through their help"));
            }

            var buttons = new List<InteractionButton>();

            if (!home || tree == HelpTree.AdminUser)
            {
                var backTo = home ? HelpTree.Admin : tree;
                buttons.Add(new InteractionButton { CustomId = $"{RouteHome}:{Key(backTo)}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary });
            }

            buttons.AddRange(topic?.Links(viewer) ?? Array.Empty<InteractionButton>());

            return new InteractionReply
            {
                Content = content,
                Ephemeral = true,
                Embeds = topic?.ShowsTmdbLogo == true
                    ? new List<InteractionEmbed> { new() { Title = DiscordText.TmdbName, Url = DiscordText.TmdbSite, ThumbnailUrl = DiscordText.TmdbLogoUrl } }
                    : new List<InteractionEmbed>(),
                SelectMenu = options.Any() ? new InteractionSelectMenu { CustomId = $"{RouteTopic}:{Key(tree)}", Placeholder = "Pick a topic", Options = options } : null,
                Buttons = buttons
            };
        }

        public static string Key(HelpTree tree) => tree switch
        {
            HelpTree.Admin => "admin",
            HelpTree.AdminUser => "adminuser",
            _ => "user"
        };

        // Albums of a kind the server doesn't keep by default wait for an admin, as the picker says.
        private const string OutsideDefault = "\nReleases of a kind the server doesn't keep by default (live albums, say) need an admin's approval; the album list marks them.";

        // How to search a type by ID in /request.
        private static string IdHint(ContentType type) => type switch
        {
            ContentType.Tv => "`tvdb:12345` for TV",
            ContentType.Music => "`lidarr:` and the artist's MusicBrainz ID for music",
            _ => "`tmdb:603` for movies"
        };

        public static HelpTree? ParseKey(string key) => key switch
        {
            "admin" => HelpTree.Admin,
            "adminuser" => HelpTree.AdminUser,
            "user" => HelpTree.User,
            _ => null
        };
    }
}
