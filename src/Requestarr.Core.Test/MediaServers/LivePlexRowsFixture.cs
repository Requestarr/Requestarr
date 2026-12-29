using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: what a row says of a movie, a show and an artist on a real Plex (LivePlexScenario) that's missing, only partly
    // there, shown as another, gone or in a folder Plex doesn't have; and artists laid out the ways music libraries are, which
    // aren't listed, unless Plex knows nothing of them. What the apps have is made up here: only Plex is asked. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LivePlexRowsFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LivePlexRowsFixture : LivePlexScenario
    {
        private const string Movies = "/data/movies";
        private const string Tv = "/data/tv";
        private const string Music = "/data/similar-music";
        private const string Beverly = "b87077e5-93a6-47b4-8015-2c4943b924b2";
        private const string OtherBeverly = "2cbd763c-d3ac-45eb-a6ea-d0d344a557aa";

        // As a song names who else is on it.
        private const string Guest = " feat. Somebody";
        private static readonly TimeSpan ShownWithin = TimeSpan.FromMinutes(3);

        private readonly List<string> _made = new();

        private IMediaServer Server => Mocker.Resolve<IMediaServerFactory>() is { } servers ? servers.GetInstance(servers.All().Single()) : null;

        [SetUp]
        public void Connect() => ConnectPlex((string)Apps["plex"]);

        [TearDown]
        public async Task RemoveFilesAsync()
        {
            _made.ForEach(folder => LiveStackScript.Run(Script, "remove", folder));
            _made.Clear();

            foreach (var library in new[] { MovieLibrary, ShowLibrary, MusicLibrary })
            {
                await ScanAsync(library);
            }
        }

        [Test]
        public async Task every_kind_of_row_says_what_is_wrong_and_what_to_do()
        {
            Video($"{Movies}/Heat (1995)", "Heat (1995).mkv");
            Video($"{Movies}/Ronin (1998)", "Ronin (1998).mkv");
            Video($"{Movies}/Gladiator (2000)", "Gladiator (2000).mkv");
            Video($"{Tv}/Breaking Bad (2008)", "Season 1/Breaking Bad (2008) - S01E01.mkv");
            Video($"{Tv}/Firefly (2002)", "Season 1/Firefly (2002) - S01E01.mkv");
            Video($"{Tv}/Chernobyl (2019)", "Season 1/Chernobyl (2019) - S01E01.mkv");
            Song($"{Music}/Nick Drake", "Pink Moon (1972)/01 - Pink Moon.flac", "Nick Drake", "Nick Drake", "Pink Moon", "Pink Moon");
            Song($"{Music}/Beverly", "Careers (2014)/01 - Madora.flac", "Beverly", "Beverly", "Careers", "Madora");
            Song($"{Music}/Robert Plant", "Pictures at Eleven (1982)/01 - Burning Down One Side.flac", "Robert Plant", "Robert Plant", "Pictures at Eleven", "Burning Down One Side");
            await ShownAsync(3, 3, 3);

            // Since Plex last looked.
            new[] { $"{Movies}/Gladiator (2000)", $"{Tv}/Chernobyl (2019)", $"{Music}/Robert Plant" }.ToList().ForEach(f => LiveStackScript.Run(Script, "remove", f));
            Video($"{Movies}/Alien (1979)", "Alien (1979).mkv");
            Video($"{Tv}/Breaking Bad (2008)", "Season 1/Breaking Bad (2008) - S01E02.mkv");
            Video($"{Tv}/Severance (2022)", "Season 1/Severance (2022) - S01E01.mkv");
            Song($"{Music}/Nick Drake", "Pink Moon (1972)/02 - Place to Be.flac", "Nick Drake", "Nick Drake", "Pink Moon", "Place to Be");
            Song($"{Music}/Moby", "Play (1999)/01 - Honey.flac", "Moby", "Moby", "Play", "Honey");

            Rows(
                "rows",
                ContentType.Movie,
                Known(ContentType.Movie, "Heat", 1995, "tmdb://949", $"{Movies}/Heat (1995)"),
                Known(ContentType.Movie, "Ronin", 2012, "tmdb://1", $"{Movies}/Ronin (1998)"),
                Known(ContentType.Movie, "Alien", 1979, "tmdb://348", $"{Movies}/Alien (1979)"),
                Elsewhere(ContentType.Movie, "Jaws", 1975, "tmdb://578", "/more/films/Jaws (1975)")).Should().Equal(
                "Ronin (2012) | Plex shows the wrong movie. | App: Ronin (2012). Plex: Ronin (1998). | Change Plex to Ronin (2012).",
                "Alien (1979) | Missing from Plex. | Plex hasn't scanned its folder. | Have Plex scan its folder.",
                "/more/films | 1 movie is missing from Plex. | This folder isn't in any Plex movie library. | Add /more/films to your Plex movie library.",
                "Gladiator (2000) | Plex still lists it, but the file is gone. | No app has it. | Remove the empty entry from Plex.");

            Rows(
                "rows",
                ContentType.Tv,
                Known(ContentType.Tv, "Breaking Bad", 2008, "tvdb://81189", $"{Tv}/Breaking Bad (2008)"),
                Known(ContentType.Tv, "Firefly", 2014, "tvdb://1", $"{Tv}/Firefly (2002)"),
                Known(ContentType.Tv, "Severance", 2022, "tvdb://371980", $"{Tv}/Severance (2022)"),
                Elsewhere(ContentType.Tv, "Dark", 2017, "tvdb://334824", "/more/shows/Dark (2017)")).Should().Equal(
                "Breaking Bad (2008) | 1 episode is missing from Plex. | App has 2 episodes. Plex has 1. | Have Plex scan its folder.",
                "Firefly (2014) | Plex shows the wrong show. | App: Firefly (2014). Plex: Firefly (2002). | Change Plex to Firefly (2014).",
                "Severance (2022) | Missing from Plex. | Plex hasn't scanned its folder. | Have Plex scan its folder.",
                "/more/shows | 1 show is missing from Plex. | This folder isn't in any Plex TV library. | Add /more/shows to your Plex TV library.",
                "Chernobyl (2019) | Plex still lists it, but the file is gone. | No app has it. | Remove the empty entry from Plex.");

            var isDuo = IdsOf((await ShownAsync(MusicLibrary)).Single(a => (string)a["title"] == "Beverly")).Contains($"mbid://{Beverly}");
            Rows(
                "rows",
                ContentType.Music,
                Known(ContentType.Music, "Nick Drake", null, "mbid://99ea432a-e3d8-42cb-9d5e-db316a6a8458", $"{Music}/Nick Drake"),
                Known(ContentType.Music, "Beverly", null, $"mbid://{(isDuo ? OtherBeverly : Beverly)}", $"{Music}/Beverly"),
                Known(ContentType.Music, "Moby", null, "mbid://8970d868-0723-483b-a75b-51088913d3d4", $"{Music}/Moby"),
                Elsewhere(ContentType.Music, "Massive Attack", null, "mbid://10adbe5e-a2c0-4bf3-8249-2b4cbf6e6ca8", "/more/music2/Massive Attack")).Should().Equal(
                "Nick Drake | 1 track is missing from Plex. | App has 2 tracks. Plex has 1. | Have Plex scan its folder.",
                "Beverly | Plex shows a different artist with the same name. | App: Beverly. Plex: Beverly. | Change Plex to Beverly.",
                "Moby | Missing from Plex. | Plex hasn't scanned its folder. | Have Plex scan its folder.",
                "/more/music2 | 1 artist is missing from Plex. | This folder isn't in any Plex music library. | Add /more/music2 to your Plex music library.",
                "Robert Plant | Plex still lists it, but the file is gone. | No app has it. | Remove the empty entry from Plex.");
        }

        [Test]
        public async Task artists_laid_out_the_usual_ways_are_only_listed_when_plex_knows_nothing_of_them()
        {
            // Written by a Mac: the letter and its accent apart.
            var accents = "C\u00e9u".Normalize(NormalizationForm.FormD);
            Song($"{Music}/{accents}", "Vagarosa (2009)/01 - Cangote.flac", "C\u00e9u", "C\u00e9u", "Vagarosa", "Cangote");
            Song($"{Music}/Andrew Bird", "Now That's Indie (2010)/07 - Imitosis.flac", "Andrew Bird", "Various Artists", "Now That's Indie", "Imitosis");
            Song($"{Music}/Robert Plant", "Raising Sand (2007)/01 - Rich Woman.flac", "Robert Plant & Alison Krauss", "Robert Plant & Alison Krauss", "Raising Sand", "Rich Woman");
            Song($"{Music}/Nine Inch Nails", "The Fragile (1999)/CD 01/01 - Somewhat Damaged.flac", "Nine Inch Nails", "Nine Inch Nails", "The Fragile", "Somewhat Damaged");
            Song($"{Music}/Nine Inch Nails", "The Fragile (1999)/CD 02/01 - The Way Out Is Through.flac", "Nine Inch Nails", "Nine Inch Nails", "The Fragile", "The Way Out Is Through");
            Song($"{Music}/Moby (electronic)", "Play (1999)/01 - Honey.flac", "Moby", "Moby", "Play", "Honey");
            Song($"{Music}/Portishead", "Dummy (1994)/01 - Mysterons.flac", $"Portishead{Guest}", string.Empty, "Dummy", "Mysterons");
            await ShownAsync(0, 0, 6);

            Rows(
                "music laid out",
                ContentType.Music,
                Known(ContentType.Music, "C\u00e9u", null, "mbid://7739f53a-f809-48a3-942a-fbea493f0a17", $"{Music}/{accents}", "/music/C\u00e9u"),
                Known(ContentType.Music, "Andrew Bird", null, "mbid://081b133e-ce74-42ba-92c1-c18234acb532", $"{Music}/Andrew Bird", "/music/Andrew Bird"),
                Known(ContentType.Music, "Robert Plant", null, "mbid://bd53f9a7-8be9-46b0-bf7d-1deea3cb57bc", $"{Music}/Robert Plant", "/music/Robert Plant"),
                Known(ContentType.Music, "Nine Inch Nails", null, "mbid://b7ffd2af-418f-4be2-bdd1-22f8b48613da", $"{Music}/Nine Inch Nails", "/music/Nine Inch Nails"),
                Known(ContentType.Music, "Moby", null, "mbid://8970d868-0723-483b-a75b-51088913d3d4", $"{Music}/Moby (electronic)", "/music/Moby"),
                Known(ContentType.Music, "Portishead", null, "mbid://8f6bd1e4-fbe1-4f50-aa9b-94c450ec0f11", $"{Music}/Portishead", "/music/Portishead")).Should().Equal(
                "Portishead | Plex shows it without any details. |  | Change Plex to Portishead.");
        }

        // Every file of the folder on the disk, as the app would have it: in a folder of its own when it's given.
        private static KnownTitle Known(ContentType type, string title, int? year, string id, string folder, string inApp = null)
        {
            inApp ??= folder;
            var name = inApp[(inApp.LastIndexOf('/') + 1)..];
            var files = LiveStackScript.Run(Script, "files").Split('\n').Select(l => l.Trim().Split(' ', 2)).Where(l => l.Length == 2 && l[1].StartsWith($"{folder}/"))
                .Select(l => new KnownFile($"{name}{l[1][folder.Length..]}", long.Parse(l[0]), null)).ToList();
            files.Should().NotBeEmpty();

            return new KnownTitle(1, 1, new MediaServerTitle(type, title, year, new[] { id }), inApp, files.Count, files.Sum(f => f.Size)) { App = "App", Files = () => files };
        }

        private static KnownTitle Elsewhere(ContentType type, string title, int? year, string id, string folder) =>
            new(1, 2, new MediaServerTitle(type, title, year, new[] { id }), folder, 1, 10) { App = "App", Files = () => new[] { new KnownFile("a file", 10, null) } };

        private List<string> Rows(string part, ContentType type, params KnownTitle[] titles)
        {
            var rows = Server.Compare(type, titles).Select(p => $"{p.Title} | {p.Problem} | {p.Says} | {p.Plan}").ToList();
            Log($"[{part}] {type}: {string.Join("\n    ", rows)}");

            return rows;
        }

        private void Video(string folder, string file)
        {
            _made.Add(folder);
            LiveStackScript.Run(Script, "make", $"{folder}/{file}");
        }

        private void Song(string folder, string file, string artist, string albumArtist, string album, string title)
        {
            _made.Add(folder);
            LiveStackScript.Run(Script, "song", $"{folder}/{file}", artist, albumArtist, album, title);
        }

        // Taken in, and looked up online: nobody knows an artist with a guest in their name.
        private async Task ShownAsync(int movies, int shows, int artists)
        {
            foreach (var (library, count) in new[] { (MovieLibrary, movies), (ShowLibrary, shows), (MusicLibrary, artists) }.Where(l => l.Item2 > 0))
            {
                await ScanAsync(library);
                var shown = await UntilAsync(() => ShownAsync(library), all => all.Count >= count && all.All(IsLookedUp), ShownWithin);
                Log($"[plex] {string.Join("; ", shown.Select(s => $"{s["title"]} {string.Join(" ", IdsOf(s))}"))}");
                shown.Count.Should().BeGreaterThanOrEqualTo(count);
            }
        }

        private static bool IsLookedUp(JToken entry) => IdsOf(entry).Count > 0 || (string)entry["title"] == "Various Artists" || ((string)entry["title"]).EndsWith(Guest);
    }
}
