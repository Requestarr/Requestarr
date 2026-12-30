using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.EnvironmentInfo;
using Requestarr.Core.Editions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord
{
    // Every user-facing Discord string lives here (English only for v1) so a translation
    // can later swap this one file.
    public static class DiscordText
    {
        // Scope and permission
        public const string WrongServer = "Requestarr is not set up for this server.";
        public const string AdminOnly = "Only the Requestarr admin can use this command.";
        public const string AdminChannelOnly = "Admin commands only work in the Requestarr admin channel.";
        public const string NotAUser = "You haven't been added to Requestarr yet. Ask the admin to add you.";
        public const string Suspended = "Your Requestarr access is suspended. Ask the admin if you think this is a mistake.";
        public const string OwnChannelOnly = "Please use this command in your own request channel.";
        public const string AdminUseUserCommand = "That's for a member's own channel. In the admin channel, use the /admin commands.";
        public const string NotConnected = "Requestarr isn't connected to Discord right now. Try again in a minute.";

        // /user add
        public const string MemberNotFound = "That person isn't a member of this server.";
        public const string CannotAddBot = "Bots can't be added as Requestarr users.";
        public const string ChannelLimit = "This server is close to Discord's limit of 500 channels, and every member has a channel of their own, so no more members can be added. Remove members or channels you don't use first.";

        // Near Discord's channel limit: the server's channels in use, of the most it allows.
        public static string ChannelsUsed(int used) => $"Channels: {used} / {DiscordLimits.ChannelsPerServer}";

        // The same, once few more members fit; null while there's plenty of room.
        public static string ChannelsUsedWhenFew(int membersLeft, int used) => membersLeft <= DiscordLimits.FewMembersLeft ? ChannelsUsed(used) : null;
        public const string AddFailed = "Adding the user failed part way. Nothing was kept; check the Requestarr logs and try again.";

        // Lookups
        public const string NotARequestarrUser = "That member isn't a Requestarr user.";
        public const string UserRemoved = "That user was removed. Add them again with /user add.";
        public const string NotOnboarded = "That member was only imported from the old request bot and isn't onboarded yet. Add them first with /user add.";
        public const string NotInServer = "That member isn't in the server right now, so they can't be restored yet.";
        public const string TypeNotOffered = "That content type isn't available yet.";

        // Media server
        public const string AccessRequestAlreadyPending = "You already have a media server access request waiting for the admin.";
        public const string AccessRequestNotFound = "That access request no longer exists.";
        public const string AccessRequestAlreadyDecided = "That access request was already decided.";
        public const string InvalidUsername = "Please give a valid username (up to 100 characters).";

        public static string AlreadyUser(string name, UserStatus status) =>
            status == UserStatus.Suspended
                ? $"{name} is already a Requestarr user (suspended). Use /user unsuspend to restore them."
                : $"{name} is already a Requestarr user.";

        public static string UserAdded(string name, ulong channelId, IEnumerable<UserMediaAccess> access) =>
            $"Added {name}. Their request channel is <#{channelId}>.\n{FormatAccess(access)}";

        public static string UserRemovedDone(string name) => $"Removed {name}. Their channel is archived and their request history is kept.";

        public static string UserSuspendedDone(string name) => $"Suspended {name}. Their channel is locked.";

        public static string AlreadySuspended(string name) => $"{name} is already suspended.";

        public static string UserUnsuspendedDone(string name) => $"Restored {name}. Their channel is open again.";

        public static string NotSuspended(string name) => $"{name} isn't suspended.";

        public const string ChannelLockedNotice = "Your Requestarr access is suspended, so this channel is locked.";
        public const string ChannelRestoredNotice = "Your Requestarr access is restored. Welcome back!";
        public const string MemberLeftNotice = "This member left the server. Their access is suspended and the channel is locked.";

        public static string AccessChanged(string name, ContentType type, AccessState state) =>
            $"{name}: {Label(type)} is now {Label(state)}.";

        public static string QuotaChanged(string name, ContentType type, int? limit, int days) =>
            limit.HasValue ? $"{name}: {Label(type)} quota is now {limit} per {Plural(days, "day")}." : $"{name}: {Label(type)} quota removed.";

        public static string UserInfo(RequestarrUser user, UserIdentity identity, IEnumerable<UserMediaAccess> access, IEnumerable<MediaServerAccount> accounts)
        {
            var lines = new List<string>
            {
                $"**{user.DisplayName}** (<@{identity?.ExternalId}>)",
                $"Status: {Label(user.Status)}",
                user.PrivateChannelId != null && user.Status != UserStatus.Removed ? $"Channel: <#{user.PrivateChannelId}>" : "Channel: none",
                $"Added: {user.Added:yyyy-MM-dd}",
                "Access:",
                FormatAccess(access)
            };

            var accountList = accounts.ToList();
            lines.Add(accountList.Any()
                ? "Media server: " + string.Join(", ", accountList.Select(a => $"{a.Provider} `{a.Username}`"))
                : "Media server: none linked");

            return DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength);
        }

        public static string MediaServerLinked(string name, string account) => $"`{account}` is now linked to {name}.";

        public const string AccountGone = "That account isn't there to pick any more.";

        public static string AccountLinkedToAnother(string account, string name) => $"`{account}` is already linked to {name}.";

        // StillShared: the server is still shared with the account, so it's among those to match again.
        public static string MediaServerUnlinked(string account, bool stillShared) =>
            stillShared ? $"`{account}` is unlinked and back in the list to match." : $"`{account}` is unlinked.";

        public static string ConfirmUnlink(string server, MediaServerLink link) =>
            $"Unlink `{link.Account}` from {link.Member}? {AfterUnlinking(server, link)}";

        private static string AfterUnlinking(string server, MediaServerLink link)
        {
            if (link.Owner != null)
            {
                return $"They own this server, so nothing changes in {server}.";
            }

            return link.LosesLibraries ? $"They lose access to your {server} libraries." : $"They keep the {server} libraries they had before linking.";
        }

        // The tag of the account the media server belongs to.
        public const string OwnsServer = "Owns this server";

        private static string AccountName(string account, bool ownsServer) => ownsServer ? $"`{account}` ({OwnsServer})" : $"`{account}`";

        public static string AccessRequestSent(MediaServerProvider provider) => $"Thanks! Your {provider} access request was sent to the admin.";

        public static string AccessRequestCard(string name, ulong discordUserId, MediaServerProvider provider, string username, bool ownsServer = false) =>
            $"**Media server access request**\n<@{discordUserId}> ({name}) asks for {provider} access as {AccountName(username, ownsServer)}.";

        public static string AccessRequestApproved(string name, MediaServerProvider provider, string username, string admin, bool ownsServer = false) =>
            $"**Media server access request: approved** by {admin}\n{name}'s {provider} account {AccountName(username, ownsServer)} is linked.";

        public static string AccessRequestDenied(string name, MediaServerProvider provider, string username, string admin, bool ownsServer = false) =>
            $"**Media server access request: denied** by {admin}\n{name} asked for {provider} access as {AccountName(username, ownsServer)}.";

        public static string AccessRequestApprovedUser(MediaServerProvider provider, string username) =>
            $"Your {provider} access request for `{username}` was approved, and your account is linked.";

        // Sharing a member's libraries on the media server (MediaServers.MediaServerSharing).
        public static string MediaServerInviteSent(MediaServerProvider provider, string username, IReadOnlyCollection<string> libraries) =>
            $"**{provider} invite sent** to `{username}`, for {string.Join(", ", libraries)}. Accept it in {provider} to see these libraries there.";

        public static string MediaServerInviteAdminNotice(string name, MediaServerProvider provider, string username, IReadOnlyCollection<string> libraries) =>
            $"**{name}**: {provider} invite sent to `{username}`, for {string.Join(", ", libraries)}.";

        public static string MediaServerShareFailedAdminNotice(string name, MediaServerProvider provider, string reason) =>
            $"**{name}**: Requestarr couldn't update their {provider} libraries. {reason} It tries again every 15 minutes.";

        public static string AccessRequestDeniedUser(MediaServerProvider provider) => $"Your {provider} access request was declined by the admin.";

        // Requesting
        public const string RequestNotFound = "That request doesn't exist.";
        public const string NotYourRequest = "You can only cancel your own requests.";
        public const string NotYourOldRequests = "Only the member whose channel this is can bring over their old requests.";
        public const string NothingFound = "Nothing found. Try different words, or request by ID.";
        public const string TitleNotFound = "That title wasn't found.";
        public const string ChooseSeasons = "Pick at least one season, or future seasons.";
        public const string AlreadyRequestedByYou = "You've already requested this.";
        public const string AlreadyFollowing = "You're already following this request.";
        public const string AlreadyInLibrary = "Good news: it's already in the library, ready for you. No request needed.";
        public const string RequestLabel = "Request";
        public const string FollowLabel = "Follow request";
        public const string SearchPlaceholder = "Pick a title";
        public const string SeasonsPlaceholder = "Pick the seasons you want";
        public const string AllSeasons = "All seasons";
        public const string ChooseSeasonsLabel = "Choose seasons";
        public const string ChooseSeasonsPrompt = "Pick the seasons you want, then press Continue. Turn on \"Also new seasons\" to keep getting new ones.";
        public const string Specials = "Specials";
        public const string SpecialsHint = "Season 0: extras and one-off episodes";
        public const string BackLabel = "Back";
        public const string BackToResults = "Back to results";
        public const string InLibraryShort = "In library";
        public const string Dot = " · ";

        // Steps of a request block, shown after its header.
        public const string StepDetails = "details";
        public const string StepSeasons = "choose seasons";
        public const string StepConfirm = "confirm";
        public const string StepStopped = "stopped";

        // Final status of a request block.
        public const string FinalSent = "✅ **Request sent**";
        public const string FinalPending = "⏳ **Waiting for approval**";
        public const string FinalFollowing = "📌 **Following**";
        public const string FinalAvailable = "🎉 **Already available**";
        public const string FinalFailed = "⚠️ **Couldn't be added**";
        public const string FinalRefused = "⛔ **Not requested**";
        public const string FinalCancelled = "🚫 **Cancelled**";
        public const string FinalApproved = "✅ **Approved**";
        public const string FinalDenied = "⛔ **Denied**";

        // Late clicks on request messages: nothing changes, the asker is told why.
        public const string NothingToFollow = "That request isn't active any more, so there's nothing to follow. The message now shows the title as it is.";

        public static string NothingChanged(string state) => $"Nothing was changed. {state}";

        public static string RequestState(Request request) => $"Request #{request.Id} for {request.Label} is {Label(request.Status)}.";

        // A request message's first line: its status and number. The sentence under it starts with the title.
        public static string RequestStatusLine(string status, int id) => $"{status}{Dot}Request #{id}";

        public static string RequestApprovedStatus(Request request) => $"{request.Label} was approved. A search has started.";

        public const string AlreadyAvailableLabel = "Already available";

        public static string RequestAlreadyAvailableStatus(string label) => $"Good news: {label} is already in the library, ready for you.";

        public static string RequestAlreadyAvailableNotice(string label, int id) => $"🎉 Good news! {label} (request #{id}) is already in the library, ready for you.";

        public const string AlreadyThereNote = "🎉 Good news: it's already in the library, ready for you. Nothing to request.";

        public static string AdminMarkedAvailable(Request request) => $"Request #{request.Id} for {request.Label} is closed as already available. The user is told the good news.";

        public static string RequestDeniedStatus(Request request) => $"{request.Label} was denied: {request.DecisionReason ?? NoReason}.";

        public static string RequestCancelledByAdmin(Request request) => $"{request.Label} was cancelled by the admin{(request.DecisionReason != null ? ": " + request.DecisionReason : string.Empty)}.";

        public static string RequestCancelledStatus(Request request) => $"{request.Label} was cancelled.";

        public static string RequestAddedStatus(Request request) => $"{request.Label} was added and a search has started.";

        public static string RequestPendingStatus(Request request) => $"{request.Label} is waiting for the admin's approval." + MusicText.OutsideDefaultNote(request, " ");

        public static string RequestFailedStatus(Request request) => $"{request.Label} couldn't be added. An admin has been told.";

        public static string RequestCancelledByAdminNotice(string label, int id, string reason) => $"Your request #{id} for {label} was cancelled by the admin{(reason != null ? ": " + reason : string.Empty)}.";

        public static string AdminCancelled(Request request) => $"Cancelled request #{request.Id} for {request.Label}.";

        // The approval card once the request is decided, without its buttons.
        public static string DecidedCard(Request request, string owner, string by) => request.Status switch
        {
            RequestStatus.Approved => ApprovedCard(request, owner, by ?? "the admin"),
            RequestStatus.Available => $"**Request #{request.Id}: already available** · {request.Label} for {owner}{(by != null ? $" · closed by {by}" : string.Empty)}",
            RequestStatus.Denied => DeniedCard(request, owner, by ?? "the admin", request.DecisionReason),
            RequestStatus.Cancelled when by != null => $"**Request #{request.Id}: cancelled** by {by} · {request.Label} for {owner}",
            RequestStatus.Cancelled => $"**Request #{request.Id}: cancelled** by {owner} · {request.Label}",
            RequestStatus.Failed => $"**Request #{request.Id}: couldn't be added** · {request.Label} for {owner} · {request.DecisionReason}",
            _ => $"**Request #{request.Id}** · {request.Label} for {owner} · {Label(request.Status)}"
        };

        // Choose seasons, a page at a time.
        public const string NothingPickedYet = "Nothing picked yet.";
        public const string ContinueLabel = "Continue";

        public static string PickedSoFar(string choice) => $"Picked so far: **{choice}**.";

        public static string SeasonPageHint((int From, int To) page, int total) =>
            $"Showing {SeasonPage(page)} of {total}. Use the arrows for the others; your picks are kept.";

        public static string PreviousSeasons((int From, int To) page) => $"◀ {Capitalize(SeasonPage(page))}";

        public static string NextSeasons((int From, int To) page) => $"{Capitalize(SeasonPage(page))} ▶";

        private static string SeasonPage((int From, int To) page) => page.From == page.To ? $"season {page.From}" : $"seasons {page.From}–{page.To}";

        public const string FutureSeasons = "Also new seasons";

        public static string FutureToggle(bool on) => $"{FutureSeasons}: {(on ? "on" : "off")}";

        // The Movie Database: a short credit wherever its data appears, the full notice in Help and the docs.
        public const string TmdbAttribution = "Cast from TMDB";
        public const string TmdbSubtext = "-# " + TmdbAttribution;
        public const string TmdbNotice = "Cast and TV episode counts come from The Movie Database (TMDB). Requestarr uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.";

        // TMDB's approved "alt short" logo, rendered unaltered to PNG (Discord can't show SVG) and
        // served from this project's public repository. Shown small: never larger than Requestarr's own mark.
        public const string TmdbLogoUrl = DiscordAssets.Scheme + DiscordAssets.TmdbLogo;
        public const string TmdbName = "The Movie Database (TMDB)";
        public const string TmdbSite = "https://www.themoviedb.org";

        // Card fields
        public const string FieldGenres = "Genres";
        public const string FieldRating = "Rating";
        public const string FieldCertification = "Rated";
        public const string FieldRuntime = "Runtime";
        public const string FieldNetwork = "Network";
        public const string FieldStudio = "Studio";
        public const string FieldStatus = "Status";
        public const string FieldSeasons = "Seasons";
        public const string FieldEpisodes = "Episodes";
        public const string FieldAired = "Aired";
        public const string FieldReleased = "Released";
        public const string FieldCast = "Cast";

        public static string BlockHeader(ContentType type, string step) => $"{Emoji(type)} **{Label(type)} request**{Dot}{step}";

        public static string Emoji(ContentType type) => type switch
        {
            ContentType.Tv => "📺",
            ContentType.Music => "🎵",
            _ => "🎬"
        };

        public static string SeasonLabel(int season) => $"Season {season}";

        public static string YouChose(string choice) => $"You chose **{choice}**.\nPress **Request** to send it, or **Back** to change it.";

        public static string SeasonsLine(string choice) => $"**Seasons:** {Capitalize(choice)}";

        // Plain words for a season choice, so the confirmation leaves no guesswork.
        public static string SeasonChoiceText(SeasonChoice choice, IReadOnlyCollection<int> available)
        {
            if (choice.All)
            {
                return available.Any()
                    ? $"all seasons ({Ranges(available)}) and new seasons as they air, without specials"
                    : "all seasons, including new seasons as they air, without specials";
            }

            return SeasonList(choice.Seasons, choice.Future);
        }

        public static string SeasonList(IReadOnlyCollection<int> seasons, bool future)
        {
            if (SeasonNames(seasons) is not { } list)
            {
                return future ? "only new seasons as they air (no existing seasons)" : "no seasons";
            }

            return future ? $"{list}, plus new seasons as they air" : $"{list} only; new seasons won't be added";
        }

        // "specials and Seasons 1–3"; null for none.
        private static string SeasonNames(IReadOnlyCollection<int> seasons)
        {
            var regular = seasons.Where(s => s > 0).Distinct().OrderBy(s => s).ToList();
            var parts = new List<string>();

            if (seasons.Contains(0))
            {
                parts.Add("specials");
            }

            if (regular.Any())
            {
                parts.Add(SeasonRanges(regular));
            }

            return parts.Any() ? string.Join(" and ", parts) : null;
        }

        // 1, 2, 3, 5 -> "1–3 and 5"
        public static string Ranges(IEnumerable<int> numbers)
        {
            var sorted = numbers.Distinct().OrderBy(n => n).ToList();
            var ranges = new List<string>();

            for (var i = 0; i < sorted.Count; i++)
            {
                var start = sorted[i];

                while (i + 1 < sorted.Count && sorted[i + 1] == sorted[i] + 1)
                {
                    i++;
                }

                ranges.Add(start == sorted[i] ? $"{start}" : $"{start}–{sorted[i]}");
            }

            return ranges.Count <= 1 ? string.Join(string.Empty, ranges) : string.Join(", ", ranges.Take(ranges.Count - 1)) + " and " + ranges.Last();
        }

        // "season 2", "seasons 1–3 and 5"
        private static string SeasonRanges(IReadOnlyCollection<int> seasons) => $"{(seasons.Count == 1 ? "season" : "seasons")} {Ranges(seasons)}";

        // "1 day", "7 days"
        public static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? string.Empty : "s")}";

        public static string Rating(Backends.MediaLookupResult item)
        {
            if (!item.Ratings.Any())
            {
                return null;
            }

            if (item.Ratings.Count == 1 && item.Ratings[0].Source == "Rating")
            {
                var value = item.Ratings[0].Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                return item.Votes.HasValue ? $"{value} ({item.Votes.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} votes)" : value;
            }

            return string.Join(Dot, item.Ratings.Select(r => r.Source == "Rotten Tomatoes"
                ? $"{r.Source} {r.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}%"
                : $"{r.Source} {r.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}"));
        }

        public static string Runtime(int minutes, bool perEpisode)
        {
            var text = $"{minutes} min";

            if (minutes >= 60)
            {
                text = minutes % 60 > 0 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes / 60} h";
            }

            return perEpisode ? $"{text} per episode" : text;
        }

        public static string SeasonCount(int seasons, bool specials)
        {
            if (seasons == 0)
            {
                return specials ? "specials only" : null;
            }

            return specials ? $"{seasons} + specials" : seasons.ToString();
        }

        public static string Aired(DateTime? first, DateTime? last, bool continuing)
        {
            var lines = new List<string>();

            if (first.HasValue)
            {
                lines.Add($"First {Day(first.Value)}");
            }

            if (last.HasValue && !continuing)
            {
                lines.Add($"Last {Day(last.Value)}");
            }

            return lines.Any() ? string.Join("\n", lines) : null;
        }

        // In date order: a film can come out digitally before, or long after, it's on disc.
        public static string Released(DateTime? theaters, DateTime? digital, DateTime? physical)
        {
            var lines = new (string Label, DateTime? Date)[] { ("In theaters", theaters), ("Digital", digital), ("Physical", physical) }
                .Where(r => r.Date.HasValue)
                .OrderBy(r => r.Date)
                .Select(r => $"{r.Label} {Day(r.Date.Value)}")
                .ToList();

            return lines.Any() ? string.Join("\n", lines) : null;
        }

        public static string Day(DateTime date) => date.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

        // "inCinemas" -> "In theaters" (US English), "continuing" -> "Continuing"
        public static string Capitalize(string status)
        {
            if (status == "inCinemas")
            {
                return "In theaters";
            }

            if (string.IsNullOrWhiteSpace(status) || status == "deleted" || status == "tba")
            {
                return null;
            }

            var words = System.Text.RegularExpressions.Regex.Replace(status, "(?<=[a-z])([A-Z])", " $1").ToLowerInvariant();
            return char.ToUpperInvariant(words[0]) + words.Substring(1);
        }

        public const string DenyReasonTitle = "Deny request";
        public const string DenyReasonLabel = "Reason (shown to the user)";
        public const string NoReason = "no reason given";
        public const string NoRequests = "No requests match.";
        public const string StateInLibrary = "🎉 Good news: this is already in the library, ready for you.";

        public static string AccessOff(ContentType type) => $"You can't request {Label(type).ToLowerInvariant()}. Ask the admin if you'd like access.";

        public static string NoBackend(ContentType type) => $"No {Backends.BackendImplementations.ForContentType(type)} is set up for {Label(type).ToLowerInvariant()} yet. Ask the admin.";

        public const string BackendUnavailable = "The app that downloads it isn't reachable right now. Try again later.";

        public static string SearchResults(ContentType type, string query, int count) =>
            BlockHeader(type, $"{Plural(count, "result")} for \"{query}\"") + "\nPick one to see the details.";

        public static string StateRequested(string owner, RequestStatus status, int id) => $"📌 Already requested by {owner} (#{id}, {Label(status)}). You can follow it to be notified.";

        // A library show recorded with no requester (Request.NoRequester): there's no one to name.
        public const string NotRequested = "not requested through Requestarr";

        public static string StateRecorded(RequestStatus status, int id) => $"📌 Already in Requestarr, {NotRequested} (#{id}, {Label(status)}). You can follow it to be notified.";

        public static string StateYours(RequestStatus status, int id) => $"📌 You requested this (#{id}, {Label(status)}).";

        public static string StateFollowing(int id) => $"📌 You're following request #{id}.";

        public static string StatePreviouslyDenied(string reason) => $"⛔ Previously denied: {reason ?? NoReason}. You can request it again.";

        public static string Subscribed(string label, string owner, int id) => $"{owner} already requested {label} (#{id}). You'll be notified when it's available.";

        public static string SubscribedToRecord(string label, int id) => $"{label} is already in Requestarr (#{id}), {NotRequested}. You'll be notified when it's available.";

        public static string QuotaReached(ContentType type, int limit, int days, DateTime nextSlot) =>
            $"You've reached your {Label(type).ToLowerInvariant()} limit ({limit} per {days} days). Your next request frees up {DiscordTimestamp(nextSlot)}.";

        // For admins, who may see where a request went.
        public static string RequestSent(string label, int id, string instance) => $"Request #{id} for {label} was added to {instance} and a search has started.";

        public static string RequestApprovedNotice(string label, int id) => $"Your request #{id} for {label} was approved. A search has started.";

        public static string RequestDeniedNotice(string label, int id, string reason) => $"Your request #{id} for {label} was denied: {reason ?? NoReason}.";

        // The admin's answer keeps the app's error; the member's notice never shows it.
        public static string RequestFailedNotice(string label, int id, string error) => $"Request #{id} for {label} couldn't be added: {error}";

        public static string RequestFailedMemberNotice(string label, int id) => $"Request #{id} for {label} couldn't be added. An admin has been told.";

        public static string RequestCancelled(string label, int id) => $"Request #{id} for {label} was cancelled.";

        public static string CannotCancel(RequestStatus status) => $"Only pending requests can be cancelled; this one is {Label(status)}.";

        public static string NotPending(int id, RequestStatus status) => $"Request #{id} is {Label(status)}, not waiting for approval.";

        public static string ApprovalCard(Request request, string owner, string instance) =>
            $"**Request #{request.Id}** · {Label(request.ContentType)} · {request.Label}\nRequested by {owner} for {instance}" +
            PartsLine(request, "\n") + (EditionList.Find(request.Edition) is { } version ? "\n" + VersionLine(version) : string.Empty) + MusicText.OutsideDefaultNote(request, "\n");

        // A request's seasons or albums on a line of their own, after the lead given; nothing for a movie.
        public static string PartsLine(Request request, string lead = "") => request.ContentType switch
        {
            ContentType.Tv => lead + SeasonsLine(Seasons(request)),
            ContentType.Music => lead + MusicText.AlbumsLine(MusicText.Albums(request)),
            _ => string.Empty
        };

        public static string ApprovedCard(Request request, string owner, string admin) => $"**Request #{request.Id}: approved** by {admin} · {request.Label} for {owner}";

        public static string DeniedCard(Request request, string owner, string admin, string reason) => $"**Request #{request.Id}: denied** by {admin} · {request.Label} for {owner} · {reason ?? NoReason}";

        public static string AdminApproved(Request request, string outcome) => $"Approved request #{request.Id} for {request.Label}. {outcome}";

        public static string AdminDenied(Request request) => $"Denied request #{request.Id} for {request.Label}.";

        // A request for all seasons says so, whatever seasons the series had then.
        public static string Seasons(Request request)
        {
            if (request.ContentType == ContentType.Music)
            {
                return MusicText.Albums(request);
            }

            // A recorded library show was never sent anywhere: its seasons are the library's, with nothing set about new ones.
            if (!request.HasRequester)
            {
                return $"{SeasonNames(request.Seasons) ?? "no seasons"} in the library";
            }

            if (!request.AllSeasons)
            {
                return SeasonList(request.Seasons, request.MonitorFutureSeasons);
            }

            return request.Seasons.Contains(0) ? "all seasons and specials" : "all seasons";
        }

        public static string RequestLine(Request request, string owner, bool showOwner) =>
            $"#{request.Id} · {Label(request.ContentType)} · {request.Label} · {Label(request.Status)}{(showOwner ? " · " + owner : string.Empty)}";

        public static string QuotaLine(ContentType type, AccessState state, int used, int? limit, int days, DateTime? nextSlot)
        {
            if (!limit.HasValue)
            {
                return $"• {Label(type)}: {Label(state)}, no limit";
            }

            var next = used >= limit && nextSlot.HasValue ? $", next slot {DiscordTimestamp(nextSlot.Value)}" : string.Empty;
            return $"• {Label(type)}: {Label(state)}, {used} of {limit} used in the last {days} days{next}";
        }

        public static string OpenIn(string implementation) => $"Open in {implementation}";

        public static string Label(RequestStatus status) => status == RequestStatus.NotInLibrary ? "not in library" : status.ToString().ToLowerInvariant();

        // Anime: sub or dub
        public static string Label(AnimeLanguage language) => language == AnimeLanguage.Dub ? "Dub" : "Sub";

        public static string LanguageHint(AnimeLanguage language) => language == AnimeLanguage.Dub ? "English audio" : "original audio with subtitles";

        // A choice in a Sonarr's Default language list: "Dub (English audio)".
        public static string LanguageChoice(AnimeLanguage language) => $"{Label(language)} ({LanguageHint(language)})";

        // An admin's own switch, on a request's card.
        public static string SwitchLabel(AnimeLanguage language) => $"Switch to {Label(language)}";

        // A member's ask, on the title's card.
        public static string AskSwitchLabel(AnimeLanguage language) => $"Ask to switch to {Label(language)}";

        public const string VersionLabel = "Version";

        public const string VersionGone = "That version can't be requested any more. Search for the title again to see what there is.";

        public static string VersionLine(Edition version) => $"{VersionLabel}: **{version.Name}**";

        public static string ServerDefaultVersion(string version) => $"Server default ({version})";

        public static string LanguageLine(AnimeLanguage language) => $"Language: **{Label(language)}** ({LanguageHint(language)})";

        public static string CurrentlySetTo(AnimeLanguage language) => $"Set to **{Label(language)}** here.";

        public static string LanguageAskWaiting(AnimeLanguage language, string asker) => $"{asker} asked to switch it to **{Label(language)}**; an admin will decide.";

        // Dub and Sub buttons on a card from before the default language: nothing is chosen any more.
        public const string LanguageChoiceGone = "New anime requests now get the default language here, so there's no Dub or Sub to pick. To change a show's language later, ask to switch it.";

        public const string AnimeOffHere = "Dub and sub aren't used for this show here.";

        public static string LanguageNotSet(string label) => $"{label} has no language set here, so there's nothing to switch.";

        public static string LanguageAlreadySet(string label, AnimeLanguage language) => $"{label} is already set to **{Label(language)}**.";

        public static string LanguageAsked(string label, AnimeLanguage language) =>
            $"Asked the admins to switch {label} to **{Label(language)}**. You'll hear here when they decide.";

        public static string LanguageAskAlreadyWaiting(string label, AnimeLanguage language) =>
            $"An admin is already deciding on switching {label} to **{Label(language)}**.";

        public static string NothingToSwitch(string label, string instance) =>
            $"{label} is no longer on {instance} or requested there, so there's nothing to switch.";

        public const string LanguageAskNotFound = "That ask to switch a show's language is gone.";

        public static string LanguageAskAlreadyDecided(Anime.LanguageSwitch ask) =>
            $"The ask to switch {ask.Label} to **{Label(ask.Language)}** was already {ask.Status.ToString().ToLowerInvariant()}.";

        // The ask's card in the admin channel, and the walk's line for it.
        public static string LanguageAskCard(Anime.LanguageSwitch ask, string asker, string instance) =>
            $"🔁 **Language switch** · {asker} asks to switch {ask.Label} on {instance} to **{Label(ask.Language)}** ({LanguageHint(ask.Language)}). " +
            "It means a new download: new and missing episodes come in that language, and episodes already downloaded stay.";

        public static string LanguageAskDecidedCard(Anime.LanguageSwitch ask, string asker, string by) => ask.Status switch
        {
            Anime.LanguageSwitchStatus.Approved => $"✅ **Switched** · {ask.Label} is now **{Label(ask.Language)}**, as {asker} asked · by {by}",
            Anime.LanguageSwitchStatus.Denied => $"⛔ **Not switched** · {asker}'s ask to switch {ask.Label} to **{Label(ask.Language)}** was denied · by {by}",
            _ => $"⏹️ **Closed** · {asker}'s ask to switch {ask.Label} to **{Label(ask.Language)}** ended with its request"
        };

        public static string LanguageAskWaitingSince(Anime.LanguageSwitch ask, string asker, string instance) =>
            $"{asker} asks to switch {ask.Label} on {instance} to **{Label(ask.Language)}**, since <t:{Unix(ask.Asked)}:R>.";

        // What the admin is told.
        public static string LanguageSwitched(string label, AnimeLanguage language, string instance) =>
            $"{label} on {instance} is now **{Label(language)}**. Everyone on it was told.";

        public static string LanguageAskDenied(Anime.LanguageSwitch ask, string asker) =>
            $"{ask.Label} stays as it is. {asker} was told their ask to switch it to **{Label(ask.Language)}** was denied.";

        // What members are told: everyone on the show, and whoever asked.
        public static string AnimeSwitchedNote(AnimeLanguage language) =>
            $"🔁 An admin set it to **{Label(language)}**. Episodes already downloaded stay as they are; new and missing episodes will be looked for as {Label(language)}.";

        public static string AnimeSwitchedNotice(string label, AnimeLanguage language) =>
            $"🔁 An admin set {label} to **{Label(language)}**. Episodes already downloaded stay as they are; new and missing episodes will be looked for as {Label(language)}.";

        public static string LanguageAskClosedNotice(string label, AnimeLanguage language) =>
            $"Your ask to switch {label} to **{Label(language)}** is closed: its request ended before an admin decided.";

        public static string LanguageAskDeniedNotice(string label, AnimeLanguage language) =>
            $"An admin decided {label} stays as it is, so it won't switch to **{Label(language)}**.";

        public static string FollowingOf(string owner) => $"You're following {owner}'s request.";

        // Imported history (Imports.HistoryPosting): what a member's own history starts with, and the line its cards carry.
        public const string HistoryChannelHeader = "📜 **Your requests from before**, imported, oldest first:";

        public const string HistoryNone = "There are no imported requests to post.";
        public const string HistoryAlreadyPosted = "The imported requests are already posted: that happens once.";
        public const string HistoryNoChannel = "They have no channel to post imported requests in yet. Onboard them first.";
        public const string HistorySuspended = "They're suspended. Unsuspend them first, then post their imported requests.";
        public const string HistoryNowhere = "There's nowhere to post them yet: nobody with imported requests has a channel.";
        public const string HistoryUnderWay = "The imported requests are still being posted.";
        public const string HistoryPaused = "The imported requests are waiting: posting is paused until an admin resumes it.";

        public static string HistoryAudit(int requests) => $"{Plural(requests, "imported request")} to post";

        public static string HistoryQueued(int requests, bool paused) =>
            $"Posting {Plural(requests, "imported request")}, oldest first, silently.{(paused ? " Posting is paused until an admin resumes it." : string.Empty)}";

        public static string HistoryDate(DateTime utc) => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:D>";

        public static string ImportedLine(DateTime requested) => $"Imported{Dot}requested {HistoryDate(requested)}";

        // What an import found already in trouble, in the admin channel (RequestCards.ImportSummary).
        public const string ImportSummaryTitle = "📜 From the import";

        // Titles named in one line of it; the rest are counted.
        private const int MostImportTitles = 10;

        public static string ImportTroubleLine(Requests.ImportTrouble trouble, string instance, IReadOnlyCollection<string> titles)
        {
            var isOne = titles.Count == 1;
            var where = instance == null ? string.Empty : $" in {instance}";
            var stuck = $"{(isOne ? "is" : "are")} stuck{where}";
            var what = trouble switch
            {
                Requests.ImportTrouble.Failed => $"failed{where}",
                Requests.ImportTrouble.ManualImport => $"{stuck} and {(isOne ? "needs" : "need")} a manual import",
                _ => stuck
            };
            var more = titles.Count > MostImportTitles ? $" and {titles.Count - MostImportTitles} more" : string.Empty;

            return $"{Plural(titles.Count, "download")} {what}: {string.Join(", ", titles.Take(MostImportTitles))}{more}.";
        }

        public static string TitleLink(string label, string url) => url == null ? label : $"[{label}]({url})";

        public static string DiscordTimestamp(DateTime utc) => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:R>";

        // Panels and the single /request command
        public const string PanelMyRequests = "My requests";
        public const string PanelMyLimits = "My limits";
        public static string PanelLink(string server) => $"Link {server}";
        public const string PanelHelp = "Help";
        public const string PanelPendingQueue = "Pending queue";
        public const string PanelUsers = "Users";
        public const string AdminPanel = "**Requestarr admin**\nApproval cards for requests, access requests from the welcome channel and media server access appear in this channel.";
        public static string LinkAccountTitle(MediaServerProvider server) => $"Link your {server} account";
        public const string CancelLabel = "Cancel request";
        public const string NoUsers = "No Requestarr users yet. Add someone with Add or find a member.";
        public const string MissingPinMessages = "The Discord bot is missing the Pin Messages permission, so outage notices are posted but not pinned while an outage lasts. Turn on Pin Messages for the bot's role in Server Settings, Roles.";
        public static string NoUpdatesChannel =>
            $"The Discord bot couldn't make #{ChannelLayout.AdminUpdatesChannelName}, so what's new in each version is posted in #{ChannelLayout.AdminChannelName}. Turn on Manage Channels for the bot's role in Server Settings, Roles, then restart Requestarr.";
        public const string NothingToRequest = "You can't request anything yet. Ask the admin for access.";
        public const string ChooseType = "Pick a type from the list (start typing in the type option).";
        public const string TmdbIsForMovies = "tmdb: IDs are for movies. Pick the Movies type, or use tvdb: for TV.";
        public const string TvdbIsForTv = "tvdb: IDs are for TV. Pick the TV type, or use tmdb: for movies.";

        // The panel, always the newest message in a user's channel: real access, buttons. The welcome above it says what to
        // do next.
        public static string UserPanel(string name, IEnumerable<UserMediaAccess> allowed)
        {
            var list = allowed.OrderBy(a => a.ContentType).Select(a => $"{Label(a.ContentType)} ({Label(a.State)})").ToList();
            var can = list.Any() ? "You can request: " + string.Join(", ", list) + "." : NothingToRequest;

            return $"**Requestarr · {name}**\n{can}";
        }

        // The first message in a member's channel (the wording the owner approved, 2026-12-13): each line only when the
        // member can use it, commands as mentions they can click. RepairIn: the media server /repair is for, if any.
        public record MemberWelcomeParts(string DiscordUserId, IReadOnlyList<ContentType> CanRequest, MediaServerProvider? LinkOffer, int OldRequests, bool Subtitles = false, MediaServerProvider? RepairIn = null, string FeedChannelId = null);

        public static string MemberWelcome(MemberWelcomeParts parts)
        {
            var commands = new List<string>();

            if (parts.CanRequest.Any())
            {
                commands.Add($"{CommandMentions.Of("request")} ask for {RequestableThings(parts.CanRequest)}");
            }

            // /replace and /upgrade work on whatever the member has access to, as /request does.
            if (parts.CanRequest.Any())
            {
                commands.Add($"{CommandMentions.Of(BadEpisodes.ReplaceRoutes.Command)} swap out a broken episode, movie or song");
                commands.Add($"{CommandMentions.Of(Upgrades.UpgradeRoutes.Command)} get a better-quality copy");
            }

            if (parts.RepairIn is { } mediaServer && parts.CanRequest.Any())
            {
                commands.Add($"{CommandMentions.Of(MediaServers.RepairRoutes.Command)} {MediaServers.RepairText.WelcomeLine(mediaServer)}");
            }

            if (parts.Subtitles && parts.CanRequest.Any(t => t != ContentType.Music))
            {
                commands.Add($"{CommandMentions.Of(Subtitles.SubtitleRoutes.Command)} {Subtitles.SubtitleText.WelcomeLine}");
            }

            // Only with old requests not in their channel yet: it posts those, and nothing else.
            if (parts.OldRequests > 0)
            {
                commands.Add($"{CommandMentions.Of("history")} post what you asked for with the old request bot");
            }

            commands.Add($"{CommandMentions.Of("help")} everything else");

            var sections = new List<string> { $"{MemberWelcomeGreeting(parts.DiscordUserId)} This is your private request channel.", string.Join("\n", commands) };

            if (parts.FeedChannelId is { } feed)
            {
                sections.Add($"See what's being added in <#{feed}>, and press **{FeedFollowLabel}** to hear when it's ready.");
            }

            if (parts.LinkOffer is { } server)
            {
                sections.Add($"No {server} access yet? Press {PanelLink(server.ToString())} below and enter your {server} username or email. An admin will approve it.");
            }

            if (parts.OldRequests > 0)
            {
                var yours = parts.OldRequests == 1 ? "Your 1 request from the old one is saved" : $"Your {parts.OldRequests} requests from the old one are saved";
                sections.Add($"New bot, same requests. This server switched to a new request bot. {yours}, and you can see them here as cards if you want them.");
            }

            return string.Join("\n\n", sections);
        }

        // How a member's welcome starts, which also finds it in their channel again.
        public static string MemberWelcomeGreeting(string discordUserId) => $"Welcome, <@{discordUserId}>!";

        public static string BringOverLabel(int oldRequests) => $"Bring over my old requests ({oldRequests})";

        // "a movie, show or music", "a show", "music": what /request asks for, by what the member can request.
        private static string RequestableThings(IReadOnlyList<ContentType> types)
        {
            var things = types.OrderBy(t => t).Select(t => t switch
            {
                ContentType.Movie => "movie",
                ContentType.Tv => "show",
                ContentType.Music => "music",
                _ => Label(t).ToLowerInvariant()
            }).ToList();
            var list = Listed(things, "or");

            return things[0] is "movie" or "show" ? "a " + list : list;
        }

        public static string UserLine(RequestarrUser user, IEnumerable<UserMediaAccess> access) =>
            $"• {user.DisplayName} · {Label(user.Status)}{(user.PrivateChannelId != null && user.Status != UserStatus.Removed ? $" · <#{user.PrivateChannelId}>" : string.Empty)} · " +
            string.Join(", ", access.Where(a => ContentTypes.IsOffered(a.ContentType)).OrderBy(a => a.ContentType).Select(a => $"{Label(a.ContentType)}: {Label(a.State)}"));

        public const string ApproveLabel = "Approve";
        public const string DenyLabel = "Deny";

        public static string FormatAccess(IEnumerable<UserMediaAccess> access)
        {
            return string.Join("\n", access
                .Where(a => ContentTypes.IsOffered(a.ContentType))
                .OrderBy(a => a.ContentType)
                .Select(a => $"• {Label(a.ContentType)}: {Label(a.State)}{(a.QuotaLimit.HasValue ? $" (quota {a.QuotaLimit} per {(int)(a.QuotaWindow ?? TimeSpan.FromDays(7)).TotalDays} days)" : string.Empty)}"));
        }

        public static string Label(ContentType type) => type switch
        {
            ContentType.Movie => "Movies",
            ContentType.Tv => "TV",
            ContentType.Music => "Music",
            ContentType.Comic => "Comics",
            ContentType.Book => "Books",
            _ => type.ToString()
        };

        public static string Label(AccessState state) => state switch
        {
            AccessState.Off => "off",
            AccessState.NeedsApproval => "needs approval",
            AccessState.AutoApprove => "auto-approve",
            _ => state.ToString()
        };

        public static string Label(UserStatus status) => status switch
        {
            UserStatus.Active => "active",
            UserStatus.Suspended => "suspended",
            UserStatus.Removed => "removed",
            UserStatus.Imported => "imported, not onboarded",
            UserStatus.ImportedLeft => "imported, left the server",
            UserStatus.ImportedElsewhere => "imported, not in this server",
            _ => status.ToString()
        };

        // Slash command descriptions (Discord: up to 100 characters)
        // Availability: what Sonarr / Radarr are doing with a sent request.
        public const string FinalDownloading = "⬇️ **Downloading**";
        public const string FinalStalled = "⚠️ **Download stuck**";
        public const string FinalDownloadFailed = "⚠️ **Download failed**";
        public const string FinalReady = "🎉 **Available**";
        public const string FinalPartlyAvailable = "🎉 **Partly available**";

        // Seasons as a plain list ("specials and seasons 1–3"), without the new-seasons wording.
        public static string PlainSeasons(IReadOnlyCollection<int> seasons)
        {
            var regular = (seasons ?? Array.Empty<int>()).Where(s => s > 0).Distinct().OrderBy(s => s).ToList();
            var parts = new List<string>();

            if (seasons?.Contains(0) == true)
            {
                parts.Add("specials");
            }

            if (regular.Any())
            {
                parts.Add(SeasonRanges(regular));
            }

            return parts.Any() ? string.Join(" and ", parts) : "nothing yet";
        }

        public static string RequestSearchingStatus(Request request) => $"{request.Label} is being searched for.";

        public static string RequestDownloadingStatus(Request request) => $"{request.Label} is downloading.";

        // A member never sees an app's own words for what went wrong: admins do, on its card and in the queue.
        public static string RequestStalledStatus(Request request) =>
            $"{request.Label} stopped downloading. An admin has been told.";

        public static string RequestDownloadFailedStatus(Request request) =>
            $"The download for {request.Label} failed. Another release is usually tried by itself.";

        public static string RequestReadyStatus(Request request) => request.ContentType == ContentType.Movie
            ? $"Good news: {request.Label} is ready to watch."
            : $"Good news: {request.Label} is ready to {Enjoy(request.ContentType)}: {AvailableParts(request)}.";

        // What a member does with a title once it's there.
        private static string Enjoy(ContentType type) => type == ContentType.Music ? "listen to" : "watch";

        // The seasons or albums of a request that are there so far.
        public static string AvailableParts(Request request) => request.ContentType == ContentType.Music ? MusicText.Available(request) : PlainSeasons(request.AvailableSeasons);

        public static string AvailableSoFar(Request request) => $"Available now: **{AvailableParts(request)}**. The rest is still on its way.";

        public static string RequestFulfilledNotice(Request request) => $"🎉 Good news! {request.Label} (request #{request.Id}) is ready to {Enjoy(request.ContentType)}.";

        // Fallback notices, for people with no request message to repost.
        public static string RequestProgressNotice(Request request) => request.Progress switch
        {
            DownloadProgress.Downloading when request.AvailableSeasons?.Any() == true => $"{request.Label} (request #{request.Id}): {AvailableParts(request)} available now; the rest is downloading.",
            DownloadProgress.Downloading => $"{request.Label} (request #{request.Id}) is downloading.",
            DownloadProgress.Stalled => $"{request.Label} (request #{request.Id}) stopped downloading. An admin has been told.",
            DownloadProgress.Failed => $"The download for {request.Label} (request #{request.Id}) failed; another release is usually tried.",
            _ when request.AvailableSeasons?.Any() == true => $"{request.Label} (request #{request.Id}): {AvailableParts(request)} available now.",
            _ => $"{request.Label} (request #{request.Id}) is waiting for a release."
        };

        public static string NoProgressFor(int hours) => $"no progress for {hours} hours";

        public static string WebhookUnreachable(string url, string error, int minutes) =>
            $"can't reach Requestarr at {url} ({error}). Downloads are still tracked: Requestarr checks every {minutes} minutes.";

        // The sentence around it ends it: whatever the app or the admin ended theirs with goes.
        private static string Because(string detail)
        {
            var reason = detail?.TrimEnd(' ', '.', ',', ';', ':', '!', '?', '…');

            return string.IsNullOrWhiteSpace(reason) ? string.Empty : $": {reason}";
        }

        // Cancelling a request that was already sent (admin, from its card).
        public static string CannotCancelDownloading(int id) =>
            $"Request #{id} is already downloading or partly there, so it can't be cancelled any more. Removing titles comes with removal votes.";

        public static string CancelNotStopped(Request request) =>
            $"Request #{request.Id} wasn't cancelled: the search for it couldn't be stopped. Nothing changed; try again in a moment.";

        public static string AdminCancelledSent(Request request, string instance) => request.Replaced != null
            ? $"Cancelled request #{request.Id} for {request.Label}. {instance} no longer looks for that version. What the library had stays as it was."
            : $"Cancelled request #{request.Id} for {request.Label}. It stays in {instance} but is no longer monitored there, so nothing more is searched for or downloaded. Nothing was deleted.";

        // Adding seasons to a TV request.
        public const string AddSeasonsLabel = "Add seasons";
        public const string AddTheseSeasonsLabel = "Add these seasons";
        public const string AddSeasonsPrompt = "Pick the seasons to add. Adding needs no approval and doesn't count against limits.";
        public const string EverythingRequested = "Every season is already requested, and new seasons are added as they air.";
        public const string NothingNewToAdd = "Those seasons are already requested; nothing was added.";

        public static string AddSeasonsHeader(Request request) => $"📺 **Add seasons**{Dot}{request.Label}";

        public static string AlreadyRequested(Request request) =>
            $"Already requested: **{SeasonList(request.Seasons, request.MonitorFutureSeasons)}**{(request.AvailableSeasons?.Any() == true ? $" ({AvailableParts(request)} available)" : string.Empty)}.";

        public static string CannotAddSeasons(RequestStatus status) => $"Seasons can only be added to an open request; this one is {Label(status)}.";

        public static string AddedSeasons(IReadOnlyCollection<int> seasons, bool future)
        {
            if (!seasons.Any())
            {
                return "new seasons as they air";
            }

            return future ? $"{PlainSeasons(seasons)}, plus new seasons as they air" : PlainSeasons(seasons);
        }

        public static string SeasonsAdded(Request request, string added, bool pending) => pending
            ? $"Added {added} to request #{request.Id}. They go to Sonarr with the request once it's approved."
            : $"Added {added} to request #{request.Id}. Sonarr is searching for them now.";

        public static string SeasonsAddedNotice(string label, int id, string added) => $"{Capitalize(added)} added to request #{id} for {label}.";

        public static string SeasonsAddedNote(string added) => $"➕ {Capitalize(added)} added.";

        // A transparent 800x1 image: Discord sizes embeds to their content, so every small card uses it to be drawn the same
        // width.
        public const string FeedCardWidthUrl = DiscordAssets.Scheme + DiscordAssets.FeedCardWidth;

        public const string AdminFeedChannelTopic = "Who asked for a repair, a new copy or a better one, why, and how it went. Invites sent, too. Only Requestarr posts here.";
        public const string AdminUpdatesChannelTopic = "What's new in each version. Only Requestarr posts here.";
        public const string FeedChannelTopic = "What's being added. Press Follow to hear about a title. Only Requestarr posts here.";
        public const string WelcomeChannelTopic = "What Requestarr is, and how to ask for access. Only Requestarr posts here.";
        public const string BlockedChannelTopic = "Why Requestarr has paused your access requests, and how to have the pause lifted.";
        public const string AnnouncementsChannelTopic = "News from Requestarr for everyone: new things you can do, and outages that affect requests. Only admins post here.";

        // The members' feed: "Severance (2022) · Season 2", then "TV · Downloading, 4 of 10 episodes".
        public const string FeedFollowLabel = "Follow";

        public static string FeedTitle(Request request) => request switch
        {
            { ContentType: ContentType.Movie } => request.Label,
            { ContentType: ContentType.Music, AllSeasons: true } => $"{request.Label}{Dot}All albums",
            { ContentType: ContentType.Music } => $"{request.Label}{Dot}{MusicText.Albums(request)}",
            { AllSeasons: true } => $"{request.Label}{Dot}All seasons",
            { Seasons.Count: > 0 } => $"{request.Label}{Dot}{Capitalize(SeasonNames(request.Seasons))}",
            _ => $"{request.Label}{Dot}New seasons"
        };

        public static string FeedLine(Request request) => $"{TypeOfOne(request.ContentType)}{Dot}{FeedProgress(request)}";

        // What one title is: "Movie".
        public static string TypeOfOne(ContentType type) => type == ContentType.Movie ? "Movie" : Label(type);

        private static string FeedProgress(Request request)
        {
            if (request.Status == RequestStatus.Available)
            {
                return request.ContentType == ContentType.Music ? "Ready to listen" : "Ready to watch";
            }

            var state = request.Progress switch
            {
                DownloadProgress.Downloading => "Downloading",
                DownloadProgress.Stalled => "Download stuck",
                DownloadProgress.Failed => "Download failed",
                _ => "Searching"
            };
            var parts = request.ContentType == ContentType.Music ? "albums" : "episodes";

            return request.PartsTotal > 1 ? $"{state}, {request.PartsHave} of {request.PartsTotal} {parts}" : state;
        }

        public static string FeedFollowing(string title) => $"You're following {title}. Updates come to your channel. Press again to stop.";

        public static string FeedNotFollowing(string title) => $"You stopped following {title}.";

        public static string FeedOwnRequest(string title) => $"You already asked for {title}. Updates come to your channel.";

        public static string NewEpisodes(int count) => count == 1 ? "A new episode is ready to watch." : $"{count} new episodes are ready to watch.";

        public static string FeedNothingToCome(string title) => $"{title} is already here, so there's nothing more to follow.";

        public static string CardState(Request request) => request.Status switch
        {
            RequestStatus.Pending => FinalPending,
            RequestStatus.Approved => request.Progress switch
            {
                DownloadProgress.Downloading => request.AvailableSeasons?.Any() == true ? $"{FinalPartlyAvailable}, rest downloading" : FinalDownloading,
                DownloadProgress.Stalled => $"{FinalStalled}{Because(request.ProgressDetail)}",
                DownloadProgress.Failed => $"{FinalDownloadFailed}{Because(request.ProgressDetail)}",
                _ => request.AvailableSeasons?.Any() == true ? FinalPartlyAvailable : "✅ **Sent**, searching"
            },
            RequestStatus.Available => request.Progress == DownloadProgress.Imported ? FinalReady : FinalAvailable,
            RequestStatus.Denied => $"{FinalDenied}{Because(request.DecisionReason)}",
            RequestStatus.Cancelled => FinalCancelled,
            RequestStatus.Removed => FinalRemoved,
            RequestStatus.NotInLibrary => FinalNotInLibrary,
            _ => $"{FinalFailed}{Because(request.DecisionReason)}"
        };

        // The same, as the requester reads it: never the app's own words for what went wrong.
        public static string MemberState(Request request) => request switch
        {
            { Status: RequestStatus.Approved, Progress: DownloadProgress.Stalled } => FinalStalled,
            { Status: RequestStatus.Approved, Progress: DownloadProgress.Failed } => FinalDownloadFailed,
            { Status: RequestStatus.Failed } => FinalFailed,
            _ => CardState(request)
        };

        public static string CardMeta(Request request, string owner, string instance) =>
            $"{TypeMark(request)}{Dot}{owner}{(instance != null ? Dot + instance : string.Empty)}";

        public static string TypeMark(Request request) => TypeMark(request.ContentType);

        public static string TypeMark(ContentType type) => type switch
        {
            ContentType.Tv => "📺 TV",
            ContentType.Music => "🎵 Music",
            _ => "🎬 Movie"
        };

        public static string CardFollowers(IReadOnlyCollection<string> names) => $"Following: {string.Join(", ", names)}";

        public static string RequestNumber(Request request) => $"Request #{request.Id}";

        // Account events go to the admin channel.
        public static string MemberLeftAdminNotice(string name) =>
            $"**{name}** left the server: their access is suspended and their channel is locked. **Unsuspend** on their card (`/admin user`) restores them if they come back.";

        // Removals: the requester asked first (admin-initiated, owned), then a "still watching?" vote
        // for everyone with access to the type. Nothing changes until it's decided.
        public const string RemovalYesLabel = "Yes, remove it";
        public const string RemovalNoLabel = "No, keep it";
        public const string RemovalKeepLabel = "Keep it";
        public const string RemovalTakeBackLabel = "Take back my keep";
        public const string RemoveRequestLabel = "Remove…";
        public const string DeleteLabel = "Delete";
        public const string ForceRemovalLabel = "Force removal";
        public const string DropRemovalLabel = "Drop removal";
        public const string DeletedByHandLabel = "I deleted it";

        // Said wherever a removal starts or ends while deleting files is off on the server.
        public const string DeletingOffNote = "**Deleting is turned off on this server:** once a removal is agreed, nothing is deleted; it waits in `/admin requests` for an admin to delete it by hand.";

        public static string RemovalDeleteByHand(Removals.RemovalProposal proposal, string instance) =>
            $"Removing {RemovalScope(proposal)} is agreed. Deleting is turned off on this server, so nothing was deleted: delete it from {instance} yourself, then press **{DeletedByHandLabel}** (it's waiting in `/admin requests`).";

        public static string RemovalDeletedByHand(Removals.RemovalProposal proposal) =>
            $"Noted: {RemovalScope(proposal)} is deleted. Its requests are closed and everyone who was asked has been told.";
        public const string StartRemovalLabel = "Start removal";
        public const string StartVoteLabel = "Start the vote";
        public const string ForceNowLabel = "Force: delete now";
        public const string ConfirmDeleteLabel = "Yes, delete now";
        public const string RemoveTitleLabel = "Remove a title";
        public const string WholeShowOption = "The whole show";
        public const string WholeArtistOption = "The whole artist";
        public const string RemovalScopePlaceholder = "What to remove";
        public const string RemovalPickPlaceholder = "Pick a title";
        public const string RemoveSearchTitle = "Remove a title";
        public const string RemoveSearchField = "Title in your library";

        public const string RemovalNotInLibrary = "That title isn't in the library any more.";
        public const string RemovalOnlyYours = "You can only ask to remove titles you requested.";
        public const string RemovalNotYours = "That isn't yours to answer.";
        public const string RemovalNotFound = "That removal doesn't exist any more.";
        public const string RemovalNoSuchSeason = "That show doesn't have those seasons.";
        public const string RemovalNoSuchAlbum = "That artist doesn't have those albums in the library.";
        public const string RemovalInstanceGone = "the app that had it is no longer set up";
        public const string RemovalKeepNoted = "Noted: you want to keep it. One keep is enough; you can take it back while the vote is open.";
        public const string RemovalKeepTakenBack = "Your keep is taken back.";
        public const string RemovalNothingFound = "Nothing in the library matches that.";
        public const string RemovalRecordIsWhole = "That title isn't in the library, so the whole request is removed: leave the seasons out.";
        public const string RemovalNotHistory = $"That request's title is still in the library: remove it with **{RemoveTitleLabel}** instead.";

        // Where a passed removal takes it out of: a request Sonarr and Radarr don't have only leaves Requestarr's lists.
        private static string RemovedFrom(Removals.RemovalProposal proposal) => proposal.RecordOnly ? "Requestarr's lists" : "the library";

        public static string RemovalScope(Removals.RemovalProposal proposal) =>
            proposal.WholeTitle ? $"**{proposal.Label}**" : $"**{proposal.Label}**, {RemovalParts(proposal.ContentType, proposal.Seasons, proposal.Albums)}";

        // A removal card's scope before it starts: the title, and the seasons or albums chosen.
        public static string RemovalScope(Removals.RemovalTarget target, IReadOnlyCollection<int> seasons) =>
            seasons == null || seasons.Count == 0 ? $"**{target.Label}**" : $"**{target.Label}**, {RemovalParts(target.Type, seasons, target.AlbumsOf(seasons))}";

        // The part of a title a removal takes: a show's seasons, or an artist's albums by name.
        public static string RemovalParts(ContentType type, IReadOnlyCollection<int> seasons, IReadOnlyCollection<string> albums) =>
            type == ContentType.Music ? AlbumNames(albums ?? Array.Empty<string>()) : SeasonRanges(seasons);

        private static string AlbumNames(IReadOnlyCollection<string> albums) => albums.Count switch
        {
            0 => "some of its albums",
            1 => $"the album {albums.First()}",
            _ => $"the albums {string.Join(", ", albums.Take(albums.Count - 1))} and {albums.Last()}"
        };

        private static string Whole(ContentType type) => type == ContentType.Music ? "artist" : "show";

        private static string Closing(DateTime utc) => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:f>";

        public const string StillWatching = "Still watching?";
        public const string StillListening = "Still listening?";

        // The "still watching?" prompt, in each voter's own channel.
        public static string RemovalPrompt(Removals.RemovalProposal proposal, DateTime closes, bool flagged) =>
            $"🗳️ **{(proposal.ContentType == ContentType.Music ? StillListening : StillWatching)}** · {RemovalScope(proposal)} may be removed from {RemovedFrom(proposal)}. " +
            (flagged
                ? $"You asked to keep it, so it stays unless the admin decides otherwise. You can take that back until {Closing(closes)}."
                : $"Press **{RemovalKeepLabel}** if you still {Enjoy(proposal.ContentType)} it: one keep is enough. Voting closes {Closing(closes)}; nothing changes until then.");

        // The requester's own say, first, when an admin starts it.
        public static string RemovalAskRequester(Removals.RemovalProposal proposal, DateTime answerBy, DateTime? reminder) =>
            $"🗑️ **Remove your request?** · The admin would like to remove {RemovalScope(proposal)}, which you requested. " +
            $"**{RemovalYesLabel}** puts it to a vote of everyone who can {Enjoy(proposal.ContentType)} it; **{RemovalNoLabel}** keeps it. " +
            $"No answer by {Closing(answerBy)} counts as yes{(reminder.HasValue ? $" (you'll get a reminder {Closing(reminder.Value)})" : string.Empty)}.";

        public static string RemovalReminder(Removals.RemovalProposal proposal, DateTime answerBy) =>
            $"⏰ **Reminder** · {RemovalAskRequester(proposal, answerBy, null).Replace("🗑️ **Remove your request?** · ", string.Empty)}";

        public static string RemovalYouSaidYes(Removals.RemovalProposal proposal, DateTime closes) =>
            $"🗳️ **Up for a vote** · You agreed to remove {RemovalScope(proposal)}. Everyone who can {Enjoy(proposal.ContentType)} it has until {Closing(closes)} to keep it.";

        public static string RemovalYouSaidNo(Removals.RemovalProposal proposal) => $"✅ **Kept** · You chose to keep {RemovalScope(proposal)}. The admin has been told.";

        public static string RemovalNoAnswer(Removals.RemovalProposal proposal, DateTime closes) =>
            $"🗳️ **Up for a vote** · No answer came, so the removal of {RemovalScope(proposal)} went to a vote, as the message said. You can still press **{RemovalKeepLabel}** on the vote until {Closing(closes)}.";

        public static string RemovalStartedByYou(Removals.RemovalProposal proposal, DateTime closes) =>
            $"🗳️ **Up for a vote** · You asked to remove {RemovalScope(proposal)}. Everyone who can {Enjoy(proposal.ContentType)} it has until {Closing(closes)} to keep it; you'll see the outcome here.";

        // The outcome, reposted for everyone who was asked, without buttons. Flaggers are never named.
        public static string RemovalOutcome(Removals.RemovalProposal proposal) => proposal.Status switch
        {
            Removals.RemovalStatus.Deleted => $"🗑️ **Removed** · {RemovalScope(proposal)} was removed from {RemovedFrom(proposal)}: nobody asked to keep it.{AgainNote(proposal)}",
            Removals.RemovalStatus.Forced => $"🗑️ **Removed by the admin** · {RemovalScope(proposal)} was removed from {RemovedFrom(proposal)}.{AgainNote(proposal)}",
            Removals.RemovalStatus.DeleteByHand => $"🗑️ **Removal agreed** · {RemovalScope(proposal)} will be removed from the library. Deleting is turned off on this server, so an admin deletes it by hand.",
            Removals.RemovalStatus.Flagged or Removals.RemovalStatus.Kept => $"✅ **Kept** · {RemovalScope(proposal)} stays: someone still {(proposal.ContentType == ContentType.Music ? "listens to" : "watches")} it.",
            _ => $"✅ **Kept** · The removal of {RemovalScope(proposal)} was called off."
        };

        private static string AgainNote(Removals.RemovalProposal proposal) =>
            proposal.WholeTitle ? " It can be requested again any time." : $" The rest of the {Whole(proposal.ContentType)} stays.";

        // On the request message after a removal.
        public static string RemovalNote(Removals.RemovalProposal proposal)
        {
            var how = proposal.Status == Removals.RemovalStatus.Forced ? " by the admin" : " after a vote";

            if (proposal.WholeTitle)
            {
                return $"🗑️ Removed from the library{how}.";
            }

            if (proposal.ContentType == ContentType.Music)
            {
                return $"🗑️ {Capitalize(RemovalParts(ContentType.Music, proposal.Seasons, proposal.Albums))} removed{how}.";
            }

            var seasons = proposal.Seasons.Count == 1 ? "Season" : "Seasons";
            return $"🗑️ {seasons} {Ranges(proposal.Seasons)} removed{how}.";
        }

        public const string FinalRemoved = "🗑️ **Removed**";
        public const string FinalNotInLibrary = "📜 **Not in library**";

        // Dev stack only (docker/dev.ps1 fast-votes): posted in the admin channel when it changes.
        public static string FastVotesOn(Removals.FastVoteTimings fast, int voteDays, int timeoutDays, int reminderDay) =>
            $"🧪 **Dev: fast votes are on.** Removal votes now close after {FastDuration(fast.VoteWindow)}, and requesters have {FastDuration(fast.RequesterTimeout)} to answer (reminded after {FastDuration(fast.Reminder)}). " +
            $"These are test timings for this local test stack, not the real settings ({voteDays} days, {timeoutDays} days, reminder on day {reminderDay}). Removals already open keep their times. `.\\docker\\dev.ps1 fast-votes off` turns it off.";

        // The automated live check's timings are seconds.
        public static string FastDuration(TimeSpan span) =>
            span < TimeSpan.FromMinutes(1) ? Plural((int)Math.Round(span.TotalSeconds), "second") : Duration(span);

        public static string FastVotesOff(int voteDays, int timeoutDays, int reminderDay) =>
            $"🧪 **Dev: fast votes are off.** Removal timings are back to the real settings: votes {voteDays} days, requesters {timeoutDays} days, reminder on day {reminderDay}.";

        public static string RequestNotInLibraryStatus(Request request) =>
            $"{request.Label} was imported from the old request bot's history; it isn't in the library. Request it again to get it.";

        public static string RequestRemovedStatus(Request request) => $"{request.Label} was removed from the library. You can request it again any time.";

        // To whoever has no request message to show it: a show deleted from the library outside Requestarr.
        public static string GoneFromLibrary(Request request) => $"{FinalRemoved} · {RequestRemovedStatus(request)}";

        // For the admin.
        public static string RemovalVoteStarted(Removals.RemovalProposal proposal) =>
            $"Started: everyone with {Label(proposal.ContentType)} access has until {Closing(proposal.WindowClosesAt ?? DateTime.UtcNow)} to keep {RemovalScope(proposal)}.";

        public static string RemovalAskedRequester(string requester, DateTime answerBy) =>
            $"Asked {requester} first, in their channel. No answer by {Closing(answerBy)} counts as yes and starts the vote.";

        public static string RemovalAlreadyOpen(Removals.RemovalProposal open) =>
            $"There's already a removal open for {RemovalScope(open)} ({Label(open.Status)}). Finish or drop that one first; other {(open.ContentType == ContentType.Music ? "albums" : "seasons")} can be removed alongside it.";

        public static string RemovalAlreadyMoved(Removals.RemovalProposal proposal) => $"That removal has moved on: it's {Label(proposal.Status)} now.";

        public static string RemovalVoteClosed(Removals.RemovalProposal proposal) => $"The vote on {RemovalScope(proposal)} has closed.";

        public static string RemovalDropped(Removals.RemovalProposal proposal) => $"Dropped: {RemovalScope(proposal)} stays.";

        public static string RemovalDone(Removals.RemovalProposal proposal, string instance) =>
            proposal.WholeTitle
                ? $"Removed {RemovalScope(proposal)} from {instance} with its files. It wasn't added to the exclusion list, so it can be requested again."
                : $"Removed {RemovalScope(proposal)} from {instance}: {PartsRemoved(proposal.ContentType)} The {Whole(proposal.ContentType)} stays.";

        private static string PartsRemoved(ContentType type) =>
            type == ContentType.Music ? "those albums' files are deleted and the albums unmonitored." : "those seasons' files are deleted and the seasons unmonitored.";

        public static string RemovalRecordDropped(Removals.RemovalProposal proposal) =>
            $"Removed {RemovalScope(proposal)} from Requestarr's lists. It isn't in the library, so nothing was deleted.";

        public static string RemovalFailed(Removals.RemovalProposal proposal, string instance) =>
            $"{(instance == null ? "Couldn't remove" : $"{instance} refused to remove")} {RemovalScope(proposal)}: {proposal.Detail}. It's waiting in `/admin requests` (Force tries again).";

        public static string Label(Removals.RemovalStatus status) => status switch
        {
            Removals.RemovalStatus.AwaitingRequester => "waiting on the requester",
            Removals.RemovalStatus.Voting => "voting",
            Removals.RemovalStatus.Declined => "the requester said keep",
            Removals.RemovalStatus.Flagged => "kept by a vote",
            Removals.RemovalStatus.Failed => "failed",
            Removals.RemovalStatus.DeleteByHand => "agreed, waiting for an admin to delete it by hand",
            Removals.RemovalStatus.Forced => "removed by the admin",
            Removals.RemovalStatus.Deleted => "removed by vote",
            Removals.RemovalStatus.Kept => "kept",
            _ => "cancelled"
        };

        // A card's removal line, at every step.
        public static string RemovalLine(Removals.RemovalProposal proposal, int keeps, string requester) =>
            RemovalState(proposal, keeps, requester) + (proposal.WholeTitle ? string.Empty : $" · {RemovalParts(proposal.ContentType, proposal.Seasons, proposal.Albums)}");

        private static string RemovalState(Removals.RemovalProposal proposal, int keeps, string requester) => proposal.Status switch
        {
            Removals.RemovalStatus.AwaitingRequester => $"🗑️ Removal: asked {requester ?? "the requester"}, answer by {Closing(proposal.AnswerBy ?? DateTime.UtcNow)}",
            Removals.RemovalStatus.Voting => $"🗑️ Removal vote until {Closing(proposal.WindowClosesAt ?? DateTime.UtcNow)} · {keeps} keep",
            Removals.RemovalStatus.Declined => $"🗑️ Removal: {requester ?? "the requester"} said keep (Force or drop)",
            Removals.RemovalStatus.Flagged => $"🗑️ Removal: kept by {keeps} keep (Force or drop)",
            Removals.RemovalStatus.Kept => $"🗑️ Removal: kept ({keeps} keep)",
            Removals.RemovalStatus.Forced => $"🗑️ Removed by {proposal.ClosedByName ?? "the admin"} (forced)",
            Removals.RemovalStatus.Deleted => "🗑️ Removed by vote",
            Removals.RemovalStatus.Failed => $"🗑️ Removal failed: {proposal.Detail}",
            Removals.RemovalStatus.DeleteByHand => "🗑️ Removal agreed: deleting is turned off on this server, so it waits for an admin to delete it by hand",
            _ => $"🗑️ Removal cancelled{(proposal.ClosedByName != null ? $" by {proposal.ClosedByName}" : string.Empty)}"
        };

        public static string RemovalCardMeta(Removals.RemovalProposal proposal, string requester, string instance) =>
            $"{TypeMark(proposal.ContentType)}{Dot}{requester ?? NotRequested}{(instance != null ? Dot + instance : string.Empty)}";

        public static string RemovalNumber(Removals.RemovalProposal proposal) => $"Removal #{proposal.Id}";

        // The admin's removal card (from a request's Delete or the panel's Remove a title).
        public static string RemovalStartCard(Removals.RemovalTarget target, IReadOnlyCollection<int> seasons) =>
            $"**Remove {RemovalScope(target, seasons)}** · {target.Instance.Name}\n" +
            (target.Requester != null
                ? $"Requested by **{target.Requester.DisplayName}**: they're asked first, and no answer in the requester window counts as yes."
                : "Not requested through Requestarr (or its requester was removed): it goes straight to the vote.") +
            "\nEveryone with access gets a **Keep it** button; nothing is deleted until the vote closes with no keeps. **Force** deletes now.";

        // The admin's removal card for a title Sonarr and Radarr don't have, as the web app's history removal: the same
        // vote, Keep it and Force, and only Requestarr's lists change.
        public static string RemovalHistoryCard(Request request) =>
            $"**Remove {request.Label}** · Not in library\n" +
            "It isn't in the library, so removing it only takes it off Requestarr's lists; nothing is deleted. " +
            "Its requester is asked first when they can be, then everyone with access gets a **Keep it** button. **Force** removes it now.";

        public static string RemovalHistoryConfirmForce(Request request) =>
            $"Remove {request.Label} from Requestarr's lists **now**? Nobody is asked. It isn't in the library, so nothing is deleted.";

        public static string RemovalHistoryChoice(Request request) =>
            DiscordLimits.Truncate($"{request.Label} · Not in library", DiscordLimits.OptionLabelLength);

        public static string RemovalUserCard(Removals.RemovalTarget target, IReadOnlyCollection<int> seasons) =>
            $"**Remove {RemovalScope(target, seasons)}?** Everyone who can {Enjoy(target.Type)} it gets to keep it, and nothing changes until the vote closes. If nobody keeps it, it's removed from the library and its files are deleted.";

        // deletesFiles: whether deleting files is on for the server; off, Force only skips asking and goes to the queue.
        // scope: what goes, as RemovalScope words it.
        public static string RemovalConfirmForce(string scope, bool deletesFiles) =>
            deletesFiles
                ? $"Delete {scope} **now**? Its files are deleted; this can't be undone. Nobody is asked."
                : $"Remove {scope} **now**? Nobody is asked. Deleting is turned off on this server, so nothing is deleted: it waits in `/admin requests` for you to delete it by hand.";

        // Force on an open removal: one Sonarr and Radarr don't have only leaves Requestarr's lists, whatever deleting is set to.
        public static string RemovalConfirmForce(Removals.RemovalProposal proposal, bool deletesFiles) =>
            proposal.RecordOnly
                ? $"Remove {RemovalScope(proposal)} from Requestarr's lists **now**? Nobody is asked. It isn't in the library, so nothing is deleted."
                : RemovalConfirmForce(RemovalScope(proposal), deletesFiles);

        public static string RemovalAlreadyByHand(Removals.RemovalProposal proposal) =>
            $"Removing {RemovalScope(proposal)} is already agreed and waits for you to delete it by hand (deleting is turned off on this server). Delete it, then press **{DeletedByHandLabel}**.";

        public static string RemovalSearchResults(string term, int count) => $"**Remove a title** · {count} match{(count == 1 ? string.Empty : "es")} for \"{term}\". Pick one.";

        public static string RemovalChoice(Removals.RemovalTarget target) =>
            DiscordLimits.Truncate($"{target.Label} · {target.Instance.Name} · {(target.Requester != null ? $"requested by {target.Requester.DisplayName}" : "not requested")}", DiscordLimits.OptionLabelLength);

        // In /admin requests.
        public static string RemovalWaiting(Removals.RemovalProposal proposal, string requester, IReadOnlyCollection<string> flaggers, string instance) => proposal.Status switch
        {
            Removals.RemovalStatus.AwaitingRequester => $"🗑️ The removal of {RemovalScope(proposal)} is waiting on **{requester}**, asked {DiscordTimestamp(proposal.Created)}. No answer by {Closing(proposal.AnswerBy ?? DateTime.UtcNow)} counts as yes and starts the vote. **{ForceRemovalLabel}** skips both.",
            Removals.RemovalStatus.Declined => $"🗑️ **{requester}** said keep {RemovalScope(proposal)}. **{ForceRemovalLabel}** removes it anyway; **{DropRemovalLabel}** leaves it.",
            Removals.RemovalStatus.Flagged => $"🗑️ The vote kept {RemovalScope(proposal)}: {flaggers.Count} keep ({string.Join(", ", flaggers)}). **{ForceRemovalLabel}** removes it anyway; **{DropRemovalLabel}** leaves it.",
            Removals.RemovalStatus.DeleteByHand => $"🗑️ **Delete it yourself:** removing {RemovalScope(proposal)} is agreed, but deleting is turned off on this server. Delete it from {instance ?? "the app that has it"}, then **{DeletedByHandLabel}**; **{DropRemovalLabel}** keeps it after all.",
            _ => $"🗑️ Removing {RemovalScope(proposal)} failed: {proposal.Detail}. **{ForceRemovalLabel}** tries again; **{DropRemovalLabel}** leaves it."
        };

        // The admin console: /admin user and /admin request cards, the member picker, queue and users views.
        public const string PanelMembers = "Add or find a member";
        public const string PickMemberPrompt = "Pick a member to add them or open their card.";
        public const string PickMemberPlaceholder = "Pick a member";
        public const string AddMemberLabel = "Add to Requestarr";
        public const string SuspendLabel = "Suspend";
        public const string UnsuspendLabel = "Unsuspend";
        public const string RemoveLabel = "Remove";
        public const string ConfirmRemoveLabel = "Yes, remove";
        public const string KeepLabel = "Keep";
        public const string TheirRequestsLabel = "Their requests";
        public static string ApproveLinkLabel(string server) => $"Approve {server} link";
        public static string DenyLinkLabel(string server) => $"Deny {server} link";
        public const string LimitTitle = "Request limit";
        public const string LimitField = "Requests allowed (0 = no limit)";
        public const string DaysField = "Per how many days";
        public const string PickAccountPlaceholder = "Pick an account";
        public const string InviteAccountChoice = "Invite someone new…";
        public const string InviteAccountTitle = "Invite someone new";
        public const string InviteAccountField = "Username or email";
        public const string UnlinkLabel = "Unlink";
        public const string PickRequestPlaceholder = "Open a request";
        public const string CancelReasonTitle = "Cancel request";
        public const string CancelReasonLabel = "Reason shown to the user (optional)";
        public const string InvalidLimit = "The limit must be a number from 0 to 1000, and the days from 1 to 365.";

        // The member card's button for their account on the media server.
        public static string MediaAccountLabel(string server, bool isLinked) => isLinked ? $"{server}…" : $"Link {server}…";

        public static string MediaAccountLine(string server, MediaServerLink link) =>
            link == null ? $"{server} account: not linked" : $"{server} account: {AccountName(link.Account, link.Owner != null)}";

        public static string InviteAccountNote(string server) => $"{server} will send them an invite.";

        public static string MemberNotAdded(string name, ulong discordId) =>
            $"**{name}** (<@{discordId}>) isn't a Requestarr user. **{AddMemberLabel}** creates their role, private channel and panel; each type starts at its instance's default access for new members, set in the web app's Connections.";

        public static string ConfirmRemove(string name) =>
            $"Remove **{name}**? Their channel is archived and their role deleted; their request history is kept.";

        public static string PendingLink(MediaServers.MediaServerProvider provider, string username, bool ownsServer = false) =>
            $"Waiting for you: a {provider} link request as {AccountName(username, ownsServer)}.";

        public static string LimitOption(ContentType type, UserMediaAccess access) =>
            $"{Label(type)} limit (now {(access?.QuotaLimit is { } limit ? $"{limit} per {(int)(access.QuotaWindow ?? TimeSpan.FromDays(7)).TotalDays} days" : "none")})";

        public static string MemberRequestsHeader(string name, int count) => $"**{name}'s requests** · {count}";

        public static string UsersHeader(int count) => $"**Users** · {count}";

        public static string RequestChoice(Request request, string owner) =>
            DiscordLimits.Truncate($"#{request.Id} {request.Label} · {Label(request.Status)} · {owner}", DiscordLimits.OptionLabelLength);

        // A library title's kind, after its name in a list of titles: "Heat (1995) · movie".
        public static string KindWord(ContentType type) => type switch
        {
            ContentType.Tv => "show",
            ContentType.Music => "music",
            _ => "movie"
        };

        // A library title in a list or on its card: a show and a movie can have one name.
        public static string TitleAndKind(string title, ContentType type) => $"{title}{Dot}{KindWord(type)}";

        // A library title sent without picking one from the list.
        public const string WhichOne = "Which one?";
        public const string TitlePlaceholder = "Title";

        public static string NothingMatches(string typed) => $"Nothing in the library matches **{DiscordLimits.Truncate(typed?.Trim(), DiscordLimits.OptionLabelLength)}**.";

        // Connection states: what the admins are told, and what users see while an instance is down.
        public static ContentType TypeOf(Backends.BackendInstance instance) => instance.Implementation switch
        {
            Backends.BackendImplementations.Sonarr => ContentType.Tv,
            Backends.BackendImplementations.Lidarr => ContentType.Music,
            _ => ContentType.Movie
        };

        public static string InstanceDownAlert(Backends.BackendInstance instance) =>
            $"⚠️ **{instance.Name} can't be reached** since <t:{new DateTimeOffset(DateTime.SpecifyKind(instance.DownSince ?? DateTime.UtcNow, DateTimeKind.Utc)).ToUnixTimeSeconds()}:f> ({Label(TypeOf(instance))}). " +
            $"Users still see {Label(TypeOf(instance))}, but new {Label(TypeOf(instance))} requests tell them requests are paused; nobody's access changes. Requestarr checks again every minute and says here when it's back.";

        public static string InstanceBackAlert(Backends.BackendInstance instance, TimeSpan downFor) =>
            $"✅ **{instance.Name} is back** after {Duration(downFor)}. {Label(TypeOf(instance))} requests work again.";

        public static string Duration(TimeSpan span) => span switch
        {
            { TotalMinutes: < 90 } => Plural(Math.Max(1, (int)Math.Round(span.TotalMinutes)), "minute"),
            { TotalHours: < 48 } => $"{span.TotalHours:0.#} hours",
            _ => $"{span.TotalDays:0.#} days"
        };

        public static string RequestsPaused(ContentType type) =>
            $"{Label(type)} requests are paused right now: the app that downloads them can't be reached. Requestarr keeps trying, and the admin is alerted if it stays down.";

        // While no instance takes a type's other requests (it was turned off or deleted): no server named.
        public static string RequestsPausedForNow(ContentType type) =>
            $"{Label(type)} requests are paused for now. The admin knows, and they'll work again once it's sorted.";

        // The purpose that takes a type's requests no other instance is for, in the web app's words.
        public static string AllOtherLabel(ContentType type) => type switch
        {
            ContentType.Movie => "All other movies",
            ContentType.Music => "All other music",
            _ => "All other shows"
        };

        public static string NoAllOtherWaiting(ContentType type) =>
            $"⏸️ **No {Backends.BackendImplementations.ForContentType(type)} takes {AllOtherLabel(type).ToLowerInvariant()}**, so those requests are paused. " +
            $"In the web app, open Settings, then Connections (or the provisioning file, where one is used), and set one to {AllOtherLabel(type)}. This stays here until one is.";

        public static string TypeNotAvailable(ContentType type) => $"{Label(type)} can't be requested here yet.";

        public static string NotConnectedYet(string name, ContentType type) =>
            $"Saved. {name} won't see {Label(type)} until a {Backends.BackendImplementations.ForContentType(type)} instance is connected in Requestarr.";

        // Outages announced to users: plain words, what's affected, and that the admin knows.
        public const string AnnounceLabel = "Announce to users";

        public static string AnnounceOffer(TimeSpan after) =>
            $"Still down after {Duration(after)}. **{AnnounceLabel}** posts a short notice in #{ChannelLayout.AnnouncementsChannelName}; if you do, the recovery is announced there too.";

        public static string AlertAnnounced(string admin) => $"📣 Announced to users by {admin}. The recovery will be announced there too.";

        public static string AlertNowBack(TimeSpan downFor, bool announced) =>
            $"✅ Back after {Duration(downFor)}.{(announced ? " The recovery was announced to users." : string.Empty)}";

        public static string AnnounceNotDown(string instance) =>
            instance == null ? "That instance no longer exists." : $"{instance} is back already, so there's nothing to announce.";

        public static string AlreadyAnnounced(string instance) => $"This {instance} outage was already announced to users.";

        public const string AnnounceFailed = "Couldn't post in the announcements channel. Check that it exists and that the bot can post there.";

        public static string Announced(string instance) =>
            $"Posted in #{ChannelLayout.AnnouncementsChannelName}. When {instance} is back, the recovery is announced there too.";

        public static string OutageNotice(ContentType type, bool partly) =>
            $"⚠️ **{(partly ? "Some " : string.Empty)}{Label(type)} requests are paused**\n" +
            $"Requestarr can't pass {(partly ? "some " : string.Empty)}new {Label(type)} requests on right now. The admin knows and is working on it. " +
            "Everything you already asked for is safe, and there'll be a message here when it works again.";

        public static string OutageOverNotice(ContentType type, TimeSpan downFor) =>
            $"✅ **{Label(type)} requests work again**\nEverything is back to normal after {Duration(downFor)}. Thanks for your patience.";

        // What's new, as cards: one line per version in the channels, the full card privately on Read changes.
        public const string ReadChangesLabel = "Read changes";
        public const string VersionNotesContinued = " (continued)";

        // A version's groups of changes, as Sonarr's and Radarr's updates name them.
        public static string ChangeKindLabel(Announcements.ChangeKind kind) => kind switch
        {
            Announcements.ChangeKind.New => "New",
            Announcements.ChangeKind.Fixed => "Fixed",
            _ => "Changed"
        };

        // A version's card in the channels: the version and the day it was made, the way Discord readers write dates
        // (the year only when it isn't this one), then its main change and how many more there are.
        public static string VersionCardTitle(string version, DateTime? date, int thisYear)
        {
            if (!date.HasValue)
            {
                return $"Requestarr {version}";
            }

            var format = date.Value.Year == thisYear ? "MMMM d" : "MMMM d, yyyy";
            return $"Requestarr {version} · {date.Value.ToString(format, System.Globalization.CultureInfo.InvariantCulture)}";
        }

        public static string NewComposeFile(string link) => $"📄 **This build needs a new compose file:** [get it here]({link}), paste it over the old one, then Build.";

        // The same in the admin channel, where the build's card isn't.
        public const string BuildNeedsComposeStart = "📄 **Requestarr ";
        public static string BuildNeedsComposeFile(string version, string link) => $"{BuildNeedsComposeStart}{version} needs a new compose file:** [get it here]({link}), paste it over the old one, then Build.";

        public static string VersionCardSummary(string mainChange, int others) =>
            others > 0 ? $"{mainChange}, and {others} more" : mainChange;

        public static string VersionCardFullTitle(string version, DateTime? date) =>
            $"Requestarr {version}{(date.HasValue ? $" · {date.Value.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty)}";

        // QA's card for Unreleased: everything since the last build the beta testers got.
        public const string SinceLastBeta = "since the last beta";

        public static string VersionNotFound(Version version) => $"Requestarr {BuildInfo.Display(version)}'s changes aren't in this version of Requestarr.";

        // The welcome channel: what Requestarr is, and the button to ask for access. Everyone in the server reads it.
        public const string RequestAccessLabel = "Request access";

        // The welcome channel's message (the owner's wording, 2026-12-29), a card: a big heading, then normal-size text.
        public static string WelcomeMessage(IReadOnlyList<ContentType> types) =>
            "# Welcome to Requestarr\n" +
            $"Ask for {AskedForThings(types.Count == 0 ? new[] { ContentType.Movie, ContentType.Tv } : types)}, and it's added to the library.\n\n" +
            "**New here? Start with the button below**\n" +
            $"1. Press **{RequestAccessLabel}** and send the short form. You don't need a title yet.\n" +
            "2. An admin lets you in. You'll get a private message.\n" +
            "3. You get your own private channel. Type **/request** there and pick your first title.\n" +
            "4. You're told when it's ready.\n\n" +
            "**Already have access?**\n" +
            $"Your channel is under **{ChannelLayout.UsersCategoryName}**.";

        // "a movie, a show or music".
        private static string AskedForThings(IReadOnlyList<ContentType> types)
        {
            var things = types.OrderBy(t => t).Select(t => t switch
            {
                ContentType.Movie => "a movie",
                ContentType.Tv => "a show",
                _ => Label(t).ToLowerInvariant()
            });

            return Listed(things.ToList(), "or");
        }

        // "movies, TV shows and music".
        private static string KindNames(IEnumerable<ContentType> types)
        {
            var names = types.OrderBy(t => t).Select(t => t switch
            {
                ContentType.Movie => "movies",
                ContentType.Tv => "TV shows",
                _ => Label(t).ToLowerInvariant()
            });

            return Listed(names.ToList(), "and");
        }

        public static string Listed(IReadOnlyList<string> names, string word) =>
            names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} {word} {names[^1]}";

        // The blocked channel's one message, a card; only someone holding the blocked role sees it. The owner's words:
        // the block is a pause an admin lifts (Unblock), not a verdict.
        public const string BlockedTitle = "Access requests paused";

        public const string BlockedExplanation = "The request button was pressed too many times in a short while, so Requestarr has paused access requests from you. " + BlockedLift;

        private const string BlockedLift = "An admin can lift the pause; send them a message and they'll take a look.";

        public const string BlockedMessage = "## " + BlockedTitle + "\n" + BlockedExplanation;

        public const uint WelcomeColor = 0x1BB3A6;
        public const uint BlockedColor = 0xD9534F;

        // Answers to a press of Request access, privately.
        public const string WelcomeBlocked = "Requestarr has paused access requests from you. " + BlockedLift;
        public const string WelcomeBlockedNow = BlockedExplanation;
        public const string WelcomeSuspended = "Your Requestarr access is paused right now. If you think that's a mistake, message the server admin.";

        public static string WelcomeAlreadyIn(string channelId) => $"You're already in: your request channel is <#{channelId}>.";

        // Their request is with the admins: said when it's sent, and at every press while it waits.
        public static string WelcomeSent(IReadOnlyCollection<ContentType> types) =>
            "**Sent. Now an admin takes a look**\n" +
            (types.Count == 0 ? string.Empty : $"You asked for {KindNames(types)}. ") +
            "There's nothing else to do. When you're let in, you'll get a private message with a link to your channel.";

        public const string ChangeAskLabel = "Change what I asked for";

        public static string AccessRequestNotChanged(TimeSpan left) => $"That change wasn't saved: you've made a few in a row. {WelcomeSlowDown(left)}";

        // A form or button from before an update that it no longer fits.
        public const string WelcomeFormChanged = $"This form is out of date. Press **{RequestAccessLabel}** again.";

        // The earlier media server button, on a welcome message Discord still shows someone.
        public const string MediaAccessAfterApproval = $"You ask for that from your own channel now. New here? Press **{RequestAccessLabel}** first.";

        public static string WelcomeDeniedWait(string reason, DateTime from) =>
            $"Your last request was declined{ReasonSentence(reason)} You can ask again <t:{Unix(from)}:R>.";

        // ": the reason." (with a full stop unless it has its own), or just "." without one.
        private static string ReasonSentence(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                return ".";
            }

            var trimmed = reason.Trim();
            return ".!?".Contains(trimmed[^1]) ? $": {trimmed}" : $": {trimmed}.";
        }

        public static string WelcomeSlowDown(TimeSpan left) => $"Please wait {Wait(left)} before trying again.";

        private static string Wait(TimeSpan left) =>
            left.TotalSeconds < 90 ? $"{Math.Max(1, (int)Math.Ceiling(left.TotalSeconds))} seconds" : Duration(left);

        // What an admin's help calls a media server while none is connected.
        public const string AnyMediaServer = "media server";

        public const string NoMediaServer = "No media server is connected to Requestarr, so there's nothing to ask for there yet.";

        // The private form a Request access click opens. offered: every kind there is to ask for; picked: those in the menu
        // now, all of them at first. note: the one already sent, when they change what they asked for.
        public static string AccessForm(IReadOnlyCollection<ContentType> offered, IReadOnlyCollection<ContentType> picked, string note)
        {
            const string titlesLater = "You'll choose titles after you're let in.";
            var yourNote = note == null ? string.Empty : $"\nYour note: “{note}”";

            if (offered.Count < 2)
            {
                var asking = offered.Count == 0 ? "join" : $"request {KindNames(offered)}";

                return $"You're asking to {asking}. {titlesLater}{yourNote}";
            }

            var menu = picked.Count == offered.Count
                ? $"Everything is picked. Remove what you don't want, or just press **{SendAskLabel}**."
                : $"Pick what you want, then press **{SendAskLabel}**.";

            return $"**What do you want to be able to ask for?**\n{menu} {titlesLater}{yourNote}";
        }

        public const string SendAskLabel = "Send";

        public static string AccessNoteButton(string note) => note == null ? "Add a note" : "Change the note";

        public const string AccessFormTitle = "Request access to Requestarr";
        public const string AccessNoteLabel = "A note for the admin (optional)";

        public static string MediaUsernameLabel(MediaServerProvider provider) => $"Your {provider} username or email";

        // Admins ask like everyone, and get their channel straight away.
        public static string AdminChannelReady(string channelId) =>
            $"Your request channel is ready: <#{channelId}>. As an admin, what you request there is approved automatically.";

        // The same, as a suggestion under the command, where a channel link can't be shown.
        public const string RequestInOwnChannel = "This channel is for admin actions. Make your requests in your own channel.";

        public static string AdminRequestsInOwnChannel(string channelId) => channelId != null
            ? $"This channel is for admin actions. Make your requests in your own channel: <#{channelId}>."
            : $"This channel is for admin actions. Press **{RequestAccessLabel}** in #{ChannelLayout.WelcomeChannelName} to get your own request channel; as an admin it's ready straight away.";

        // The card in the admin channel and in /admin requests.
        public const string ApproveAccessLabel = "Approve…";
        public const string AutomaticForAdmins = "Requestarr (automatic for admins)";
        public const string DenyAccessReasonLabel = "Reason they'll see (optional)";
        public const string AddWithAccessLabel = "Add with this access";

        public static string AccessRequestAdminCard(Access.AccessRequest request)
        {
            var lines = new List<string>
            {
                $"🙋 **Access request** from **{request.DisplayName}** (<@{request.DiscordUserId}>), asked <t:{Unix(request.Requested)}:R>",
                request.ContentTypes.Any() ? $"Would like: {string.Join(", ", request.ContentTypes.Select(Label))}" : "Would like: access (no type picked)"
            };

            if (request.MediaProvider is { } provider)
            {
                lines.Add($"Also {provider}, as `{request.MediaUsername}`");
            }

            if (!string.IsNullOrWhiteSpace(request.Note))
            {
                lines.Add($"Note: “{request.Note}”");
            }

            return string.Join("\n", lines);
        }

        public static string AccessLevelsPrompt(string name) =>
            $"**Approve {name}**\nChoose their access for each type, then **{AddWithAccessLabel}**. It adds them exactly as **{AddMemberLabel}** on the admin panel does.";

        public static string AccessRequestApprovedCard(string admin, string channelId) =>
            $"✅ Approved by {admin}{(channelId != null ? $": their channel is <#{channelId}>." : ".")}";

        public static string AccessRequestDeniedCard(Access.AccessRequest request, string admin) =>
            $"❌ Declined by {admin}{ReasonSentence(request.Reason)}";

        public static string AccessRequestApprovedMember(string channelId) =>
            $"You're in! Open {(channelId == null ? "your channel" : $"<#{channelId}>")} and type **/request** to ask for your first title.";

        public static string AccessRequestDeniedMember(string reason, DateTime? askAgain) =>
            $"Your Requestarr access request was declined{ReasonSentence(reason)}" +
            (askAgain.HasValue ? $" You can ask again <t:{Unix(askAgain.Value)}:R>." : string.Empty);

        // Blocks: one notice to the admins, an Unblock button on the notice and the member card.
        public const string UnblockLabel = "Unblock";
        public const string NotBlocked = "They aren't blocked.";

        public static string BlockedAdminNotice(ulong discordId, string name) =>
            $"🚫 **{name ?? "A member"}** (<@{discordId}>) pressed **{RequestAccessLabel}** too many times in a short while, so Requestarr paused their access requests. " +
            $"They now see only #{ChannelLayout.BlockedChannelName}, which tells them an admin can lift the pause. **{UnblockLabel}** lifts it, as does removing their **{ChannelLayout.BlockedRoleName}** role.";

        public static string BlockedLine(DateTime since) => $"🚫 Access requests paused since <t:{Unix(since)}:R> (repeated clicks on {RequestAccessLabel}).";

        public static string Unblocked(ulong discordId) => $"<@{discordId}>'s access requests are no longer paused: they see the welcome channel again and can ask for access.";

        public static string UnblockedByHand(ulong discordId) => $"<@{discordId}>'s access requests are no longer paused: their {ChannelLayout.BlockedRoleName} role was removed in Discord.";

        // /admin requests: one thing waiting on the admin at a time, oldest first.
        public const string WalkDone = "Nothing left waiting on you. 🎉";
        public const string AlreadyHandled = "That one was already handled; here's the next.";
        public const string SkipLabel = "Skip";
        public const string StartOverLabel = "Start over";
        public const string SearchAgainLabel = "Search again";
        public const string RetrySendLabel = "Try adding again";
        public const string CheckNowLabel = "Check now";
        public const string Requester = "asked";
        public const string Follower = "follows";

        public static string WalkHeader(int position, int total) => $"**Waiting on you** · {position} of {total}";

        public static string WalkEnd(int left) =>
            $"That's the end of the list. {left} skipped item{(left == 1 ? string.Empty : "s")} still wait{(left == 1 ? "s" : string.Empty)}; **{StartOverLabel}** goes through them again.";

        public static string PanelPendingQueueCount(int count) => count > 0 ? $"{PanelPendingQueue} ({count})" : PanelPendingQueue;

        public static string WaitingSince(Request request) =>
            $"Request #{request.Id} for {request.Label} is waiting for approval since <t:{Unix(request.Requested)}:R>.";

        // What went wrong with an approved request, in plain words, and what the buttons do.
        public static string TroubleText(Request request, string instance)
        {
            if (request.Status == RequestStatus.Failed)
            {
                return $"Request #{request.Id} for {request.Label} couldn't be added to {instance}{Because(request.DecisionReason)}. **{RetrySendLabel}** once that's fixed; **{CancelLabel}** drops it; **{AlreadyAvailableLabel}** closes it if you have the title another way.";
            }

            if (request.Progress == DownloadProgress.Failed)
            {
                return $"The download for request #{request.Id} ({request.Label}) failed{Because(request.ProgressDetail)}. {instance} usually blocklists that release and tries another by itself. **{SearchAgainLabel}** asks it to look now; **{CancelLabel}** stops the search (nothing is deleted); **{AlreadyAvailableLabel}** closes it if you have the title another way.";
            }

            return $"The download for request #{request.Id} ({request.Label}) is stuck{Because(request.ProgressDetail)}. **{SearchAgainLabel}** asks {instance} for another release (the stuck download stays in your download client until you remove it there); **{CancelLabel}** stops the search (nothing is deleted); **{AlreadyAvailableLabel}** closes it if you have the title another way.";
        }

        public static string PlexLinkWaiting(string name, string discordId, MediaServers.MediaServerProvider provider, string username, DateTime since, bool ownsServer = false) =>
            $"**{name}** (<@{discordId}>) asks for {provider} access as {AccountName(username, ownsServer)}, since <t:{Unix(since)}:R>.";

        public static string InstanceWaiting(Backends.BackendInstance instance) =>
            InstanceDownAlert(instance) + $"\nNothing to decide: this stays here until it's back. **{CheckNowLabel}** tries it again now.";

        public static string PersonLine(string name, string role, ContentType type, AccessState state, int used, int? limit, int days, int pending) =>
            $"• **{name}** ({role}): {Label(type)} {Label(state)} · {used}{(limit.HasValue ? $" of {limit}" : string.Empty)} {Label(type)} request{(used == 1 && !limit.HasValue ? string.Empty : "s")} in {days} days{(limit.HasValue ? string.Empty : " (no limit)")} · {pending} waiting for approval";

        // A request added with a series fix: why, so a fix that stops downloads can be found.
        public static string FixLine(string reason) => $"Series fix: {reason}";

        public static string NothingToSearch(Request request) => $"Request #{request.Id} isn't in the library, so there's nothing to search for.";

        public static string NothingToRetry(Request request) => $"Request #{request.Id} isn't waiting to be added again; it's {Label(request.Status)}.";

        public static string SearchingAgain(Request request, string instance) => $"Asked {instance} to search for {request.Label} (request #{request.Id}) again.";

        public static string AccessSelectPlaceholder(ContentType type) => $"{Label(type)} access";

        public static string LevelLabel(AccessState state) => Capitalize(Label(state));

        public const string MorePlaceholder = "Limits, their requests…";

        public static string InstanceBackNow(string instance) => $"{instance} answers again.";

        public static string StillDown(string instance) => $"{instance ?? "That instance"} still can't be reached.";

        private static long Unix(DateTime value) => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeSeconds();

        // /replace: a member flags a bad copy (an episode, a movie, an album or track); its file goes, the release it came
        // from is blocked, another is searched for.
        public const string ReasonWrongVersionChoice = "Wrong version (a different cut or edition)";
        public const string ReasonPictureChoice = "Picture problem (colors, artifacts)";
        public const string ReasonAudioChoice = "Audio problem";
        public const string ReasonOtherChoice = "Other (you'll say what)";
        public const string FlagShowNotFound = "That title isn't in the library. Pick one from the list as you type.";
        public const string FlagEpisodeNotFound = "That episode has no file to replace.";
        public const string FlagMovieNoFile = "That movie has no file to replace.";
        public const string FlagMusicNotFound = "That album or track has no file to replace.";
        public const string WholeAlbumChoice = "The whole album";

        // The /replace card.
        public const string ReplaceSeasonPlaceholder = "Season";
        public const string ReplaceEpisodePlaceholder = "Episode";
        public const string ReplaceAlbumPlaceholder = "Album";
        public const string ReplaceTrackPlaceholder = "Track";
        public const string ReplaceReasonPlaceholder = "What's wrong";
        public const string ReplaceLabel = "Replace";
        public const string ReplacePickFirst = "Pick everything on the card first.";
        public const string ReplaceNoteTitle = "What's wrong?";
        public const string ReplaceNoteLabel = "What's wrong with it";
        public const string Replacing = "Replacing…";
        public const string ReplaceNoteNeeded = "Say what's wrong, then press Replace again.";
        public const string EarlierChoice = "◀ Earlier";
        public const string LaterChoice = "Later ▶";

        public static string ReplaceCardText(string title) => $"**Replace a bad copy of {title}**";

        public const string UnfollowLabel = "Unfollow";
        public const string FlagNotYours = "That's someone else's flag.";

        // When the Sonarr a flag was on is gone, its words name it this way.
        public const string Downloader = "The app that downloads it";

        public static string FlagReasonLabel(BadEpisodes.FlagReason reason) => reason switch
        {
            BadEpisodes.FlagReason.WrongVersion => "Wrong version",
            BadEpisodes.FlagReason.Picture => "Picture problem",
            BadEpisodes.FlagReason.Audio => "Audio problem",
            _ => "Other"
        };

        public static string FlagReasonLine(BadEpisodes.FlagReason reason, string note)
        {
            var line = $"**Reason:** {FlagReasonLabel(reason)}";
            return string.IsNullOrWhiteSpace(note) ? line : $"{line}: {note.Trim()}";
        }

        public static string FlagDropFailed(string instance) => $"{instance} couldn't drop the file, so nothing changed. Try again in a minute.";

        // The answer to /replace: what's being replaced and why, and what happened to the bad copy.
        public static string ReplacingLine(string title, BadEpisodes.FlagReason reason, string note, bool blocked)
        {
            var why = string.IsNullOrWhiteSpace(note) ? FlagReasonLabel(reason) : $"{FlagReasonLabel(reason)}: {note.Trim()}";
            return $"Replacing {title} ({why}). The bad copy is removed{(blocked ? " and blocked" : string.Empty)}, and a new one is on its way.";
        }

        public static string TrackChoice(int number, string title) => $"{number}. {title}";

        public static string EpisodeLabel(int season, int episode, string title)
        {
            var code = $"S{season:00}E{episode:00}";
            return string.IsNullOrWhiteSpace(title) ? code : $"{code} · {title}";
        }

        public static string EpisodeChoice(int episode, string title) => string.IsNullOrWhiteSpace(title) ? $"Episode {episode}" : $"Episode {episode}: {title}";

        public static string FlagHeader(BadEpisodes.FlagState state) => state switch
        {
            BadEpisodes.FlagState.Searching => "🔁 **Replacing a bad copy**",
            BadEpisodes.FlagState.Downloading => "⬇️ **Downloading a new version**",
            BadEpisodes.FlagState.Replaced => "✅ **The new version is in**",
            BadEpisodes.FlagState.NotFound => "⚠️ **No other version found**",
            BadEpisodes.FlagState.SearchFailed => "⚠️ **The search failed**",
            _ => "⚠️ **No new version came in**"
        };

        // What the member is told now. instance: the Sonarr's name; days: how long a download is waited for.
        public static string FlagStatus(BadEpisodes.FlagState state, string instance, int days) => state switch
        {
            BadEpisodes.FlagState.Searching => $"{instance} dropped the file and is searching for another version. You'll hear here when it's in.",
            BadEpisodes.FlagState.Downloading => $"{instance} found another version and is downloading it.",
            BadEpisodes.FlagState.Replaced => "The new version is ready.",
            BadEpisodes.FlagState.NotFound => $"{instance} found no other version. It stays missing, and the admins have been told.",
            BadEpisodes.FlagState.SearchFailed => $"{instance} couldn't search for another version. It stays missing, and the admins have been told.",
            _ => $"Nothing came in within {days} days. It stays missing, and the admins have been told."
        };

        public static string FlagBlockLine(BadEpisodes.BlockOutcome block, string instance) => block switch
        {
            BadEpisodes.BlockOutcome.Blocked => "The release it came from is blocked, so it isn't picked again.",
            BadEpisodes.BlockOutcome.NoRecord => $"{instance} had no record of which release the file came from, so nothing was blocked.",
            _ => "Blocking the release it came from didn't work, so it may be picked again."
        };

        // part: what of the title (an episode, an album or track), or nothing for a movie.
        public static string FlagShowLine(string show, string part) => string.IsNullOrEmpty(part) ? $"**{show}**" : $"**{show}** {part}";

        public static string NowFollowing(string show) => $"You're now following **{show}**.";

        public static string NoLongerFollowing(string show) => $"You're no longer following {show}.";

        // Help's cards.
        public const uint HelpColor = WelcomeColor;
        public const string HelpOpen = "Open";
        public const string HelpAllGuides = "All guides";
        public const string HelpMoreAbout = "More about...";

        public static class Commands
        {
            public const string Admin = "Requestarr admin commands";
            public const string AdminUser = "Open a member's card: add, access, limits, media server, suspend, remove";
            public const string AdminRequests = "Go through everything waiting on you, one at a time";
            public const string RequestOne = "Request a movie or TV show";
            public const string History = "Post your imported requests from before in your channel, once";
            public const string Help = "How to use Requestarr";
            public const string AdminHistory = "Post imported requests in a member's channel, or everyone's";
            public const string OptionHistoryMember = "One member; leave it out for the whole server";
            public const string AdminHelp = "Help for admins";
            public const string OptionRequestType = "What to request (only types you have access to)";
            public const string OptionRequestQuery = "Title to search for, or tmdb:603 / tvdb:12345";
            public const string OptionMember = "The server member";
            public const string Replace = "Replace a bad copy: the wrong version, or picture or sound problems";
            public const string OptionReplaceTitle = "The title, from what's downloaded";
        }
    }
}
