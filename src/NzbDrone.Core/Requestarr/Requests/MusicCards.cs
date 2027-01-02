using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.Music;
using Requestarr.Core.Users;

namespace Requestarr.Core.Requests
{
    // An artist's request card and album picker, made as a show's card and season picker are: "All albums" sends at once,
    // "Choose albums" lists the albums a kind at a time (studio albums first) and ends in a plain-words confirmation. The
    // quality profile chosen on the card rides along in every button. Picks are positions in the artist's album list
    // (IMusicCatalog), with its length, so a list that changed since the card was shown is caught instead of misread.
    public static class MusicRoutes
    {
        public const string Quality = "req-mu-q";
        public const string All = "req-mu-all";
        public const string Choose = "req-mu-choose";
        public const string Kind = "req-mu-kind";
        public const string Pick = "req-mu-pick";
        public const string Page = "req-mu-page";
        public const string Review = "req-mu-review";
        public const string Confirm = "req-mu-ok";
        public const string Back = "req-mu-back";

        // Switching the quality of an artist Lidarr has, and an admin deciding a member's ask to lower it.
        public const string Switch = "req-mu-sw";
        public const string ApproveQuality = "req-mu-qa";
        public const string DenyQuality = "req-mu-qd";

        public static readonly IReadOnlyList<string> Buttons = new[] { All, Choose, Page, Review, Confirm, Back, Switch };
        public static readonly IReadOnlyList<string> Menus = new[] { Quality, Kind, Pick };
    }

    // Where the album picker is: the artist, the chosen quality, the kind shown and its page, a stamp of the album list
    // the picks were made in (MusicCatalog.Stamp), and the picks (positions in that list).
    public record AlbumPicks(int Artist, int Quality, int Kind, int Page, int Stamp, IReadOnlyCollection<int> Picked)
    {
        // A pick list longer than this doesn't fit in a button's custom ID with the rest.
        public const int MaxSpecLength = 45;

        private const string NonePicked = "x";

        public string Spec => Encode(Picked);

        public static string Encode(IReadOnlyCollection<int> picked) => picked.Any() ? RequestCards.EncodeSeasons(new SeasonChoice(false, picked, false)) : NonePicked;

        public static IReadOnlyCollection<int> Decode(string spec) =>
            spec == NonePicked ? Array.Empty<int>() : RequestCards.DecodeSeasons(spec)?.Seasons ?? Array.Empty<int>();
    }

    public static class MusicCards
    {
        public const int AlbumsPerPage = DiscordLimits.ChoicesPerMenu;

        // A new request for the artist: the quality to choose, then All albums or Choose albums.
        public static (InteractionSelectMenu Menu, List<InteractionButton> Buttons, List<string> Lines) NewRequest(TitleState state)
        {
            var key = state.Item.ArtistKey.Value;
            var quality = state.Quality ?? 0;
            var lines = new List<string>();

            if (state.Item.LibraryId.HasValue)
            {
                lines.Add(MusicText.InLibrary);
            }

            lines.AddRange(QualityLines(state));
            lines.Add(MusicText.PerArtist);

            var buttons = new List<InteractionButton>
            {
                new() { CustomId = $"{MusicRoutes.All}:{key}:{quality}", Label = MusicText.AllAlbums, Style = ButtonStyle.Success }
            };

            // An artist MusicBrainz lists no releases for has nothing to choose from.
            if (state.Albums.Any())
            {
                buttons.Add(new InteractionButton { CustomId = $"{MusicRoutes.Choose}:{key}:{quality}", Label = MusicText.ChooseAlbumsLabel, Style = ButtonStyle.Primary });
            }

            return (QualityMenu(state, key, quality), buttons, lines);
        }

        // On a request for an artist Lidarr has: the quality menu, and Switch quality (higher) or Ask an admin (lower) once
        // another quality is picked. An ask waiting for an admin is shown instead.
        public static (InteractionSelectMenu Menu, InteractionButton Button, List<string> Lines) ActiveQuality(TitleState state)
        {
            if (!state.IsMusic || !state.Item.LibraryId.HasValue || !state.QualityRanks.Any())
            {
                return (null, null, new List<string>());
            }

            if (state.QualityAsk != null)
            {
                return (null, null, new List<string> { MusicText.QualityAskWaiting(state.QualityAsk.QualityName, state.QualityAskBy) });
            }

            var key = state.Item.ArtistKey.Value;
            var quality = state.Quality ?? 0;
            var change = ChosenChange(state);
            var lines = QualityLines(state).Append(MusicText.PerArtist).ToList();

            return (QualityMenu(state, key, quality), change == QualityChange.Same ? null : SwitchButton(key, quality, change), lines);
        }

        private static InteractionButton SwitchButton(int key, int quality, QualityChange change)
        {
            var higher = change == QualityChange.Higher;

            return new InteractionButton
            {
                CustomId = $"{MusicRoutes.Switch}:{key}:{quality}",
                Label = higher ? MusicText.SwitchQualityLabel : MusicText.AskQualityLabel,
                Style = higher ? ButtonStyle.Success : ButtonStyle.Primary
            };
        }

