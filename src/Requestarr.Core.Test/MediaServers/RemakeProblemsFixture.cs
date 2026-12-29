using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // The app and Plex each say another one of two shows by one name: the files decide who's right, and nothing is changed
    // without asking unless it's the app.
    [TestFixture]
    public class RemakeProblemsFixture : PlexProblemScenario
    {
        private const int Old = 77847;
        private const int New = 311902;
        private const string Folder = "MacGyver (1985)";
        private const string Is1985 = "MacGyver.1985.S01E0{0}.480p.DVDRip.x264-GRP";
        private const string Is2016 = "MacGyver.2016.S01E0{0}.1080p.WEB.h264-GRP";
        private const string SaysNothing = "MacGyver.S01E0{0}.720p.WEB.h264-GRP";

        private static readonly Actor Owner = Actor.Web("owner");

        private int _series;

        [SetUp]
        public void PlexShowsTheRemake()
        {
            Sonarr.Catalog.Add(new MediaLookupResult { Title = "MacGyver", Year = 1985, TvdbId = Old, TitleSlug = "macgyver", Seasons = new() { 1 }, Path = $"/data/tv/{Folder}" });
            Sonarr.Catalog.Add(new MediaLookupResult { Title = "MacGyver", Year = 2016, TvdbId = New, Seasons = new() { 1 } });
            _series = Sonarr.AddToLibrary(Old);
            Sonarr.Season(_series, 1, 6, 6);
            KnownTitles.Known.Add(new TitleFacts("MacGyver", 2016) { Ids = new[] { $"tvdb://{New}" } });
            Plex.Known[$"tvdb-{Old}"] = new PlexItem("0", "MacGyver", 1985, new[] { $"tvdb://{Old}" }) { Guid = "plex://show/old" };
            Shows(New, 2016);
        }

        private void Shows(int tvdbId, int year)
        {
            Plex.Items.Clear();
            Plex.Items.Add(new PlexItem("5", "MacGyver", year, new[] { $"tvdb://{tvdbId}" }) { Guid = $"plex://show/{year}" });
        }

        // What each episode's file came in as.
        private void Files(params string[] releases) => Sonarr.FilesOf[_series] = releases.Select((release, i) =>
        {
            var path = $"{Folder}/Season 1/e{i + 1}.mkv";
            Plex.Disk[$"{FakePlexServer.Tv}/{path}"] = true;
            Plex.Sizes[$"{FakePlexServer.Tv}/{path}"] = 10;
            Plex.Under[$"{FakePlexServer.Tv}/{path}"] = "5";

            return new LibraryFile(FileOf(i + 1), new JObject()) { Path = $"/data/tv/{path}", Size = 10, SeasonNumber = 1, OriginalName = string.Format(release, i + 1) };
        }).ToList();

        private int FileOf(int episode) => Sonarr.Episodes[_series].Single(e => e.EpisodeNumber == episode).EpisodeFileId ?? 0;

        private static string[] Six(string release) => Enumerable.Repeat(release, 6).ToArray();

        private void Requested() => Mocker.Resolve<IRequestRepository>().Insert(new Request
        {
            ContentType = ContentType.Tv, Title = "MacGyver", Year = 1985, TvdbId = Old, BackendId = Instance("Sonarr").Id, ExternalItemId = _series, Status = RequestStatus.Available, OwnerUserId = UserFor(Alice).Id
        });

        private async Task<MediaServerProblem> Found()
        {
            await Problems.CheckAsync();
            return Problems.All().Single();
        }

        [Test]
        public async Task files_that_are_the_apps_change_plex_once_an_admin_says_so()
        {
            Files(Six(Is1985));

            var row = await Found();

            row.Should().BeEquivalentTo(new
            {
                Title = Folder,
                Problem = "Plex shows the wrong show.",
                Says = "Sonarr: MacGyver (1985). Plex: MacGyver (2016).",
                Why = "The files are MacGyver (1985): 6 release names say 1985.",
                Plan = "Change Plex to MacGyver (1985).",
                Fix = ProblemFix.Change,
                Answer = FilesAnswer.App
            });
            Plex.Did.Should().BeEmpty("nobody asked for it");

            Problems.Fix(row.Id, Owner);
            Plex.Items.Single().Year.Should().Be(1985);
            Problems.All().Should().BeEmpty();
        }

        [Test]
        public async Task a_requested_title_whose_files_agree_with_the_app_is_put_right_by_itself()
        {
            Requested();
            Files(Six(Is1985));

            await Problems.CheckAsync();

            Plex.Items.Single().Year.Should().Be(1985);
            Problems.All().Should().BeEmpty();
        }

        [Test]
        public async Task files_that_are_plexs_leave_it_to_the_admin_to_add_the_other_show()
        {
            Files(Six(Is2016));

            var row = await Found();

            row.Should().BeEquivalentTo(new
            {
                Why = "The files are MacGyver (2016): 6 release names say 2016.",
                Plan = "Add MacGyver (2016) in Sonarr and remove MacGyver (1985).",
                Fix = ProblemFix.None
            });
            Problems.Fix(row.Id, Owner).Success.Should().BeFalse();
            Problems.FixAllQuestion().Should().BeNull();
            Plex.Did.Should().BeEmpty();
        }

        [Test]
        public async Task a_requested_title_with_the_other_shows_files_gets_its_own_after_asking()
        {
            Requested();
            Files(Six(Is2016));
            Sonarr.Episodes[_series].ForEach(e => Sonarr.Grab(_series, 1, e.Id, string.Format(Is2016, e.EpisodeNumber), $"DL{e.EpisodeNumber}"));
            Sonarr.Episodes[_series].ForEach(e => Sonarr.Import(_series, 1, e.Id, string.Format(Is2016, e.EpisodeNumber), $"DL{e.EpisodeNumber}"));

            var row = await Found();

            row.Plan.Should().Be("Drop 6 episodes and search for MacGyver (1985) again.");
            Sonarr.DeletedFiles.Should().BeEmpty();
            Plex.Did.Should().BeEmpty();

            Problems.Fix(row.Id, Owner);
            Sonarr.DeletedFiles.Should().HaveCount(6);
            Sonarr.MarkedFailed.Should().HaveCount(6);
            Sonarr.EpisodeSearches.Should().ContainSingle().Which.Should().HaveCount(6);
            Problems.All().Should().BeEmpty();
        }

        // The ones gone by then are searched for all the same, and the rest waits for the next press.
        [Test]
        public async Task a_file_that_cannot_be_dropped_keeps_no_other_from_being_searched_for()
        {
            Requested();
            Files(Six(Is2016));
            var row = await Found();
            Sonarr.StuckFiles.Add(FileOf(3));

            Problems.Fix(row.Id, Owner);

            Sonarr.DeletedFiles.Should().HaveCount(2);
            Sonarr.EpisodeSearches.Should().ContainSingle().Which.Should().HaveCount(2);
            Problems.All().Single().Reason.Should().NotBeNullOrEmpty();
        }

        [Test]
        public async Task a_show_with_files_of_both_only_loses_the_other_shows()
        {
            Files(Is1985, Is1985, Is1985, Is2016, Is2016, Is2016);

            var row = await Found();

            row.Should().BeEquivalentTo(new { Answer = FilesAnswer.Mixed, Why = "3 episodes are from MacGyver (2016).", Fix = ProblemFix.Replace });
            row.WrongFiles.Should().BeEquivalentTo(new[] { FileOf(4), FileOf(5), FileOf(6) });
        }

        [Test]
        public async Task files_that_say_nothing_are_never_decided_on_without_the_admin()
        {
            Requested();
            Files(Six(SaysNothing));

            var row = await Found();

            row.Should().BeEquivalentTo(new { Answer = FilesAnswer.Unsure, Why = "Not sure which one the files are.", Fix = ProblemFix.ChangeAnyway });
            row.Sides.Should().Equal("MacGyver (1985): nothing.", "MacGyver (2016): nothing.");
            Plex.Did.Should().BeEmpty();
            Problems.FixAll(Owner).Success.Should().BeFalse();

            Problems.Fix(row.Id, Owner);
            Plex.Items.Single().Year.Should().Be(1985);
        }

        // Asked in the private list as on the web page.
        [Test]
        public async Task what_the_admin_must_decide_is_asked_in_discord_first()
        {
            Files(Six(SaysNothing));
            await Problems.CheckAsync();

            var list = (await Press(Posts[0].Buttons.Single().CustomId)).LastReply;
            list.Cards.Single().Text.Should().Be("**MacGyver (1985)** · TV\nPlex shows the wrong show.\nSonarr: MacGyver (1985). Plex: MacGyver (2016).\nNot sure which one the files are.\nChange Plex to MacGyver (1985).");
            list.Cards[0].Buttons.Single().Label.Should().Be("Change Plex");

            var question = (await Press(list.Cards[0].Buttons[0].CustomId)).LastReply.Cards.Single();
            question.Text.Should().Be("**MacGyver (1985)**\nChange Plex to MacGyver (1985)?");
            Plex.Did.Should().BeEmpty();

            await Press(question.Buttons[0].CustomId);
            Plex.Items.Single().Year.Should().Be(1985);
        }

        [Test]
        public async Task an_ignored_title_stays_away_until_an_admin_wants_it_back()
        {
            Files(Six(SaysNothing));
            var row = await Found();

            Problems.Ignore(row.Id, Owner).Success.Should().BeTrue();
            Requested();
            Files(Six(Is1985));
            await Problems.CheckAsync();

            Problems.All().Should().BeEmpty();
            Plex.Did.Should().BeEmpty("an ignored title isn't put right by itself, whatever its files say");

            Problems.StopIgnoring(Problems.Ignored().Single().Id, Owner);
            Problems.Ignored().Should().BeEmpty();
            Problems.All().Single().Fix.Should().Be(ProblemFix.Change);
        }

        // Changed to 1985 before the files were asked: they're the other show's.
        [Test]
        public async Task a_title_put_right_wrongly_before_is_listed_and_a_right_one_is_not()
        {
            Shows(Old, 1985);
            PutRightBefore();
            Files(Six(Is2016));

            var row = await Found();
            row.Should().BeEquivalentTo(new { Problem = "Plex was changed to the wrong show.", Plan = "Add MacGyver (2016) in Sonarr and remove MacGyver (1985)." });

            // It stays while it's wrong, and goes once its files are its own.
            (await Found()).Id.Should().Be(row.Id);
            Files(Six(Is1985));
            await Problems.CheckAsync();
            Problems.All().Should().BeEmpty();
            LookBacks.All().Should().BeEmpty("it was looked at and is right");
        }

        [Test]
        public async Task a_title_put_right_before_is_looked_at_until_what_it_could_have_been_can_be_read()
        {
            Shows(Old, 1985);
            PutRightBefore();
            Files(Six(SaysNothing));
            KnownTitles.Known[0] = KnownTitles.Known[0] with { IsUnread = true };

            await Problems.CheckAsync();
            Problems.All().Should().BeEmpty();
            LookBacks.All().Should().ContainSingle();

            KnownTitles.Known[0] = KnownTitles.Known[0] with { IsUnread = false };
            await Problems.CheckAsync();
            LookBacks.All().Should().BeEmpty();
        }

        private ILookBackRepository LookBacks => Mocker.Resolve<ILookBackRepository>();

        private void PutRightBefore() => LookBacks.Insert(new LookBack { Target = $"{Instance("Sonarr").Id}:{_series}", Detail = $"{Folder}: right." });

        // The row is about something else since: what was asked then isn't what would be done now.
        [Test]
        public async Task a_button_from_before_the_row_changed_does_nothing()
        {
            Requested();
            Files(Six(SaysNothing));
            var before = await Found();
            Files(Six(Is2016));
            var row = await Found();

            row.Fix.Should().Be(ProblemFix.Replace);
            Problems.Fix(before.Id, Owner).Success.Should().BeFalse();
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task an_ignored_title_stays_ignored_while_plex_is_switched_off()
        {
            Files(Six(SaysNothing));
            Problems.Ignore((await Found()).Id, Owner);

            Server.Enable = false;
            await Problems.CheckAsync();
            Problems.Ignored().Should().ContainSingle();

            Server.Enable = true;
            await Problems.CheckAsync();
            Problems.All().Should().BeEmpty();
            Problems.Ignored().Should().ContainSingle();
        }

        [Test]
        public async Task the_page_has_the_row_its_question_and_where_to_open_it()
        {
            Files(Six(SaysNothing));
            await Problems.CheckAsync();
            var page = Mocker.Resolve<PortalMediaServerProblems>();

            page.Rows(ContentType.Movie, false).Should().BeEmpty();
            page.Rows(ContentType.Tv, true).Should().BeEmpty();
            var row = page.Rows(ContentType.Tv, false).Single();
            row.Should().BeEquivalentTo(new { Button = "Change Plex", Question = "Change Plex to MacGyver (1985)?", IsIgnored = false });

            var details = await page.DetailsAsync(row.Id);
            details.Should().BeEquivalentTo(new { Folder = $"/data/tv/{Folder}", ShownAs = "MacGyver (2016)", App = "Sonarr" });
            details.ServerUrl.Should().Be("https://app.plex.tv/desktop/#!/server/server/details?key=%2Flibrary%2Fmetadata%2F5");
            (await page.DetailsAsync(0)).Should().BeNull();
        }
    }
}
