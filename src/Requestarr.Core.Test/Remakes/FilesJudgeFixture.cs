using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Remakes
{
    // Which of two shows by one name some files are, with the real episode lists of remakes and invented files.
    [TestFixture]
    public class FilesJudgeFixture
    {
        private const int Square = 640;
        private const int Wide = 1920;

        private static readonly (int Old, int New)[] Pairs =
        {
            (77847, 311902), // MacGyver
            (70626, 349317), // Charmed: a first season of 22 episodes each
            (71487, 328749), // Dynasty
            (74380, 350068), // Magnum P.I.
            (71223, 164541), // Hawaii Five-0
            (71173, 73545),  // Battlestar Galactica
            (388252, 391153) // Peacemaker
        };

        private JObject _shows;

        [OneTimeSetUp]
        public void ReadShows() => _shows = JObject.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Files", "Remakes", "shows.json")));

        private TitleFacts Show(int id)
        {
            var show = _shows[$"{id}"];

            return new TitleFacts((string)show["title"], (int)show["year"])
            {
                OtherTitles = show["otherTitles"].Select(t => (string)t).ToList(),
                Runtime = TimeSpan.FromMinutes((int)show["runtime"]),
                Episodes = ((JObject)show["seasons"]).Properties()
                    .SelectMany(s => ((JObject)s.Value).Properties().Select(e => new ListedEpisode(int.Parse(s.Name), int.Parse(e.Name), (string)e.Value))).ToList()
            };
        }

        // Either of the two can be the app's.
        private (TitleFacts App, TitleFacts Server)[] BothWays((int Old, int New) pair)
        {
            var (old, remake) = (Show(pair.Old), Show(pair.New));

            return new[] { (old, remake), (remake, old) };
        }

        // A file of one of them, as the app keeps it: it can only be there as an episode the app's show has.
        private static SeenFile FileOf(TitleFacts made, ListedEpisode episode, string style, TitleFacts app)
        {
            var name = string.Join('.', TitleNames.Words(made.Title.Split('(')[0]));
            var number = $"S{episode.Season:00}E{episode.Number:00}";
            var kept = app.Episodes.First(e => e.Season == episode.Season && e.Number == episode.Number);
            var release = style switch
            {
                "year" => $"{name}.{made.GoesByYear}.{number}.1080p.WEB.x264-ABC",
                "title" => $"{name}.{number}.{string.Join('.', TitleNames.Words(episode.Title))}.720p.HDTV.x264-ABC",
                "bare" => $"{name}.{number}.720p.HDTV.x264-ABC",
                _ => null
            };

            return new SeenFile((episode.Season * 100) + episode.Number, $"Show/Season {episode.Season}/{app.Name} - {number} - {kept.Title}.mkv")
            {
                Season = episode.Season,
                Numbers = new[] { episode.Number },
                Releases = release == null ? Array.Empty<string>() : new[] { release },
                Runtime = made.Runtime,
                Width = made.GoesByYear < 2000 ? Square : Wide,
                Height = made.GoesByYear < 2000 ? 480 : 1080
            };
        }

        private static List<SeenFile> Files(TitleFacts made, TitleFacts app, Func<ListedEpisode, string> style) =>
            made.Episodes.Where(e => app.Episodes.Any(a => a.Season == e.Season && a.Number == e.Number)).Select(e => FileOf(made, e, style(e), app)).ToList();

        [TestCaseSource(nameof(Pairs))]
        public void files_named_by_year_or_episode_title_are_told_apart((int Old, int New) pair)
        {
            foreach (var (app, server) in BothWays(pair))
            {
                foreach (var style in new[] { "year", "title" })
                {
                    new FilesJudge(app, server).Judge(Files(app, app, _ => style)).Answer.Should().Be(FilesAnswer.App, "{0}, by {1}", app.Name, style);
                    new FilesJudge(app, server).Judge(Files(server, app, _ => style)).Answer.Should().Be(FilesAnswer.Server, "{0} in the app's {1}, by {2}", server.Name, app.Name, style);
                }
            }
        }

        // Nothing in their names: only episodes the other show never had can tell.
        [TestCaseSource(nameof(Pairs))]
        public void files_that_say_nothing_are_never_called_the_wrong_show((int Old, int New) pair)
        {
            foreach (var (app, server) in BothWays(pair))
            {
                foreach (var style in new[] { "bare", "none" })
                {
                    new FilesJudge(app, server).Judge(Files(app, app, _ => style)).Answer.Should().BeOneOf(FilesAnswer.App, FilesAnswer.Unsure);
                    new FilesJudge(app, server).Judge(Files(server, app, _ => style)).Answer.Should().Be(FilesAnswer.Unsure);
                }
            }
        }

        // Whatever some of a show's files happen to be named: the answer is right, or there's none.
        [TestCaseSource(nameof(Pairs))]
        public void no_certain_answer_is_wrong((int Old, int New) pair)
        {
            var random = new Random(pair.Old);
            var styles = new[] { "year", "title", "bare", "none" };

            foreach (var (app, server) in BothWays(pair))
            {
                for (var round = 0; round < 100; round++)
                {
                    var few = random.Next(1, 30);
                    var apps = Some(Files(app, app, _ => styles[random.Next(styles.Length)]));
                    var servers = Some(Files(server, app, _ => styles[random.Next(styles.Length)]));

                    new FilesJudge(app, server).Judge(apps).Answer.Should().BeOneOf(FilesAnswer.App, FilesAnswer.Unsure);
                    new FilesJudge(app, server).Judge(servers).Answer.Should().BeOneOf(FilesAnswer.Server, FilesAnswer.Unsure);

                    List<SeenFile> Some(List<SeenFile> files) => files.OrderBy(_ => random.Next()).Take(few).ToList();
                }
            }
        }

        [Test]
        public void a_show_with_files_of_both_names_the_ones_that_are_not_its_own()
        {
            var (app, server) = (Show(77847), Show(311902));
            var files = Files(app, app, e => e.Season == 1 ? "year" : "bare").Where(f => f.Season < 3)
                .Concat(Files(server, app, _ => "year").Where(f => f.Season == 3).Take(9)).ToList();

            var verdict = new FilesJudge(app, server).Judge(files);

            verdict.Answer.Should().Be(FilesAnswer.Mixed);
            verdict.Servers.Should().HaveCount(9).And.OnlyContain(f => f.Season == 3);
            RemakeText.FromAnother(ContentType.Tv, verdict.Servers, server.Name).Should().Be("9 episodes are from MacGyver (2016).");
        }

        [Test]
        public void the_reason_says_what_the_files_have()
        {
            var (app, server) = (Show(77847), Show(311902));
            var files = Files(app, app, e => e.Season == 1 && e.Number <= 12 ? "year" : "bare").Where(f => f.Season == 1).ToList();
            var found = new RemakeAnswer(app, server, new FilesJudge(app, server).Judge(files)) { FileCount = files.Count };

            RemakeText.TheyAre(found, true).Should().Be("The files are MacGyver (1985): season 1 has 22 episodes, and 12 release names say 1985.");
            RemakeText.Sides(found).Should().Equal("MacGyver (1985): season 1 has 22 episodes, 12 release names say 1985, 22 pictures have the old, nearly square shape.", "MacGyver (2016): nothing.");
        }

        // The app named the file by its own list, so its name now says nothing for the app's side; the other's title in it does.
        [Test]
        public void a_name_the_app_gave_is_no_witness()
        {
            var (app, server) = (Show(77847), Show(311902));
            var files = Files(app, app, _ => "none").Where(f => f.Season == 1 && f.Numbers[0] <= 20).ToList();

            new FilesJudge(app, server).Judge(files).Evidence.Should().OnlyContain(e => e.Sign == FileSign.Shape);

            var theirs = files.Take(5).Select(f => f with { Path = $"Show/S01E0{f.Numbers[0]} - {server.Episodes.First(e => e.Season == 1 && e.Number == f.Numbers[0]).Title}.mkv", Width = Wide, Height = 1080 }).ToList();
            new FilesJudge(app, server).Judge(theirs).Answer.Should().Be(FilesAnswer.Server);
        }

        [TestCase("The.Thing.1982.1080p.BluRay.x264-ABC", 109, FilesAnswer.App)]
        [TestCase("The.Thing.2011.1080p.BluRay.x264-ABC", 103, FilesAnswer.Server)]
        [TestCase("The.Thing.1080p.BluRay.x264-ABC", 109, FilesAnswer.Unsure)]
        [TestCase(null, 103, FilesAnswer.Unsure)]
        public void a_movies_one_file_is_told_by_its_release(string release, int minutes, FilesAnswer answer)
        {
            var app = new TitleFacts("The Thing", 1982) { Runtime = TimeSpan.FromMinutes(109) };
            var server = new TitleFacts("The Thing", 2011) { Runtime = TimeSpan.FromMinutes(103) };

            JudgeMovie(app, server, release, minutes).Should().Be(answer);
        }

        // Named as one and as long as the other: nobody can tell.
        [TestCase(119, FilesAnswer.App)]
        [TestCase(92, FilesAnswer.Unsure)]
        public void a_movie_as_long_as_the_other_one_is_not_certain(int minutes, FilesAnswer answer)
        {
            var app = new TitleFacts("Ocean's Eleven", 2001) { Runtime = TimeSpan.FromMinutes(117) };
            var server = new TitleFacts("Ocean's Eleven", 1960) { Runtime = TimeSpan.FromMinutes(92) };

            JudgeMovie(app, server, "Oceans.Eleven.2001.1080p.BluRay-ABC", minutes).Should().Be(answer);
        }

        private static FilesAnswer JudgeMovie(TitleFacts app, TitleFacts server, string release, int minutes) => new FilesJudge(app, server).Judge(new[]
        {
            new SeenFile(1, "Movie/Movie.mkv") { Releases = release == null ? Array.Empty<string>() : new[] { release }, Runtime = TimeSpan.FromMinutes(minutes), Width = Wide, Height = 800 }
        }).Answer;

        // Nearly every release of the American one is named without its country.
        [TestCase("The.Office.S01E0{0}.720p.HDTV.x264-ABC", FilesAnswer.Unsure)]
        [TestCase("The.Office.US.S01E0{0}.720p.HDTV.x264-ABC", FilesAnswer.Server)]
        public void a_name_without_its_country_says_nothing(string release, FilesAnswer answer)
        {
            var episodes = Enumerable.Range(1, 6).Select(n => new ListedEpisode(1, n, null)).ToList();
            var british = new TitleFacts("The Office", 2001) { Episodes = episodes };
            var american = new TitleFacts("The Office (US)", 2005) { Episodes = episodes };
            var files = episodes.Select(e => new SeenFile(e.Number, $"e{e.Number}.mkv") { Season = 1, Numbers = new[] { e.Number }, Releases = new[] { string.Format(release, e.Number) } }).ToList();

            new FilesJudge(british, american).Judge(files).Answer.Should().Be(answer);
            new FilesJudge(american, british).Judge(files).Answer.Should().Be(answer == FilesAnswer.Server ? FilesAnswer.App : answer);
        }

        // Three of them aren't sixty, and a season says nothing of another one.
        [TestCase(1, 3, FilesAnswer.Unsure)]
        [TestCase(1, 22, FilesAnswer.Unsure)]
        [TestCase(2, 22, FilesAnswer.App)]
        public void a_few_files_never_decide_for_the_rest(int seasons, int named, FilesAnswer answer)
        {
            var (app, server) = (Show(77847), Show(311902));
            var files = Files(app, app, e => e.Season <= seasons && e.Number <= named ? "year" : "bare").Where(f => f.Season is 1 or 2).ToList();

            new FilesJudge(app, server).Judge(files).Answer.Should().Be(answer);
        }

        // The app's own name for the file has the other's title in it.
        [Test]
        public void an_episode_title_that_only_goes_on_after_the_others_says_nothing()
        {
            var app = new TitleFacts("Ghosts", 2019) { Episodes = new[] { new ListedEpisode(1, 1, "Pilot (1)") } };
            var server = new TitleFacts("Ghosts", 2021) { Episodes = new[] { new ListedEpisode(1, 1, "Pilot") } };
            var file = new SeenFile(1, "Ghosts/Ghosts - S01E01 - Pilot (1).mkv") { Season = 1, Numbers = new[] { 1 }, Releases = new[] { "Ghosts.S01E01.720p.HDTV-ABC" } };

            new FilesJudge(app, server).Judge(new[] { file }).Evidence.Should().BeEmpty();
        }

        [Test]
        public void albums_only_one_artist_made_say_whose_the_folder_is()
        {
            var app = new TitleFacts("Beverly", null) { Albums = new[] { "Careers", "The Blue Swell", "Beverly" } };
            var server = new TitleFacts("Beverly", null) { Albums = new[] { "AWESOME", "24", "Beverly" } };

            Judge("Careers", "The Blue Swell").Should().Be(FilesAnswer.App);
            Judge("Beverly").Should().Be(FilesAnswer.Unsure);
            Judge("Careers", "24").Should().Be(FilesAnswer.Mixed);
            RemakeText.FromAnother(ContentType.Music, new[] { new SeenFile(1, "24") { Album = "24" } }, "Beverly").Should().Be("1 album is by Beverly.");

            FilesAnswer Judge(params string[] albums) => new FilesJudge(app, server).Judge(albums.Select((a, i) => new SeenFile(i, a) { Album = a }).ToList()).Answer;
        }
    }
}