        // Which way the quality picked goes from the artist's own: Same for an artist Lidarr doesn't have yet.
        public static QualityChange ChosenChange(TitleState state)
        {
            if (!state.Item.LibraryId.HasValue)
            {
                return QualityChange.Same;
            }

            var from = state.QualityRanks.FirstOrDefault(r => r.Id == state.Item.QualityProfileId);
            var to = state.QualityRanks.FirstOrDefault(r => r.Id == state.Quality);

            return MusicQuality.Compare(from, to);
        }

        // What picking another quality means: a higher one goes ahead, a lower one needs an admin and costs a download.
        private static IEnumerable<string> QualityLines(TitleState state)
        {
            var name = state.Qualities.FirstOrDefault(q => q.Id == state.Quality)?.Name;

            return ChosenChange(state) switch
            {
                QualityChange.Higher => new[] { MusicText.HigherQuality(name) },
                QualityChange.Lower => MusicText.LowerQualityWarnings(name),
                _ => Array.Empty<string>()
            };
        }

        // The quality profiles to pick from, the chosen one shown as picked and the artist's own (in the library) marked.
        private static InteractionSelectMenu QualityMenu(TitleState state, int key, int quality)
        {
            if (!state.Qualities.Any())
            {
                return null;
            }

            var artistQuality = state.Item.LibraryId.HasValue ? state.Item.QualityProfileId : null;

            return new InteractionSelectMenu
            {
                CustomId = $"{MusicRoutes.Quality}:{key}",
                Placeholder = MusicText.QualityPlaceholder,
                Options = state.Qualities.Take(DiscordLimits.ChoicesPerMenu)
                    .Select(q => new InteractionSelectOption(
                        DiscordLimits.Truncate(MusicText.QualityOption(q.Name, q.Id == artistQuality), DiscordLimits.OptionLabelLength),
                        q.Id.ToString(),
                        null,
                        q.Id == quality))
                    .ToList()
            };
        }

        // The artist's albums of one kind, a page at a time, with the kinds to switch to. Picks of other kinds and pages
        // are kept.
        public static InteractionReply Picker(TitleState state, AlbumPicks picks, string note = null)
        {
            var kinds = MusicCatalog.Kinds(state.Albums, state.DefaultKinds);
            var kind = Math.Clamp(picks.Kind, 0, Math.Max(0, kinds.Count - 1));
            var ofKind = OfKind(state, kinds, kind);
            var pages = Math.Max(1, (ofKind.Count + AlbumsPerPage - 1) / AlbumsPerPage);
            var page = Math.Clamp(picks.Page, 0, pages - 1);
            var onPage = ofKind.Skip(page * AlbumsPerPage).Take(AlbumsPerPage).ToList();
            var at = picks with { Kind = kind, Page = page };
            var lines = PickerLines(state, picks, note, pages > 1 ? MusicText.PageHint(page, pages) : null);

            return new InteractionReply
            {
                IsOpen = true,
                Content = string.Join("\n", lines),
                Embeds = new List<InteractionEmbed> { RequestCards.Card(ContentType.Music, state.Item, OpenCardLook.Color) },
                SelectMenu = kinds.Any() ? KindsMenu(state, kinds, at) : null,
                MoreMenus = onPage.Any() ? new List<InteractionSelectMenu> { AlbumsMenu(state, at, onPage) } : new List<InteractionSelectMenu>(),
                Buttons = PickerButtons(at, pages)
            };
        }

        private static List<string> PickerLines(TitleState state, AlbumPicks picks, string note, string pageHint)
        {
            var lines = new List<string> { DiscordText.BlockHeader(ContentType.Music, MusicText.StepAlbums), MusicText.PickAlbumsPrompt };

            if (pageHint != null)
            {
                lines.Add(pageHint);
            }

            lines.Add(picks.Picked.Any() ? DiscordText.PickedSoFar(MusicText.Picked(Picked(state, picks))) : DiscordText.NothingPickedYet);

            if (note != null)
            {
                lines.Add(note);
            }

            return lines;
        }

        private static InteractionSelectMenu KindsMenu(TitleState state, IReadOnlyList<string> kinds, AlbumPicks at) => new()
        {
            CustomId = $"{MusicRoutes.Kind}:{at.Artist}:{at.Quality}:{at.Stamp}:{at.Spec}",
            Placeholder = MusicText.KindsPlaceholder,
            Options = kinds.Take(DiscordLimits.ChoicesPerMenu).Select((kind, i) =>
            {
                var albums = state.Albums.Where(a => ReleaseKinds.KindOf(a) == kind).ToList();
                var needsApproval = state.DefaultKinds != null && !albums.Any(a => ReleaseKinds.Allows(state.DefaultKinds, a));

                return new InteractionSelectOption(MusicText.KindOption(kind, albums.Count), i.ToString(), MusicText.KindHint(needsApproval), i == at.Kind);
            }).ToList()
        };

