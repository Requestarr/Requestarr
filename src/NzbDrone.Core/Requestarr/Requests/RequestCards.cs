using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.Editions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Requests
{
    public static class RequestRoutes
    {
        public const string Pick = "req-pick";
        public const string Results = "req-res";
        public const string Make = "req-make";
        public const string Follow = "req-follow";

        // Follow on a card in the members' feed ({requestId}).
        public const string FeedFollow = "feed-follow";
        public const string TvPage = "req-tv-page";
        public const string TvReview = "req-tv-review";
        public const string TvAll = "req-tv-all";
        public const string TvChoose = "req-tv-choose";
        public const string TvPick = "req-tv-pick";
        public const string TvConfirm = "req-tv-ok";
        public const string TvBack = "req-tv-back";

        // A member's ask to switch an anime show's language ({tvdbId}:{d|s}); on cards from before the default language,
        // the Dub and Sub choice.
        public const string TvLanguage = "req-tv-lang";

        // An admin's own switch from the request's card: {requestId}:{d|s}.
        public const string SwitchLanguage = "req-lang-switch";

        // An ask's card in the admin channel: {askId}.
        public const string ApproveLanguage = "req-lang-approve";
        public const string DenyLanguage = "req-lang-deny";
        public const string Cancel = "req-cancel";

        // A movie's or show's Version menu: {type}:{externalId}[:{query}]. The version picked then rides last on the
        // card's own buttons and menus.
        public const string Version = "req-ver";
        public const string Approve = "req-approve";
        public const string Available = "req-available";
        public const string Deny = "req-deny";

        // Admin cancel from the request card (pending, or sent but nothing downloading yet).
        public const string AdminCancel = "req-admin-cancel";

        // Adding seasons to a TV request: open the picker, page, pick, add, back.
        public const string AddSeasons = "req-add";
        public const string AddPage = "req-add-page";
        public const string AddPick = "req-add-pick";
        public const string AddConfirm = "req-add-ok";
        public const string AddBack = "req-add-back";
        public const string DenyReason = "req-deny-reason";
        public const string CancelReason = "req-cancel-reason";
        public const string ReasonField = "reason";

        // Season picker on cards posted before the two-path season flow; still handled.
        public const string Seasons = "req-seasons";
    }

    // One request is one Discord message that changes in place: results, details, seasons,
    // confirmation, then a final status. Kept within Discord's limits (25 options, 100-character
    // labels and custom IDs).
    public static class RequestCards
    {
        public const int OverviewLength = 700;

        // The Version menu's first choice: no version picked.
        public const string ServerDefault = "default";

        public const uint DetailColor = 0x5865F2;
        public const uint SentColor = 0x2ECC71;
        public const uint PendingColor = 0xF1C40F;
        public const uint FollowingColor = 0x3498DB;
        public const uint RefusedColor = 0xE74C3C;
        public const uint CancelledColor = 0x95A5A6;

        // Choose seasons shows this many regular seasons per page; specials share page 1.
        public const int SeasonsPerPage = DiscordLimits.ChoicesPerMenu - 1;

        public static string TypeKey(ContentType type) => type switch
        {
            ContentType.Tv => "tv",
            ContentType.Music => "music",
            _ => "movie"
        };

        public static ContentType? ParseTypeKey(string key) => key switch
        {
            "tv" => ContentType.Tv,
            "movie" => ContentType.Movie,
            "music" => ContentType.Music,
            _ => null
        };

        public static InteractionReply SearchResults(ContentType type, string query, IReadOnlyList<MediaLookupResult> results, bool castFromTmdb)
        {
            var hasCast = castFromTmdb && results.Any(r => r.Cast.Any());
            var content = DiscordText.SearchResults(type, query, results.Count) + (hasCast ? "\n" + DiscordText.TmdbSubtext : string.Empty);

            return OpenCardLook.Box(content, new InteractionReply
            {
                SelectMenu = new InteractionSelectMenu
                {
                    CustomId = PickId(type, query),
                    Placeholder = DiscordText.SearchPlaceholder,
                    Options = results.Take(DiscordLimits.ChoicesPerMenu).Select(r => new InteractionSelectOption(
                        DiscordLimits.Truncate(Titles.WithYear(r.Title, r.Year), DiscordLimits.OptionLabelLength),
                        r.ExternalId(type).ToString(),
                        ResultLine(r))).ToList()
                }
            });
        }

        // The query rides along (when it fits) so the details step can offer "Back to results".
        public static string PickId(ContentType type, string query)
        {
            var withQuery = $"{RequestRoutes.Pick}:{TypeKey(type)}:{query}";
            return query != null && withQuery.Length <= DiscordLimits.CustomIdLength ? withQuery : $"{RequestRoutes.Pick}:{TypeKey(type)}";
        }

        // "2024 · Apple TV+ · Joel Edgerton, Jennifer Connelly, Alice Braga", or with no cast
        // "2024 · Apple TV+ · Drama". Cast names are dropped from the end to fit 100 characters.
        public static string ResultLine(MediaLookupResult item)
        {
            var lead = new List<string>();

            if (item.LibraryId.HasValue)
            {
                lead.Add(DiscordText.InLibraryShort);
            }

            if (item.Year.HasValue)
            {
                lead.Add(item.Year.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (item.Maker != null)
            {
                lead.Add(item.Maker);
            }

            for (var names = item.Cast.Count; names > 0; names--)
            {
                var line = string.Join(DiscordText.Dot, lead.Append(string.Join(", ", item.Cast.Take(names))));

                if (line.Length <= DiscordLimits.OptionLabelLength)
                {
                    return line;
                }
            }

            var withGenre = item.Genres.Any() ? lead.Append(item.Genres.First()) : lead;

            return DiscordLimits.Truncate(string.Join(DiscordText.Dot, withGenre), DiscordLimits.OptionLabelLength);
        }

        // What the card says about a title's current state, or null when it can be requested.
        public static string StateLine(TitleState state)
        {
            if (InLibraryAndDone(state))
            {
                return DiscordText.StateInLibrary;
            }

            if (state.Active == null)
            {
                return null;
            }

            if (state.CallerOwnsActive)
            {
                return DiscordText.StateYours(state.Active.Status, state.Active.Id);
            }

            if (state.CallerFollows)
            {
                return DiscordText.StateFollowing(state.Active.Id);
            }

            return state.Active.HasRequester
                ? DiscordText.StateRequested(state.ActiveOwner, state.Active.Status, state.Active.Id)
                : DiscordText.StateRecorded(state.Active.Status, state.Active.Id);
        }

        // In the library with nothing on its way. A sent request still downloading is listed by
        // Sonarr / Radarr already, but isn't there yet: others can follow it to hear when it is. An artist in the library
        // may still lack the albums a member wants, so it's never done.
        public static bool InLibraryAndDone(TitleState state) => state.InLibrary && state.Active?.IsTracked != true && !state.IsMusic;

        // Anime already in the library or requested: the card shows its language, and the ask to switch it.
        private static bool ShowsAnimeLanguage(TitleState state) =>
            state.Anime != null && state.Language.HasValue && (state.Item.LibraryId.HasValue || state.Active != null);

        public static InteractionReply Detail(ContentType type, TitleState state, string query = null)
        {
            var item = state.Item;
            var externalId = item.ExternalId(type).Value;
            var lines = new List<string> { DiscordText.BlockHeader(type, DiscordText.StepDetails) };
            var buttons = new List<InteractionButton>();
            InteractionSelectMenu menu = null;

            if (InLibraryAndDone(state))
            {
                lines.Add(DiscordText.StateInLibrary);
            }
            else if (state.Active != null)
            {
                lines.Add(StateLine(state));
                buttons.AddRange(RequestedButtons(type, state, externalId));
                (menu, var switchButton, var qualityLines) = MusicCards.ActiveQuality(state);
                lines.AddRange(qualityLines);

                if (switchButton != null)
                {
                    buttons.Add(switchButton);
                }
            }
            else if (state.IsMusic)
            {
                lines.AddRange(NewRequestLines(type, state));
                (menu, var musicButtons, var musicLines) = MusicCards.NewRequest(state);
                lines.AddRange(musicLines);
                buttons.AddRange(musicButtons);
            }
            else
            {
                lines.AddRange(NewRequestLines(type, state));
                buttons.AddRange(NewRequestButtons(type, externalId, state.Version));
            }

            if (ShowsAnimeLanguage(state))
            {
                lines.Add(DiscordText.CurrentlySetTo(state.Language.Value));
                AddLanguageAsk(state, externalId, lines, buttons);
            }

            var back = ResultsButton(type, query);

            if (back != null)
            {
                buttons.Add(back);
            }

            menu ??= VersionMenu(type, state, externalId, query);

            // Cancel on a request they already made, or the way back to the results, isn't something the card waits for. Nor
            // is a menu alone: one that has to be picked from comes with the button that follows it.
            var isOpen = buttons.Any(b => !b.CustomId.StartsWith($"{RequestRoutes.Cancel}:", StringComparison.Ordinal) && !b.CustomId.StartsWith($"{RequestRoutes.Results}:", StringComparison.Ordinal));

            return new InteractionReply
            {
                IsOpen = isOpen,
                Content = string.Join("\n", lines),
                Embeds = new List<InteractionEmbed> { Card(type, item, isOpen ? OpenCardLook.Color : DetailColor) },
                SelectMenu = menu,
                Buttons = buttons
            };
        }

        // The versions there are of the title, the server default first; null while there's nothing to choose.
        private static InteractionSelectMenu VersionMenu(ContentType type, TitleState state, int externalId, string query)
        {
            if (!state.Versions.Any())
            {
                return null;
            }

            var id = $"{RequestRoutes.Version}:{TypeKey(type)}:{externalId}";
            var withQuery = $"{id}:{query}";
            var serverDefault = new InteractionSelectOption(DiscordText.ServerDefaultVersion(state.DefaultVersion.NameOn(type)), ServerDefault);

            return new InteractionSelectMenu
            {
                CustomId = query != null && withQuery.Length <= DiscordLimits.CustomIdLength ? withQuery : id,
                Placeholder = DiscordText.VersionLabel,
                Options = state.Versions.Select(v => new InteractionSelectOption(v.NameOn(type), v.Key, null, v == state.Version))
                    .Prepend(serverDefault).ToList()
            };
        }

        // The version a button or menu carries last, or nothing.
        private static string With(Edition version) => version == null ? string.Empty : $":{version.Key}";

        // A title nobody has open: why it was turned down last time, and for anime the language it will get.
        private static IEnumerable<string> NewRequestLines(ContentType type, TitleState state)
        {
            if (state.LastDenied != null)
            {
                yield return DiscordText.StatePreviouslyDenied(state.LastDenied.DecisionReason);
            }

            if (type == ContentType.Tv && state.Anime != null)
            {
                yield return DiscordText.LanguageLine(state.NewLanguage);
            }
        }

        // A title nobody has open: All seasons and Choose seasons for a show, Request for a movie.
        private static IEnumerable<InteractionButton> NewRequestButtons(ContentType type, int externalId, Edition version)
        {
            if (type == ContentType.Tv)
            {
                yield return new InteractionButton { CustomId = $"{RequestRoutes.TvAll}:{externalId}{With(version)}", Label = DiscordText.AllSeasons, Style = ButtonStyle.Success };
                yield return new InteractionButton { CustomId = $"{RequestRoutes.TvChoose}:{externalId}{With(version)}", Label = DiscordText.ChooseSeasonsLabel, Style = ButtonStyle.Primary };
                yield break;
            }

            yield return new InteractionButton { CustomId = $"{RequestRoutes.Make}:{TypeKey(type)}:{externalId}{With(version)}", Label = DiscordText.RequestLabel, Style = ButtonStyle.Success };
        }

        // A member asks an admin to switch the language; while an ask waits, the card says so instead.
        private static void AddLanguageAsk(TitleState state, int externalId, List<string> lines, List<InteractionButton> buttons)
        {
            if (state.LanguageAsk != null)
            {
                lines.Add(DiscordText.LanguageAskWaiting(state.LanguageAsk.Language, state.LanguageAskBy));
                return;
            }

            var other = AnimeDefaults.Other(state.Language.Value);
            buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.TvLanguage}:{externalId}:{AnimeDefaults.Key(other)}", Label = DiscordText.AskSwitchLabel(other), Style = ButtonStyle.Primary });
        }

        // A title someone already requested: Cancel for its owner while it's pending, Follow for anyone else.
        private static IEnumerable<InteractionButton> RequestedButtons(ContentType type, TitleState state, int externalId)
        {
            if (state.CallerOwnsActive && state.Active.Status == RequestStatus.Pending)
            {
                yield return CancelButton(state.Active.Id);
            }

            if (!state.CallerOwnsActive && !state.CallerFollows)
            {
                yield return new InteractionButton { CustomId = $"{RequestRoutes.Follow}:{TypeKey(type)}:{externalId}{With(state.Version)}", Label = DiscordText.FollowLabel, Style = ButtonStyle.Primary };
            }
        }

        public static int PageCount(MediaLookupResult item) => Math.Max(1, (item.Seasons.Count + SeasonsPerPage - 1) / SeasonsPerPage);

        // The seasons on one page of "Choose seasons": specials first on page 1, then regular seasons.
        public static IReadOnlyList<int> PageSeasons(MediaLookupResult item, int page)
        {
            var regular = item.Seasons.OrderBy(s => s).Skip(page * SeasonsPerPage).Take(SeasonsPerPage);
            return (page == 0 && item.HasSpecials ? new[] { 0 } : Array.Empty<int>()).Concat(regular).ToList();
        }

        // "Choose seasons": every season of any show, a page at a time. Picks are kept in the
        // buttons and menu (Discord keeps no state), shown as already selected, and summed up.
        public static InteractionReply SeasonPicker(TitleState state, int page, SeasonChoice picks)
        {
            var item = state.Item;
            var tvdbId = item.TvdbId.Value;
            var pages = PageCount(item);
            page = Math.Clamp(page, 0, pages - 1);
            picks ??= new SeasonChoice(false, Array.Empty<int>(), false);
            var version = With(state.Version);
            var spec = EncodeSeasons(picks) + version;
            var onPage = PageSeasons(item, page);

            var lines = new List<string> { DiscordText.BlockHeader(ContentType.Tv, DiscordText.StepSeasons), DiscordText.ChooseSeasonsPrompt };

            if (state.Version != null)
            {
                lines.Insert(1, DiscordText.VersionLine(state.Version));
            }

            if (state.Anime != null)
            {
                lines.Insert(1, DiscordText.LanguageLine(state.NewLanguage));
            }

            if (pages > 1)
            {
                lines.Add(DiscordText.SeasonPageHint(Range(item, page), item.Seasons.Count));
            }

            lines.Add(picks.Seasons.Any() || picks.Future ? DiscordText.PickedSoFar(DiscordText.SeasonList(picks.Seasons, picks.Future)) : DiscordText.NothingPickedYet);

            var buttons = new List<InteractionButton>();

            if (page > 0)
            {
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.TvPage}:{tvdbId}:{page - 1}:{spec}", Label = DiscordText.PreviousSeasons(Range(item, page - 1)) });
            }

            if (page < pages - 1)
            {
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.TvPage}:{tvdbId}:{page + 1}:{spec}", Label = DiscordText.NextSeasons(Range(item, page + 1)) });
            }

            var toggled = EncodeSeasons(picks with { Future = !picks.Future }) + version;
            buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.TvPage}:{tvdbId}:{page}:{toggled}", Label = DiscordText.FutureToggle(picks.Future), Style = picks.Future ? ButtonStyle.Primary : ButtonStyle.Secondary });
            buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.TvReview}:{tvdbId}:{spec}", Label = DiscordText.ContinueLabel, Style = ButtonStyle.Success, Disabled = !picks.Seasons.Any() && !picks.Future });
            buttons.Add(BackButton(tvdbId, version));

            var menu = new InteractionSelectMenu
            {
                CustomId = $"{RequestRoutes.TvPick}:{tvdbId}:{page}:{spec}",
                Placeholder = DiscordText.SeasonsPlaceholder,
                MinValues = 0,
                MaxValues = onPage.Count,
                Options = onPage.Select(s => SeasonOption(s, picks.Seasons.Contains(s))).ToList()
            };

            return new InteractionReply
            {
                IsOpen = true,
                Content = string.Join("\n", lines),
                Embeds = new List<InteractionEmbed> { Card(ContentType.Tv, item, OpenCardLook.Color) },
                SelectMenu = onPage.Any() ? menu : null,
                Buttons = buttons
            };
        }

        // One season in a season menu, shown as already selected when it's picked; season 0 is the specials.
        private static InteractionSelectOption SeasonOption(int season, bool picked) => season == 0
            ? new InteractionSelectOption(DiscordText.Specials, "s0", DiscordText.SpecialsHint, picked)
            : new InteractionSelectOption(DiscordText.SeasonLabel(season), $"s{season}", null, picked);

        // A pick on one page replaces that page's picks and keeps the others.
        public static SeasonChoice WithPagePicks(SeasonChoice picks, IReadOnlyCollection<int> pageSeasons, IEnumerable<string> values)
        {
            var chosen = FromMenu(values).Seasons;
            var kept = (picks?.Seasons ?? Array.Empty<int>()).Where(s => !pageSeasons.Contains(s));

            return new SeasonChoice(false, kept.Concat(chosen.Where(pageSeasons.Contains)).Distinct().OrderBy(s => s).ToList(), picks?.Future ?? false);
        }

        private static (int From, int To) Range(MediaLookupResult item, int page)
        {
            var seasons = item.Seasons.OrderBy(s => s).Skip(page * SeasonsPerPage).Take(SeasonsPerPage).ToList();
            return seasons.Any() ? (seasons.First(), seasons.Last()) : (0, 0);
        }

        // The choice restated in plain words, with Request and Back.
        public static InteractionReply Confirm(TitleState state, SeasonChoice choice)
        {
            var tvdbId = state.Item.TvdbId.Value;
            var spec = EncodeSeasons(choice) + With(state.Version);
            var languageLine = state.Anime != null ? "\n" + DiscordText.LanguageLine(state.NewLanguage) : string.Empty;
            var versionLine = state.Version != null ? "\n" + DiscordText.VersionLine(state.Version) : string.Empty;

            return new InteractionReply
            {
                IsOpen = true,
                Content = DiscordText.BlockHeader(ContentType.Tv, DiscordText.StepConfirm) + languageLine + versionLine + "\n" + DiscordText.YouChose(DiscordText.SeasonChoiceText(choice, state.Item.Seasons)),
                Embeds = new List<InteractionEmbed> { Card(ContentType.Tv, state.Item, OpenCardLook.Color) },
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RequestRoutes.TvConfirm}:{tvdbId}:{spec}", Label = DiscordText.RequestLabel, Style = ButtonStyle.Success },
                    new() { CustomId = $"{RequestRoutes.TvPage}:{tvdbId}:0:{spec}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary }
                }
            };
        }

        // The end of a request block: an unmistakable status, the card kept for context.
        public static InteractionReply Final(ContentType type, RequestResult result, string seasonsText = null)
        {
            var (status, color) = result.Outcome switch
            {
                RequestOutcome.Sent => (DiscordText.FinalSent, SentColor),
                RequestOutcome.Pending => (DiscordText.FinalPending, PendingColor),
                RequestOutcome.Following => (DiscordText.FinalFollowing, FollowingColor),
                RequestOutcome.AlreadyAvailable => (DiscordText.FinalAvailable, SentColor),
                RequestOutcome.Failed => (DiscordText.FinalFailed, RefusedColor),
                _ => (DiscordText.FinalRefused, RefusedColor)
            };

            var lines = new List<string> { FinalStatusLine(result, status) };

            if (result.Message != null)
            {
                lines.Add(result.Message);
            }

            if (type == ContentType.Tv && seasonsText != null && (result.Outcome == RequestOutcome.Sent || result.Outcome == RequestOutcome.Pending))
            {
                lines.Add(DiscordText.SeasonsLine(seasonsText));
            }

            if (type == ContentType.Music && result.Request != null && result.Outcome is RequestOutcome.Sent or RequestOutcome.Pending)
            {
                lines.Add(DiscordText.PartsLine(result.Request));
            }

            if (result.Request != null)
            {
                lines.AddRange(HowItWasAdded(result.Request));
            }

            var reply = new InteractionReply
            {
                Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                Embeds = result.Item == null ? new List<InteractionEmbed>() : new List<InteractionEmbed> { Card(type, result.Item, color) }
            };

            if (result.Outcome == RequestOutcome.Pending && result.Request != null)
            {
                reply.Buttons.Add(CancelButton(result.Request.Id));
            }

            if (CanAddSeasons(result.Request) && result.Outcome is RequestOutcome.Sent or RequestOutcome.Pending or RequestOutcome.Following)
            {
                reply.Buttons.Add(AddSeasonsButton(result.Request.Id));
            }

            return reply;
        }

        // How the title was added: the version picked, its anime language, and the series fix it went in with.
        private static IEnumerable<string> HowItWasAdded(Request request)
        {
            if (EditionList.Find(request.Edition) is { } version)
            {
                yield return DiscordText.VersionLine(version);
            }

            if (request.Language.HasValue)
            {
                yield return DiscordText.LanguageLine(request.Language.Value);
            }

            if (request.AppliedFix != null)
            {
                yield return DiscordText.FixLine(request.AppliedFix);
            }
        }

        // The request block's first line: its status, and the request's number when it's about one request (a follow's
        // message names the request it follows already).
        private static string FinalStatusLine(RequestResult result, string status) =>
            result.Request != null && result.Outcome != RequestOutcome.Following ? DiscordText.RequestStatusLine(status, result.Request.Id) : status;

        // A request message showing the request's real state; Cancel only while it is pending.
        // mention: the person the message is for (a reposted message pings them); note: an extra line
        // (for example a sub/dub switch); followerOf: the owner's name when the message is a follower's.
        // A member's request message: it never says which server takes the request.
        public static InteractionReply Status(Request request, MediaLookupResult item, string mention, string note, string followerOf)
        {
            var (status, color, message) = Headline(request);
            var lines = new List<string>();

            if (mention != null)
            {
                lines.Add(mention);
            }

            lines.Add(DiscordText.RequestStatusLine(status, request.Id));
            lines.Add(message);

            if (followerOf != null)
            {
                lines.Add(DiscordText.FollowingOf(followerOf));
            }

            lines.AddRange(SeasonLines(request));
            lines.AddRange(HowItWasAdded(request));

            if (note != null)
            {
                lines.Add(note);
            }

            var reply = new InteractionReply
            {
                Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                Embeds = item == null ? new List<InteractionEmbed>() : new List<InteractionEmbed> { Card(request.ContentType, item, color) },
                KeepEmbeds = item == null,
                EdgeColor = color
            };

            // Only the buttons valid now: Cancel for the owner of a pending request; Add seasons on
            // any open TV request (owner and followers).
            if (request.Status == RequestStatus.Pending && followerOf == null)
            {
                reply.Buttons.Add(CancelButton(request.Id));
            }

            if (CanAddSeasons(request))
            {
                reply.Buttons.Add(AddSeasonsButton(request.Id));
            }

            return reply;
        }

        // The request message's first line (its status and what it means) and the card's color.
        private static (string Status, uint Color, string Message) Headline(Request request) => request.Status switch
        {
            RequestStatus.Pending => (DiscordText.FinalPending, PendingColor, DiscordText.RequestPendingStatus(request)),
            RequestStatus.Approved => request.Progress switch
            {
                DownloadProgress.Downloading => (DiscordText.FinalDownloading, SentColor, DiscordText.RequestDownloadingStatus(request)),
                DownloadProgress.Stalled => (DiscordText.FinalStalled, PendingColor, DiscordText.RequestStalledStatus(request)),
                DownloadProgress.Failed => (DiscordText.FinalDownloadFailed, PendingColor, DiscordText.RequestDownloadFailedStatus(request)),
                _ when request.AvailableSeasons?.Any() == true => (DiscordText.FinalPartlyAvailable, SentColor, DiscordText.RequestSearchingStatus(request)),
                _ => (DiscordText.FinalApproved, SentColor, DiscordText.RequestApprovedStatus(request))
            },
            RequestStatus.Available when request.Progress == DownloadProgress.Imported => (DiscordText.FinalReady, SentColor, DiscordText.RequestReadyStatus(request)),
            RequestStatus.Available => (DiscordText.FinalAvailable, SentColor, DiscordText.RequestAlreadyAvailableStatus(request.Label)),
            RequestStatus.Denied => (DiscordText.FinalDenied, RefusedColor, DiscordText.RequestDeniedStatus(request)),
            RequestStatus.Removed => (DiscordText.FinalRemoved, CancelledColor, DiscordText.RequestRemovedStatus(request)),
            RequestStatus.NotInLibrary => (DiscordText.FinalNotInLibrary, CancelledColor, DiscordText.RequestNotInLibraryStatus(request)),
            RequestStatus.Cancelled => (DiscordText.FinalCancelled, CancelledColor, request.DecidedByUserId.HasValue || request.DecidedByName != null
                ? DiscordText.RequestCancelledByAdmin(request)
                : DiscordText.RequestCancelledStatus(request)),
            _ => (DiscordText.FinalFailed, RefusedColor, DiscordText.RequestFailedStatus(request))
        };

        // Add seasons, on an open TV request that has something left to add: all seasons (with new ones as they air)
        // leaves only specials, which the web app can still add.
        private static bool CanAddSeasons(Request request) =>
            request is { ContentType: ContentType.Tv, IsActive: true, AllSeasons: false };

        public static InteractionButton AddSeasonsButton(int requestId) =>
            new() { CustomId = $"{RequestRoutes.AddSeasons}:{requestId}", Label = DiscordText.AddSeasonsLabel, Style = ButtonStyle.Secondary };

        // A TV request's seasons or a music request's albums, and which of them are there so far.
        private static IEnumerable<string> SeasonLines(Request request)
        {
            if (request.ContentType != ContentType.Movie)
            {
                yield return DiscordText.PartsLine(request);

                if (request.Status == RequestStatus.Approved && request.AvailableSeasons?.Any() == true)
                {
                    yield return DiscordText.AvailableSoFar(request);
                }
            }
        }

        // An imported request in its requester's channel: the admins' card marked Imported, in the colour of their own
        // request messages and without what's only the admins' (the instance, the followers, the buttons). Silent, with
        // the heading above it.
        public static InteractionReply HistoryCard(Request request, string heading)
        {
            var lines = new List<string> { DiscordText.ImportedLine(request.Requested), DiscordText.MemberState(request), DiscordText.TypeMark(request) };
            lines.AddRange(SeasonLines(request));
            lines.AddRange(HowItWasAdded(request));

            return new InteractionReply { Content = heading, Quiet = true, Embeds = new List<InteractionEmbed> { CompactCard(request, lines, request.PosterUrl, Headline(request).Color) } };
        }

        // What an import found already in trouble, a line for each kind: silent, with nothing to press.
        public static InteractionReply ImportSummary(IEnumerable<string> lines) => new()
        {
            Quiet = true,
            Embeds = new List<InteractionEmbed>
            {
                new()
                {
                    Title = DiscordText.ImportSummaryTitle,
                    Description = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.EmbedDescriptionLength),
                    ImageUrl = DiscordText.FeedCardWidthUrl,
                    Color = PendingColor
                }
            }
        };

        // The small card: the title, its poster beside the lines, and the request's number.
        private static InteractionEmbed CompactCard(Request request, IEnumerable<string> lines, string posterUrl, uint color) => new()
        {
            Title = request.Label,
            Description = DiscordLimits.Truncate(string.Join("\n", lines), 1000),
            ThumbnailUrl = posterUrl,
            ImageUrl = DiscordText.FeedCardWidthUrl,
            Color = color,
            Footer = DiscordText.RequestNumber(request)
        };

        // The admins' card's text: its state, who and where, any removal, seasons, how it was added and its followers.
        private static List<string> AdminLines(Request request, string owner, string instance, IReadOnlyCollection<string> followers, Removals.RemovalProposal removal, int keeps)
        {
            var lines = new List<string> { DiscordText.CardState(request), DiscordText.CardMeta(request, owner, instance) };

            if (removal != null)
            {
                lines.Add(DiscordText.RemovalLine(removal, keeps, owner));
            }

            lines.AddRange(SeasonLines(request));
            lines.AddRange(HowItWasAdded(request));

            if (followers.Any())
            {
                lines.Add(DiscordText.CardFollowers(followers));
            }

            return lines;
        }

        // A title in the feed every member reads: what it is and how far along, and nothing about whose it is. Everyone
        // sees the same card, so Follow is always on it, and answers whoever presses it.
        public static InteractionReply FeedCard(Request request) => new()
        {
            Quiet = true,
            Embeds = new List<InteractionEmbed>
            {
                new()
                {
                    Title = DiscordLimits.Truncate(DiscordText.FeedTitle(request), DiscordLimits.EmbedTitleLength),
                    Description = DiscordText.FeedLine(request),
                    ThumbnailUrl = request.PosterUrl,
                    ImageUrl = DiscordText.FeedCardWidthUrl,
                    Color = StateColor(request)
                }
            },
            Buttons = new List<InteractionButton>
            {
                new() { CustomId = $"{RequestRoutes.FeedFollow}:{request.Id}", Label = DiscordText.FeedFollowLabel, Style = ButtonStyle.Secondary }
            }
        };

        // A request as the admins see it: only the buttons valid now. removal: the request's open (or latest) removal,
        // shown at every step.
        public static InteractionReply AdminCard(Request request, string owner, string instance, IReadOnlyCollection<string> followers, Removals.RemovalProposal removal = null, int keeps = 0)
        {
            var lines = AdminLines(request, owner, instance, followers, removal, keeps);

            var reply = new InteractionReply
            {
                Embeds = new List<InteractionEmbed> { CompactCard(request, lines, request.PosterUrl, StateColor(request)) }
            };

            if (request.Status == RequestStatus.Pending)
            {
                reply.Buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.Approve}:{request.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success });
                reply.Buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.Deny}:{request.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger });
                reply.Buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.Available}:{request.Id}", Label = DiscordText.AlreadyAvailableLabel, Style = ButtonStyle.Secondary });
            }

            if (RequestService.AdminCanCancel(request))
            {
                reply.Buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AdminCancel}:{request.Id}", Label = DiscordText.CancelLabel, Style = ButtonStyle.Secondary });
            }

            if (CanAddSeasons(request))
            {
                reply.Buttons.Add(AddSeasonsButton(request.Id));
            }

            if (CanSwitchLanguage(request))
            {
                reply.Buttons.Add(SwitchLanguageButton(request));
            }

            // Removal: Force or drop one that's open; Delete starts one for a downloaded title, or one Sonarr and Radarr
            // don't have (Not in library), whose removal only leaves Requestarr's lists.
            if (removal?.IsOpen == true)
            {
                reply.Buttons.AddRange(RemovalButtons(removal));
            }
            else if (Downloaded(request) || Removals.RemovalService.IsRecordOnly(request))
            {
                reply.Buttons.Add(new InteractionButton { CustomId = $"{Removals.RemovalRoutes.Feed}:{request.Id}", Label = DiscordText.DeleteLabel, Style = ButtonStyle.Danger });
            }

            return reply;
        }

        // An open anime request with a language: an admin can switch the show to the other one.
        public static bool CanSwitchLanguage(Request request) => request is { IsActive: true, Language: not null };

        // The language to switch to rides along, so a second click after the switch changes nothing.
        private static InteractionButton SwitchLanguageButton(Request request)
        {
            var other = AnimeDefaults.Other(request.Language.Value);
            return new() { CustomId = $"{RequestRoutes.SwitchLanguage}:{request.Id}:{AnimeDefaults.Key(other)}", Label = DiscordText.SwitchLabel(other), Style = ButtonStyle.Secondary };
        }

        // Something of it is in the library (all of it, or some seasons).
        public static bool Downloaded(Request request) =>
            request.ExternalItemId.HasValue && (request.Status == RequestStatus.Available || (request.Status == RequestStatus.Approved && request.AvailableSeasons?.Any() == true));

        // An open removal's buttons; one agreed while deleting is off is deleted by hand instead of forced.
        public static List<InteractionButton> RemovalButtons(Removals.RemovalProposal removal) => new()
        {
            removal.Status == Removals.RemovalStatus.DeleteByHand
                ? new() { CustomId = $"{Removals.RemovalRoutes.ByHand}:{removal.Id}", Label = DiscordText.DeletedByHandLabel, Style = ButtonStyle.Primary }
                : new() { CustomId = $"{Removals.RemovalRoutes.Force}:{removal.Id}", Label = DiscordText.ForceRemovalLabel, Style = ButtonStyle.Danger },
            new() { CustomId = $"{Removals.RemovalRoutes.Drop}:{removal.Id}", Label = DiscordText.DropRemovalLabel, Style = ButtonStyle.Secondary }
        };

        // A removal's card in the admin channel. requester: null for a title nobody requested through Requestarr.
        public static InteractionReply AdminRemovalCard(Removals.RemovalProposal removal, string requester, string instance, int keeps)
        {
            var lines = new List<string> { DiscordText.RemovalLine(removal, keeps, requester), DiscordText.RemovalCardMeta(removal, requester, instance) };
            var reply = new InteractionReply
            {
                Embeds = new List<InteractionEmbed>
                {
                    new()
                    {
                        Title = removal.Label,
                        Description = DiscordLimits.Truncate(string.Join("\n", lines), 1000),
                        ThumbnailUrl = removal.PosterUrl,
                        ImageUrl = DiscordText.FeedCardWidthUrl,
                        Color = removal.IsOpen ? PendingColor : CancelledColor,
                        Footer = DiscordText.RemovalNumber(removal)
                    }
                }
            };

            if (removal.IsOpen)
            {
                reply.Buttons.AddRange(RemovalButtons(removal));
            }

            return reply;
        }

        private static uint StateColor(Request request) => request.Status switch
        {
            RequestStatus.Pending => PendingColor,
            RequestStatus.Approved when request.Progress is DownloadProgress.Stalled or DownloadProgress.Failed => RefusedColor,
            RequestStatus.Approved => FollowingColor,
            RequestStatus.Available => SentColor,
            RequestStatus.Cancelled => CancelledColor,
            _ => RefusedColor
        };

        // Add seasons: only seasons not requested yet are offered (removing seasons is never done
        // here), a page at a time; picks ride in the custom IDs.
        public static IReadOnlyList<int> AddableSeasons(Request request, MediaLookupResult item) =>
            (item.HasSpecials ? new[] { 0 } : Array.Empty<int>())
                .Concat(request.AllSeasons ? Array.Empty<int>() : item.Seasons)
                .Except(request.Seasons).Distinct().OrderBy(s => s).ToList();

        // OnAdminCard: on a request's card in the admins' feed, which keeps its own look.
        public static InteractionReply AddSeasonsPicker(Request request, MediaLookupResult item, int page, SeasonChoice picks, bool onAdminCard = false)
        {
            var addable = AddableSeasons(request, item);
            var canFuture = !request.MonitorFutureSeasons;
            picks ??= new SeasonChoice(false, Array.Empty<int>(), false);
            var lines = new List<string> { DiscordText.AddSeasonsHeader(request), DiscordText.AlreadyRequested(request) };
            var buttons = new List<InteractionButton>();

            if (!addable.Any() && !canFuture)
            {
                lines.Add(DiscordText.EverythingRequested);
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddBack}:{request.Id}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary });
                return new InteractionReply { Content = string.Join("\n", lines), Buttons = buttons };
            }

            var pages = Math.Max(1, (addable.Count + SeasonsPerPage - 1) / SeasonsPerPage);
            page = Math.Clamp(page, 0, pages - 1);
            var onPage = addable.Skip(page * SeasonsPerPage).Take(SeasonsPerPage).ToList();
            var spec = EncodeSeasons(picks);

            lines.Add(DiscordText.AddSeasonsPrompt);
            lines.Add(picks.Seasons.Any() || picks.Future ? DiscordText.PickedSoFar(DiscordText.AddedSeasons(picks.Seasons, picks.Future)) : DiscordText.NothingPickedYet);

            if (page > 0)
            {
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddPage}:{request.Id}:{page - 1}:{spec}", Label = "◀", Style = ButtonStyle.Secondary });
            }

            if (page < pages - 1)
            {
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddPage}:{request.Id}:{page + 1}:{spec}", Label = "▶", Style = ButtonStyle.Secondary });
            }

            if (canFuture)
            {
                var toggled = EncodeSeasons(picks with { Future = !picks.Future });
                buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddPage}:{request.Id}:{page}:{toggled}", Label = DiscordText.FutureToggle(picks.Future), Style = picks.Future ? ButtonStyle.Primary : ButtonStyle.Secondary });
            }

            buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddConfirm}:{request.Id}:{spec}", Label = DiscordText.AddTheseSeasonsLabel, Style = ButtonStyle.Success, Disabled = !picks.Seasons.Any() && !picks.Future });
            buttons.Add(new InteractionButton { CustomId = $"{RequestRoutes.AddBack}:{request.Id}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary });

            return new InteractionReply
            {
                IsOpen = !onAdminCard,
                Content = string.Join("\n", lines),
                KeepEmbeds = onAdminCard,
                Embeds = onAdminCard ? new List<InteractionEmbed>() : new List<InteractionEmbed> { Card(ContentType.Tv, item, OpenCardLook.Color) },
                SelectMenu = onPage.Any()
                    ? new InteractionSelectMenu
                    {
                        CustomId = $"{RequestRoutes.AddPick}:{request.Id}:{page}:{spec}",
                        Placeholder = DiscordText.SeasonsPlaceholder,
                        MinValues = 0,
                        MaxValues = onPage.Count,
                        Options = onPage.Select(n => SeasonOption(n, picks.Seasons.Contains(n))).ToList()
                    }
                    : null,
                Buttons = buttons
            };
        }

        // A step that ends the block early (nothing found, backend down, access off).
        public static InteractionReply Stopped(ContentType? type, string message) => new()
        {
            Content = $"{(type.HasValue ? DiscordText.BlockHeader(type.Value, DiscordText.StepStopped) + "\n" : string.Empty)}{DiscordText.FinalRefused}{DiscordText.Dot}{message}"
        };

        public static string EncodeSeasons(SeasonChoice choice)
        {
            if (choice.All)
            {
                return "all";
            }

            var ranges = new List<string>();
            var sorted = choice.Seasons.Distinct().OrderBy(s => s).ToList();

            for (var i = 0; i < sorted.Count; i++)
            {
                var start = sorted[i];

                while (i + 1 < sorted.Count && sorted[i + 1] == sorted[i] + 1)
                {
                    i++;
                }

                ranges.Add(start == sorted[i] ? $"{start}" : $"{start}-{sorted[i]}");
            }

            var text = string.Join(".", ranges);

            // Scattered picks on very long shows: a bitset (base64url) is shorter than the list. Base64url can end in "f", so
            // a bitset says "new seasons too" in its prefix (B) rather than with a trailing f.
            if (text.Length > 40)
            {
                var bits = new byte[(sorted.Last() / 8) + 1];

                foreach (var season in sorted)
                {
                    bits[season / 8] |= (byte)(1 << (season % 8));
                }

                return (choice.Future ? "B" : "b") + Convert.ToBase64String(bits).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            }

            return text + (choice.Future ? "f" : string.Empty);
        }

        public static SeasonChoice DecodeSeasons(string spec)
        {
            if (string.IsNullOrEmpty(spec))
            {
                return null;
            }

            if (spec == "all")
            {
                return SeasonChoice.Everything;
            }

            var bitset = spec.StartsWith('b') || spec.StartsWith('B');
            var future = bitset ? spec.StartsWith('B') : spec.EndsWith('f');
            var seasons = bitset ? FromBitset(spec.Substring(1)) : FromRanges(spec.TrimEnd('f'));

            return seasons != null && (seasons.Any() || future) ? new SeasonChoice(false, seasons, future) : null;
        }

        // The base64url bitset EncodeSeasons writes for scattered picks; null when it isn't valid base64.
        private static List<int> FromBitset(string data)
        {
            var seasons = new List<int>();

            try
            {
                var base64 = data.Replace('-', '+').Replace('_', '/');
                var bits = Convert.FromBase64String(base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '='));

                for (var i = 0; i < bits.Length * 8 && i <= 2000; i++)
                {
                    if ((bits[i / 8] & (1 << (i % 8))) != 0)
                    {
                        seasons.Add(i);
                    }
                }
            }
            catch (FormatException)
            {
                return null;
            }

            return seasons;
        }

        // "1-3.5" as seasons 1, 2, 3 and 5; null when any part isn't a valid range.
        private static List<int> FromRanges(string text)
        {
            var seasons = new List<int>();

            foreach (var part in text.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var bounds = part.Split('-');

                if (!int.TryParse(bounds[0], out var from) || !int.TryParse(bounds[^1], out var to) || from < 0 || to < from || to - from > 500)
                {
                    return null;
                }

                seasons.AddRange(Enumerable.Range(from, to - from + 1));
            }

            return seasons;
        }

        // Values from the "Choose seasons" menu: s{n} and "future". "All" can't be picked there.
        public static SeasonChoice FromMenu(IEnumerable<string> values)
        {
            var list = values.ToList();
            var seasons = list.Where(v => v.StartsWith("s") && int.TryParse(v.AsSpan(1), out _)).Select(v => int.Parse(v.AsSpan(1))).ToList();

            return new SeasonChoice(false, seasons, list.Contains("future"));
        }

        // Values from the old single season picker ("all", s{n}, "future"); "all" wins over picks.
        public static SeasonChoice ParseSeasons(IEnumerable<string> values)
        {
            var list = values.ToList();
            var seasons = list.Where(v => v.StartsWith("s") && int.TryParse(v.AsSpan(1), out _)).Select(v => int.Parse(v.AsSpan(1))).ToList();

            return new SeasonChoice(list.Contains("all"), list.Contains("all") ? Array.Empty<int>() : seasons, list.Contains("future"));
        }

        public static InteractionReply Approval(Request request, string ownerName, string instanceName, MediaLookupResult item)
        {
            return new InteractionReply
            {
                Content = DiscordText.ApprovalCard(request, ownerName, instanceName),
                Embeds = item == null ? new List<InteractionEmbed>() : new List<InteractionEmbed> { Card(request.ContentType, item, PendingColor, compact: true) },
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RequestRoutes.Approve}:{request.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success },
                    new() { CustomId = $"{RequestRoutes.Deny}:{request.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger },
                    new() { CustomId = $"{RequestRoutes.Available}:{request.Id}", Label = DiscordText.AlreadyAvailableLabel, Style = ButtonStyle.Secondary }
                }
            };
        }

        public static InteractionButton CancelButton(int requestId) =>
            new() { CustomId = $"{RequestRoutes.Cancel}:{requestId}", Label = DiscordText.CancelLabel, Style = ButtonStyle.Danger };

        public static InteractionModal LinkAccount(MediaServers.MediaServerProvider server) => new()
        {
            CustomId = PanelRoutes.LinkAccountForm,
            Title = DiscordText.LinkAccountTitle(server),
            Fields = new List<InteractionTextField> { new(PanelRoutes.UsernameField, DiscordText.MediaUsernameLabel(server), Required: true, MaxLength: 100, Paragraph: false) }
        };

        public static InteractionModal DenyReason(int requestId)
        {
            return new InteractionModal
            {
                CustomId = $"{RequestRoutes.DenyReason}:{requestId}",
                Title = DiscordText.DenyReasonTitle,
                Fields = new List<InteractionTextField> { new(RequestRoutes.ReasonField, DiscordText.DenyReasonLabel, Required: false) }
            };
        }

        public static InteractionModal CancelReason(int requestId) => new()
        {
            CustomId = $"{RequestRoutes.CancelReason}:{requestId}",
            Title = DiscordText.CancelReasonTitle,
            Fields = new List<InteractionTextField> { new(RequestRoutes.ReasonField, DiscordText.CancelReasonLabel, Required: false) }
        };

        public static InteractionButton ResultsButton(ContentType type, string query)
        {
            var customId = query == null ? null : $"{RequestRoutes.Results}:{TypeKey(type)}:{query}";

            return customId == null || customId.Length > DiscordLimits.CustomIdLength
                ? null
                : new InteractionButton { CustomId = customId, Label = DiscordText.BackToResults, Style = ButtonStyle.Secondary };
        }

        private static InteractionButton BackButton(int tvdbId, string version) =>
            new() { CustomId = $"{RequestRoutes.TvBack}:{tvdbId}{version}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary };

        // The title's page elsewhere: IMDb for a movie or show, MusicBrainz for an artist.
        private static string PageOf(MediaLookupResult item)
        {
            if (item.MusicBrainzId != null)
            {
                return $"https://musicbrainz.org/artist/{item.MusicBrainzId}";
            }

            return item.ImdbId != null ? $"https://www.imdb.com/title/{item.ImdbId}/" : null;
        }

        // The detail card: large poster, every field the backend returns, cast when available.
        public static InteractionEmbed Card(ContentType type, MediaLookupResult item, uint color, bool compact = false)
        {
            var fields = new List<KeyValuePair<string, string>>();

            void Add(string name, string value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    fields.Add(new KeyValuePair<string, string>(name, value));
                }
            }

            Add(DiscordText.FieldGenres, item.Genres.Any() ? string.Join(", ", item.Genres.Take(4)) : null);
            Add(DiscordText.FieldRating, DiscordText.Rating(item));
            Add(DiscordText.FieldCertification, item.Certification);
            Add(DiscordText.FieldRuntime, item.Runtime.HasValue ? DiscordText.Runtime(item.Runtime.Value, type == ContentType.Tv) : null);

            if (type == ContentType.Tv)
            {
                Add(DiscordText.FieldNetwork, item.Network);
                Add(DiscordText.FieldStatus, DiscordText.Capitalize(item.Status));
                Add(DiscordText.FieldSeasons, DiscordText.SeasonCount(item.Seasons.Count, item.HasSpecials));
                Add(DiscordText.FieldEpisodes, item.EpisodeCount?.ToString(CultureInfo.InvariantCulture));
                Add(DiscordText.FieldAired, DiscordText.Aired(item.FirstAired, item.LastAired, item.Continuing));
            }
            else if (type == ContentType.Music)
            {
                Add(DiscordText.FieldStatus, DiscordText.Capitalize(item.Status));
            }
            else
            {
                Add(DiscordText.FieldStudio, item.Studio);
                Add(DiscordText.FieldStatus, DiscordText.Capitalize(item.Status));
                Add(DiscordText.FieldReleased, DiscordText.Released(item.InCinemas, item.DigitalRelease, item.PhysicalRelease));
            }

            Add(DiscordText.FieldCast, item.Cast.Any() ? string.Join(", ", item.Cast) : null);

            return new InteractionEmbed
            {
                Title = Titles.WithYear(item.Title, item.Year),
                Url = PageOf(item),
                Description = DiscordLimits.Truncate(item.Overview, compact ? 300 : OverviewLength),
                ImageUrl = compact ? null : item.PosterUrl,
                ThumbnailUrl = compact ? item.PosterUrl : null,
                Color = color,
                Fields = compact ? fields.Take(4).ToList() : fields,
                Footer = item.Cast.Any() ? DiscordText.TmdbAttribution : null,
                FooterIconUrl = item.Cast.Any() ? DiscordText.TmdbLogoUrl : null
            };
        }
    }
}
