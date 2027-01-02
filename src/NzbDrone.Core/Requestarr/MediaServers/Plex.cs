using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using NLog;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Plex as a media server provider. Signing in and picking a server go through Plex's account service (IPlexTv); the
    // test reaches the server picked at its address, checks it is that server, and that it takes the admin's sign-in.
    public class Plex : MediaServerBase<PlexSettings>
    {
        private readonly IPlexTv _plexTv;
        private readonly IPlexServerApi _server;
        private readonly Logger _logger;

        public Plex(IPlexTv plexTv, IPlexServerApi server, Logger logger)
        {
            _logger = logger;
            _plexTv = plexTv;
            _server = server;
        }

        public override MediaServerProvider Provider => MediaServerProvider.Plex;

        // Plex's own web app finds the server by its ID, wherever the admin is.
        public override string PageOf(string key) => $"https://app.plex.tv/desktop/#!/server/{Settings.ServerId}/details?key={Uri.EscapeDataString($"/library/metadata/{key}")}";

        public override bool OffersDownloads => true;

        public override string DownloadsNote => PlexText.DownloadsNote;

        public override bool ShowsEditions => Settings.Editions && Settings.PlexPass;

        public override ValidationResult Test()
        {
            if (string.IsNullOrWhiteSpace(Settings.AuthToken))
            {
                return Failed(nameof(PlexSettings.SignIn), PlexText.SignInFirst);
            }

            if (string.IsNullOrWhiteSpace(Settings.ServerId))
            {
                return Failed(nameof(PlexSettings.ServerId), PlexText.PickServer);
            }

            try
            {
                var url = AddressOf(Settings);

                if (_server.Identity(url) != Settings.ServerId)
                {
                    return Failed(nameof(PlexSettings.Url), MediaServerText.DifferentServer(PlexText.Name, url));
                }

                _server.Sections(url, Settings.AuthToken);
                ReadPlexPass();

                return new ValidationResult();
            }
            catch (MediaServerException ex)
            {
                return Failed(nameof(PlexSettings.Url), ex.Message);
            }
        }

        public override bool CheckEditions()
        {
            var had = Settings.PlexPass;
            ReadPlexPass();

            return Settings.PlexPass != had;
        }

        // Plex's account service being away doesn't fail a test of the server: what it last said stays.
        private void ReadPlexPass()
        {
            try
            {
                Settings.PlexPass = _plexTv.HasPlexPass(Settings.AuthToken);
            }
            catch (MediaServerException ex)
            {
                _logger.Warn(ex, "Plex couldn't be asked whether the account has Plex Pass");
            }
        }

        // The sign-in's two steps, as Servarr's OAuth input asks for them, and the admin's servers to pick from. A step
        // that can't be done says why, under its field.
        public override object RequestAction(string stage, IDictionary<string, string> query)
        {
            try
            {
                return stage switch
                {
                    MediaServerActions.StartSignIn => StartSignIn(Query(query, "callbackUrl")),
                    MediaServerActions.FinishSignIn => FinishSignIn(Query(query, "pinId")),
                    MediaServerActions.Servers => Options(Servers().Select(s => (s.Id, s.Name, s.Address))),
                    MediaServerActions.Libraries => new { options = Libraries() },
                    MediaServerActions.PlexPass => new { options = new[] { new { hasPlexPass = _plexTv.HasPlexPass(Settings.AuthToken) } } },
                    _ => null
                };
            }
            catch (MediaServerException ex)
            {
                throw new ValidationException(new[] { new ValidationFailure(FieldOf(stage), ex.Message) });
            }
        }

        public override IReadOnlyList<MediaServerLibrary> LibrariesFor(IReadOnlyCollection<ContentType> types) =>
            (Settings.Libraries ?? new List<PlexLibrary>())
                .Where(l => l.Type is { } type && types.Contains(type))
                .Select(l => new MediaServerLibrary(l.Key, l.Title))
                .ToList();

        // Plex shares through the admin's account on plex.tv, which numbers the libraries its own way.
        public override string Share(string username, string shareId, IReadOnlyCollection<string> libraries, bool? downloads)
        {
            if (libraries.Count == 0)
            {
                if (shareId != null)
                {
                    _plexTv.Unshare(Settings.AuthToken, Settings.ServerId, shareId);
                }

                return null;
            }

            var sections = SectionsFor(libraries);

            // None of them known to plex.tv now is no reason to end a share, and an empty list shares every library.
            if (sections.Count == 0)
            {
                throw new MediaServerException(PlexText.NoneOfTheLibraries);
            }

            return shareId != null && _plexTv.UpdateShare(Settings.AuthToken, Settings.ServerId, shareId, sections)
                ? shareId
                : _plexTv.Invite(Settings.AuthToken, Settings.ServerId, username, sections, downloads ?? Settings.AllowDownloads);
        }

        public override void SetDownloads(MediaServerShare share, bool allowed) => _plexTv.SetDownloads(Settings.AuthToken, share, allowed);

        public override string Adopt(string shareId, IReadOnlyCollection<string> libraries)
        {
            var sections = SectionsFor(libraries);

            if (sections.Count == 0)
            {
                return shareId;
            }

            return _plexTv.UpdateShare(Settings.AuthToken, Settings.ServerId, shareId, sections) ? shareId : null;
        }

        // plex.tv lists a share's libraries by its own numbers; the rest of Requestarr knows them by the server's keys.
        public override IReadOnlyList<MediaServerShare> Shares() => ByKeys(_plexTv.Shares(Settings.AuthToken, Settings.ServerId));

        public override IReadOnlyList<MediaServerShare> EveryShare() => ByKeys(_plexTv.EveryShare(Settings.AuthToken, Settings.ServerId));

        private IReadOnlyList<MediaServerShare> ByKeys(IReadOnlyList<MediaServerShare> shares)
        {
            if (shares.All(s => s.Libraries == null || s.Libraries.Count == 0))
            {
                return shares;
            }

            var keys = _plexTv.SectionIds(Settings.AuthToken, Settings.ServerId)
                .ToDictionary(s => s.Value.ToString(CultureInfo.InvariantCulture), s => s.Key);

            return shares
                .Select(s => s with { Libraries = (s.Libraries ?? Array.Empty<string>()).Where(keys.ContainsKey).Select(id => keys[id]).ToList() })
                .ToList();
        }

        public override MediaServerOwnHelp OwnHelp => PlexHelp.Own;

        // The libraries as the server names them now, or as they were when mapped while it can't be reached.
        public override MediaServerSetup Setup(IReadOnlyCollection<string> libraries)
        {
            if (libraries is not { Count: > 0 })
            {
                return PlexSetup.InGeneral;
            }

            var given = NamedNow().Where(l => libraries.Contains(l.Key)).ToList();

            return PlexSetup.For(given.Select(l => l.Title).ToList(), given.Where(l => l.Type != null).Select(l => l.Type.Value));
        }

        private IReadOnlyList<PlexLibrary> NamedNow()
        {
            try
            {
                return Libraries();
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "Plex couldn't be asked for its libraries' names");
                return Settings.Libraries ?? new List<PlexLibrary>();
            }
        }

        // Plex's account service has the owner's name and email when it's the account signed in. Otherwise the server itself
        // says whose it is, by one of the two.
        public override MediaServerShare Owner()
        {
            if (_plexTv.Servers(Settings.AuthToken).Any(s => s.Id == Settings.ServerId))
            {
                var account = _plexTv.Account(Settings.AuthToken);

                return MediaServerShare.OwnedBy(account.Id, account.Username, account.Email);
            }

            var name = _server.Owner(AddressOf(Settings), Settings.AuthToken);

            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            return name.Contains('@') ? MediaServerShare.OwnedBy(null, string.Empty, name) : MediaServerShare.OwnedBy(null, name, string.Empty);
        }

        // The new files show up at once instead of when Plex next scans, or when someone happens to open the title. Every
        // library of its kind is looked in, shared through Requestarr or not.
        public override bool Refresh(MediaServerTitle title)
        {
            var url = AddressOf(Settings);
            var libraries = _server.Sections(url, Settings.AuthToken).Where(l => Guess(l.Kind) == title.Type).ToList();
            var items = Named(title.Title);

            // Plex may call it something else ("Kingdom (2019)", a translated name): then its ID is looked for in everything.
            if (items.Count == 0)
            {
                items = Named(null);
            }

            foreach (var item in items)
            {
                _server.Refresh(url, Settings.AuthToken, item.Key);
            }

            return items.Count > 0;

            List<PlexItem> Named(string name) =>
                libraries.SelectMany(l => _server.Find(url, Settings.AuthToken, l.Key, name)).Where(i => i.Is(title)).ToList();
        }

        // The same file can be in several of the server's libraries, each with a match of its own.
        public override MatchState CheckMatch(MediaServerTitle title, string file, Func<MediaServerTitle, bool> mayChange)
        {
            var url = AddressOf(Settings);
            var states = _server.Sections(url, Settings.AuthToken).Where(l => Guess(l.Kind) == title.Type).Select(l => CheckMatch(url, l, title, file, mayChange)).ToList();

            return new[] { MatchState.Corrected, MatchState.Wrong, MatchState.Unsure, MatchState.Right }.FirstOrDefault(states.Contains, MatchState.NotThere);
        }

        // Plex can put two titles' files under one of them: the files are split first, so only this title's is matched anew.
        // Until Plex has split them nothing is matched, or the other title's file would get this one's information.
        private MatchState CheckMatch(string url, PlexSection library, MediaServerTitle title, string file, Func<MediaServerTitle, bool> mayChange)
        {
            var token = Settings.AuthToken;
            var idHere = title.Ids.FirstOrDefault(id => id.StartsWith(SiteFor(title.Type), StringComparison.Ordinal));

            if (_server.FindFile(url, token, library, file) is not { } entry)
            {
                return MatchState.NotThere;
            }

            if (idHere == null || !entry.IsAnother(title.Ids, SiteFor(title.Type)))
            {
                return MatchState.Right;
            }

            if (!mayChange(entry.TitleOf(title.Type)))
            {
                return MatchState.Unsure;
            }

            if (HoldsOthers(entry))
            {
                _server.Split(url, token, entry.Key);
                entry = _server.FindFile(url, token, library, file);
            }

            return entry != null && !HoldsOthers(entry) && _server.MatchTo(url, token, entry.Key, idHere.Replace("://", "-")) ? MatchState.Corrected : MatchState.Wrong;

            bool HoldsOthers(PlexItem shown) => _server.Files(url, token, shown).Any(f => !IsUnder(f.Path, file.Split('/')[0]));
        }

        public override MediaServerLook Look(MediaServerFixOrder title)
        {
            var url = AddressOf(Settings);

            return new PlexFix(_server, url, Settings.AuthToken, title, SiteFor(title.Title.Type)).Look(LibrariesOf(url, title.Title.Type));
        }

        public override MediaServerFixStep Fix(MediaServerFixOrder order)
        {
            var url = AddressOf(Settings);
            var libraries = LibrariesOf(url, order.Title.Type);

            if (order.Entries.Count > 0)
            {
                return new PlexClearing(_server, url, Settings.AuthToken, order).Step(libraries);
            }

            return new PlexFix(_server, url, Settings.AuthToken, order, SiteFor(order.Title.Type)).Step(libraries);
        }

        public override IReadOnlyList<LibraryProblem> Compare(ContentType type, IReadOnlyList<KnownTitle> titles)
        {
            var url = AddressOf(Settings);
            var libraries = LibrariesOf(url, type);
            var shelf = new PlexShelf(folder => _server.Browse(url, Settings.AuthToken, folder), libraries.Select(l => (l, _server.Everything(url, Settings.AuthToken, l))));

            return new PlexCompare(shelf, Definition.Name, type, DateTime.UtcNow).Compare(titles);
        }

        private List<PlexSection> LibrariesOf(string url, ContentType type) => _server.Sections(url, Settings.AuthToken).Where(l => Guess(l.Kind) == type).ToList();

        private static bool IsUnder(string path, string folder) => path.Split('/').Contains(folder);

        // Whose IDs Plex names each kind of title by.
        private static string SiteFor(ContentType type) => type switch
        {
            ContentType.Movie => "tmdb://",
            ContentType.Music => "mbid://",
            _ => "tvdb://"
        };

        private List<int> SectionsFor(IReadOnlyCollection<string> libraries)
        {
            if (libraries.Count == 0)
            {
                return new List<int>();
            }

            var ids = _plexTv.SectionIds(Settings.AuthToken, Settings.ServerId);

            return libraries.Where(ids.ContainsKey).Select(key => ids[key]).ToList();
        }

        // The address the settings give, or the one Plex's account service knows for the server picked.
        public string AddressOf(PlexSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.Url))
            {
                return settings.Url.Trim();
            }

            var server = _plexTv.Servers(settings.AuthToken).FirstOrDefault(s => s.Id == settings.ServerId);

            return server?.Address ?? throw new MediaServerException(MediaServerText.NoAddress(PlexText.Name, server?.Name ?? settings.ServerId));
        }

        private object StartSignIn(string callbackUrl)
        {
            var pin = _plexTv.CreatePin();

            return new { oauthUrl = _plexTv.SignInUrl(pin, callbackUrl), pinId = pin.Id };
        }

        // The token goes into the form's hidden sign-in field, as Servarr's OAuth input fills each field it gets back.
        private object FinishSignIn(string pinId)
        {
            var token = int.TryParse(pinId, out var id) ? _plexTv.TokenFor(id) : null;

            return token == null
                ? throw new MediaServerException(PlexText.SignInNotFinished)
                : new { authToken = token };
        }

        private IReadOnlyList<PlexServerChoice> Servers()
        {
            if (string.IsNullOrWhiteSpace(Settings.AuthToken))
            {
                throw new MediaServerException(PlexText.SignInFirst);
            }

            return _plexTv.Servers(Settings.AuthToken);
        }

        // The server's libraries as they are now, each with what the admin said it holds, or a first guess from Plex's
        // kind for it for one not seen before (movies, shows, music; nothing for the rest, such as photos).
        private IReadOnlyList<PlexLibrary> Libraries()
        {
            if (string.IsNullOrWhiteSpace(Settings.ServerId))
            {
                throw new MediaServerException(PlexText.PickServer);
            }

            var saved = (Settings.Libraries ?? new List<PlexLibrary>()).ToDictionary(l => l.Key);

            return _server.Sections(AddressOf(Settings), Settings.AuthToken)
                .Select(s => new PlexLibrary { Key = s.Key, Title = s.Title, Type = saved.TryGetValue(s.Key, out var known) ? known.Type : Guess(s.Kind) })
                .ToList();
        }

        private static ContentType? Guess(string kind) => kind switch
        {
            "movie" => ContentType.Movie,
            "show" => ContentType.Tv,
            "artist" => ContentType.Music,
            _ => null
        };

        private static string Query(IDictionary<string, string> query, string key) =>
            query != null && query.TryGetValue(key, out var value) ? value : null;

        private static string FieldOf(string stage) => stage switch
        {
            MediaServerActions.Servers => nameof(PlexSettings.ServerId),
            MediaServerActions.Libraries => nameof(PlexSettings.Libraries),
            _ => nameof(PlexSettings.SignIn)
        };
    }
}