        private static InteractionSelectMenu AlbumsMenu(TitleState state, AlbumPicks at, IReadOnlyList<int> onPage) => new()
        {
            CustomId = $"{MusicRoutes.Pick}:{at.Artist}:{at.Quality}:{at.Kind}:{at.Page}:{at.Stamp}:{at.Spec}",
            Placeholder = MusicText.AlbumsPlaceholder,
            MinValues = 0,
            MaxValues = onPage.Count,
            Options = onPage.Select(i => new InteractionSelectOption(
                DiscordLimits.Truncate(state.Albums[i].Title, DiscordLimits.OptionLabelLength),
                i.ToString(),
                DiscordLimits.Truncate(MusicText.AlbumHint(state.Albums[i]), DiscordLimits.OptionLabelLength),
                at.Picked.Contains(i))).ToList()
        };

        private static List<InteractionButton> PickerButtons(AlbumPicks at, int pages)
        {
            var buttons = new List<InteractionButton>();
            var stay = $"{at.Artist}:{at.Quality}:{at.Kind}";

            if (at.Page > 0)
            {
                buttons.Add(new InteractionButton { CustomId = $"{MusicRoutes.Page}:{stay}:{at.Page - 1}:{at.Stamp}:{at.Spec}", Label = "◀", Style = ButtonStyle.Secondary });
            }

            if (at.Page < pages - 1)
            {
                buttons.Add(new InteractionButton { CustomId = $"{MusicRoutes.Page}:{stay}:{at.Page + 1}:{at.Stamp}:{at.Spec}", Label = "▶", Style = ButtonStyle.Secondary });
            }

            buttons.Add(new InteractionButton { CustomId = $"{MusicRoutes.Review}:{at.Artist}:{at.Quality}:{at.Stamp}:{at.Spec}", Label = DiscordText.ContinueLabel, Style = ButtonStyle.Success, Disabled = !at.Picked.Any() });
            buttons.Add(BackButton(at.Artist, at.Quality));

            return buttons;
        }

        // The positions of the albums of one kind in the artist's album list.
        private static List<int> OfKind(TitleState state, IReadOnlyList<string> kinds, int kind) =>
            Enumerable.Range(0, state.Albums.Count).Where(i => kinds.Count > kind && ReleaseKinds.KindOf(state.Albums[i]) == kinds[kind]).ToList();

        // A pick in the albums menu replaces that page's picks and keeps the others; one more than a request can hold
        // changes nothing.
        public static (AlbumPicks Picks, bool TooMany) WithPagePicks(TitleState state, AlbumPicks picks, IEnumerable<string> values)
        {
            var kinds = MusicCatalog.Kinds(state.Albums, state.DefaultKinds);
            var onPage = OfKind(state, kinds, picks.Kind).Skip(picks.Page * AlbumsPerPage).Take(AlbumsPerPage).ToHashSet();
            var chosen = values.Select(v => int.TryParse(v, out var i) ? i : -1).Where(onPage.Contains);
            var picked = picks.Picked.Where(i => !onPage.Contains(i)).Concat(chosen).Distinct().OrderBy(i => i).ToList();

            return AlbumPicks.Encode(picked).Length > AlbumPicks.MaxSpecLength ? (picks, true) : (picks with { Picked = picked }, false);
        }

        // The picks restated in plain words, with the quality, then Request and Back.
        public static InteractionReply Confirm(TitleState state, AlbumPicks picks)
        {
            var quality = state.Qualities.FirstOrDefault(q => q.Id == picks.Quality)?.Name;
            var lines = new List<string> { DiscordText.BlockHeader(ContentType.Music, DiscordText.StepConfirm), DiscordText.YouChose(MusicText.Picked(Picked(state, picks))) };

            if (quality != null)
            {
                lines.Add(MusicText.QualityLine(quality));
            }

            return new InteractionReply
            {
                IsOpen = true,
                Content = string.Join("\n", lines),
                Embeds = new List<InteractionEmbed> { RequestCards.Card(ContentType.Music, state.Item, OpenCardLook.Color) },
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{MusicRoutes.Confirm}:{picks.Artist}:{picks.Quality}:{picks.Stamp}:{picks.Spec}", Label = DiscordText.RequestLabel, Style = ButtonStyle.Success },
                    new() { CustomId = $"{MusicRoutes.Page}:{picks.Artist}:{picks.Quality}:0:0:{picks.Stamp}:{picks.Spec}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary }
                }
            };
        }

        // The albums picked, in the order the artist's list has them.
        public static IReadOnlyList<MusicAlbum> Picked(TitleState state, AlbumPicks picks) =>
            picks.Picked.Where(i => i >= 0 && i < state.Albums.Count).OrderBy(i => i).Select(i => state.Albums[i]).ToList();

        private static InteractionButton BackButton(int artist, int quality) =>
            new() { CustomId = $"{MusicRoutes.Back}:{artist}:{quality}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary };
    }
}
