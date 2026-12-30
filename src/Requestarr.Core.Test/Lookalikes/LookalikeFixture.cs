using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Lookalikes
{
    // Two titles that differ only by "The": each goes in with its own folder and refuses the other's releases, and a file
    // or a download that's the other's all the same is taken out and searched for again. Titles without a lookalike are
    // sent and followed as ever.
    [TestFixture]
    public class LookalikeFixture : FeedScenario
    {
        private const int Runner = 1377237;
        private const int TheRunner = 1386315;
        private const int Kingdom = 469578;
        private const int TheKingdom = 462015;
        private const int File = 50;
        private const string Download = "DL1";
        private const string RunnerRelease = "Runner.2026.1080p.WEB-DL.H264-GRP";
        private const string TheRunnerRelease = "The.Runner.2026.1080p.WEB-DL.H264-GRP";
        private const string Caught = "Runner arrived as **The Runner** (2026). Removed, and searching again.";
        private const string CheckIt = "Check **Runner** (2026): the file may be another title.";

        private ITitleWatchRepository Watches => Mocker.Resolve<ITitleWatchRepository>();

        [SetUp]
        public void Pairs()
        {
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Runner", Year = 2026, TmdbId = Runner });
            Radarr.Catalog.Add(new MediaLookupResult { Title = "The Runner", Year = 2026, TmdbId = TheRunner });
            Radarr.Catalog.Add(new MediaLookupResult { Title = "The Runner", Year = 2015, TmdbId = 277546 });
            Sonarr.Catalog.Add(new MediaLookupResult { Title = "Kingdom (2025)", Year = 2025, TvdbId = Kingdom, Seasons = new() { 1 } });
            Sonarr.Catalog.Add(new MediaLookupResult { Title = "The Kingdom (2025)", Year = 2025, TvdbId = TheKingdom, Seasons = new() { 1 } });
        }

        [TestCase(Runner, TheRunner)]
        [TestCase(TheRunner, Runner)]
        public async Task both_movies_go_in_apart_in_either_order(int first, int second)
        {
            await SentMovie(Alice, first);
            await SentMovie(Alice, second);

            Radarr.Adds.Select(a => a.FolderEnding).Should().Equal($"{{tmdb-{first}}}", $"{{tmdb-{second}}}");
            ProfileFor(Runner).Ignored.Single().Should().Contain(@"the[\W_]+runner[\W_]+(?:2025|2026|2027)");
            ProfileFor(TheRunner).Ignored.Single().Should().Contain(@"?runner[\W_]+(?:2025|2026|2027)");
            Radarr.Adds.Should().OnlyContain(a => a.Tags.Count == 1);
        }

        // One in the year beside it could be the same movie, by another source. One from decades ago is only told apart
        // when it's in the library too.
        [Test]
        public async Task one_name_in_two_years_goes_in_apart()
        {
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Monster", Year = 2022, TmdbId = 896166, OtherTitles = { "Monster" } });
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Monster", Year = 2023, TmdbId = 1050035 });
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Monster", Year = 2003, TmdbId = 504 });

            await SentMovie(Alice, 896166);
            Radarr.ReleaseProfiles.Single().Ignored.Should().ContainSingle().Which.Should().Contain(@"monster[\W_]+2023");

            await SentMovie(Alice, 504);
            ProfileFor(504).Ignored.Should().ContainSingle().Which.Should().Contain(@"monster[\W_]+2022");
        }

        [Test]
        public async Task shows_go_in_apart_too()
        {
            await SentShow(Alice, Kingdom, 1);

            Sonarr.Adds.Single().FolderEnding.Should().Be($"{{tvdb-{Kingdom}}}");
            Sonarr.ReleaseProfiles.Single().Ignored.Single().Should().Contain(@"the[\W_]+kingdom");
        }

        [Test]
        public async Task a_title_without_a_lookalike_is_sent_and_followed_as_ever()
        {
            var request = await SentMovie();
            Arrived(request, TheRunnerRelease);
            await Availability.CheckAllAsync();

            Radarr.Adds.Single().FolderEnding.Should().BeNull();
            Radarr.Adds.Single().Tags.Should().BeEmpty();
            Radarr.ReleaseProfiles.Should().BeEmpty();
            Watches.All().Should().BeEmpty();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
        }

        [Test]
        public async Task the_other_titles_file_is_taken_out_and_the_right_one_searched_for()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, TheRunnerRelease);
            var told = ChannelFor(Alice).Messages.Count;

            await Availability.CheckAllAsync();

            Radarr.DeletedMovieFiles.Should().Equal(File);
            Radarr.MarkedFailed.Should().Equal(1);
            Radarr.MovieSearches.Should().Equal(request.ExternalItemId.Value);
            Lines().Should().Equal(Caught);
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            ChannelFor(Alice).Messages.Should().HaveCount(told, "the member is told nothing extra");
        }

        [Test]
        public async Task the_member_hears_nothing_when_what_was_downloading_is_taken_out()
        {
            var request = await SentMovie(Alice, Runner);
            Radarr.Queues[request.ExternalItemId.Value] = new List<QueueEntry> { new(null, TheRunnerRelease, "downloading", "ok", "downloading", 1000, 500, null) };
            await Availability.CheckAllAsync();
            Reload(request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            var told = ChannelFor(Alice).Messages.Count;

            Radarr.Queues.Clear();
            Arrived(request, TheRunnerRelease);
            await Availability.CheckAllAsync();

            Reload(request.Id).Progress.Should().Be(DownloadProgress.None);
            ChannelFor(Alice).Messages.Should().HaveCount(told);
        }

        [Test]
        public async Task a_failed_block_never_holds_up_the_search_or_the_request()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, RunnerRelease);
            await Availability.CheckAllAsync();
            Arrived(request, TheRunnerRelease, file: File + 1);
            Radarr.FailsToBlock = true;

            await Availability.CheckAllAsync();

            Radarr.MovieSearches.Should().Equal(request.ExternalItemId.Value);
            Lines().Should().Equal(Caught);
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            ExceptionVerification.ExpectedWarns(1);
        }

        // The app deletes it all the same once the call has timed out.
        [Test]
        public async Task a_file_deleted_late_still_sends_the_request_back()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, RunnerRelease);
            await Availability.CheckAllAsync();
            Arrived(request, TheRunnerRelease, file: File + 1);
            Radarr.FailsToDelete = true;

            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            Radarr.MarkedFailed.Should().Equal(1);
            Radarr.MovieSearches.Should().HaveCount(1);
            Lines().Should().Equal(CheckIt);
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);

            Radarr.FailsToDelete = false;
            await Radarr.DeleteMovieFileAsync(null, File + 1);
            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public async Task every_request_for_the_title_shows_it()
        {
            var request = await SentMovie(Alice, Runner);
            var watch = Watches.Find(request.BackendId.Value, request.ExternalItemId.Value);
            Arrived(request, TheRunnerRelease);
            Radarr.MovieSearches.Clear();

            await Mocker.Resolve<IArrivalCheck>().CheckAsync(Reload(request.Id), Mocker.Resolve<IBackendService>().Find(watch.BackendId));

            Watches.Get(watch.Id).Due.Should().Equal(request.Id);
            await Availability.CheckAllAsync();
            Watches.Get(watch.Id).Due.Should().BeEmpty();
        }

        // Another title that isn't in the library may have nothing to do with what came: only its year settles it.
        [Test]
        public async Task a_file_that_may_be_another_title_is_left_for_the_admins()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, "The.Runner.2027.1080p.WEB-DL.H264-GRP");

            await Availability.CheckAllAsync();

            Radarr.DeletedMovieFiles.Should().BeEmpty();
            Lines().Should().Equal(CheckIt);
        }

        [Test]
        public async Task a_file_whose_history_is_not_there_yet_is_judged_by_the_next_check()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, TheRunnerRelease);
            var history = Radarr.MovieHistory[request.ExternalItemId.Value];
            Radarr.MovieHistory[request.ExternalItemId.Value] = new List<EpisodeHistoryEvent>();
            Radarr.FilesOf[request.ExternalItemId.Value] = new List<LibraryFile> { FileNamed(File, null) with { Added = DateTime.UtcNow } };

            await Availability.CheckAllAsync();
            Lines().Should().BeEmpty();

            Radarr.MovieHistory[request.ExternalItemId.Value] = history;
            await Availability.CheckAllAsync();
            Radarr.DeletedMovieFiles.Should().Equal(File);
        }

        [Test]
        public async Task the_right_file_stays_and_is_looked_at_once()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, RunnerRelease);

            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            Radarr.DeletedMovieFiles.Should().BeEmpty();
            Lines().Should().BeEmpty();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
        }

        // /replace changes only the file, so its new copy sets off nothing on the media server.
        [Test]
        public async Task a_new_file_has_its_match_checked_unless_replace_brought_it([Values] bool isReplaced)
        {
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { new() { Id = 1, Name = "Attic", Implementation = "Plex", Enable = true } });
            var request = await SentMovie(Alice, Runner);
            Arrived(request, RunnerRelease);

            if (isReplaced)
            {
                Mocker.Resolve<IEpisodeFlagRepository>().Insert(new EpisodeFlag { ContentType = ContentType.Movie, BackendId = request.BackendId.Value, SeriesId = request.ExternalItemId.Value, Show = "Runner (2026)", Flagged = DateTime.UtcNow });
            }

            await Availability.CheckAllAsync();

            Mocker.Resolve<IPendingMatchRepository>().All().Should().HaveCount(isReplaced ? 0 : 1);
        }

        [Test]
        public async Task a_file_the_app_has_no_grab_for_stays_and_the_admins_look_once()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, TheRunnerRelease, isGrabbed: false);

            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            Radarr.DeletedMovieFiles.Should().BeEmpty();
            Lines().Should().Equal(CheckIt);
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
        }

        [Test]
        public async Task a_ready_title_whose_file_is_replaced_by_the_others_goes_back_to_downloading()
        {
            var request = await SentMovie(Alice, Runner);
            Arrived(request, RunnerRelease);
            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
            var told = ChannelFor(Alice).Messages.Count;

            Arrived(request, TheRunnerRelease, file: File + 1);
            await Availability.CheckAllAsync();

            Radarr.DeletedMovieFiles.Should().Equal(File + 1);
            Radarr.MovieSearches.Should().Equal(request.ExternalItemId.Value);
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            Reload(request.Id).Fulfilled.Should().BeNull();
            ChannelFor(Alice).Messages.Should().HaveCount(told, "the request's message is edited, not posted again");
        }

        [Test]
        public async Task a_stuck_download_of_the_other_title_is_removed_and_blocked()
        {
            var request = await SentMovie(Alice, Runner);
            Grabbed(request, TheRunnerRelease);
            Radarr.Downloads.Add(new QueuedDownload(9, 77, null, Download, true));

            await Availability.CheckAllAsync();

            Radarr.BlockedQueued.Should().Equal(9);
            Radarr.MovieSearches.Should().Equal(request.ExternalItemId.Value);
            Lines().Should().Equal(Caught);
        }

        [Test]
        public async Task its_own_download_taken_for_the_other_title_is_left_for_the_admins()
        {
            var request = await SentMovie(Alice, Runner);
            Grabbed(request, RunnerRelease);
            Radarr.Downloads.Add(new QueuedDownload(9, 77, null, Download, true));

            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            Radarr.BlockedQueued.Should().BeEmpty();
            Lines().Should().Equal(CheckIt);
        }

        // Its download, listed under this one, would read as this one's trouble.
        [Test]
        public async Task the_other_titles_download_is_dealt_with_before_this_one_is_looked_at()
        {
            var runner = await SentMovie(Alice, Runner);
            var theRunner = await SentMovie(Alice, TheRunner);
            Grabbed(theRunner, RunnerRelease);
            Radarr.Downloads.Add(new QueuedDownload(9, runner.ExternalItemId.Value, null, Download, true));

            await Availability.CheckAsync(runner.Id);

            Radarr.BlockedQueued.Should().Equal(9);
            Radarr.MovieSearches.Should().Equal(theRunner.ExternalItemId.Value);
            Lines().Should().Equal("The Runner arrived as **Runner** (2026). Removed, and searching again.");
        }

        [Test]
        public async Task a_show_loses_only_the_other_shows_episode()
        {
            var request = await SentShow(Alice, Kingdom, 1);
            var series = request.ExternalItemId.Value;
            Sonarr.Season(series, 1, aired: 2, withFiles: 2);
            var watch = Watches.On(request.BackendId.Value).Single();
            watch.Lookalikes.ForEach(l => l.InLibrary = true);
            Watches.Update(watch);
            var episodes = Sonarr.Episodes[series] = Sonarr.Episodes[series].Select((e, i) => e with { EpisodeFileId = File + i }).ToList();
            Sonarr.FilesOf[series] = new List<LibraryFile> { FileNamed(File, 1), FileNamed(File + 1, 1) };
            Sonarr.History[(series, 1)] = new List<EpisodeHistoryEvent>
            {
                new(4, episodes[1].Id, EpisodeHistoryEvents.Imported, "B", "The.Kingdom.S01E02.1080p-GRP", File + 1),
                new(3, episodes[0].Id, EpisodeHistoryEvents.Imported, "A", "Kingdom.S01E01.1080p-GRP", File),
                new(2, episodes[1].Id, EpisodeHistoryEvents.Grabbed, "B", "The.Kingdom.S01E02.1080p-GRP", null),
                new(1, episodes[0].Id, EpisodeHistoryEvents.Grabbed, "A", "Kingdom.S01E01.1080p-GRP", null)
            };

            await Availability.CheckAllAsync();

            Sonarr.DeletedFiles.Should().Equal(File + 1);
            Sonarr.MarkedFailed.Should().Equal(2);
            Lines().Should().Equal("Kingdom (2025) arrived as **The Kingdom (2025)**. Removed, and searching again.");
        }

        // Sonarr can know one by the other's name.
        [TestCase("Harry Potter at Home", 2020, "Harry Potter", 2026, "Harry.Potter.at.Home.S01E01.1080p-GRP", "Harry.Potter.2026.S01E02.1080p-GRP")]
        [TestCase("Harry Potter", 2026, "Harry Potter at Home", 2020, "Harry.Potter.2026.S01E01.1080p-GRP", "Harry.Potter.at.Home.S01E02.1080p-GRP")]
        public async Task a_show_whose_name_starts_anothers_loses_only_the_others_episode(string title, int year, string other, int otherYear, string own, string others)
        {
            Sonarr.Catalog.Add(new MediaLookupResult { Title = title, Year = year, TvdbId = 383099, Seasons = new() { 1 } });
            Sonarr.Catalog.Add(new MediaLookupResult { Title = other, Year = otherYear, TvdbId = 433637, Seasons = new() { 1 }, LibraryId = 78 });
            var request = await SentShow(Alice, 383099, 1);
            Sonarr.Adds.Last().FolderEnding.Should().Be("{tvdb-383099}");
            Sonarr.ReleaseProfiles.Should().BeEmpty("nothing is set up in the app for a name that only starts the same");

            var series = request.ExternalItemId.Value;
            Sonarr.Season(series, 1, aired: 2, withFiles: 2);
            var episodes = Sonarr.Episodes[series] = Sonarr.Episodes[series].Select((e, i) => e with { EpisodeFileId = File + i }).ToList();
            Sonarr.FilesOf[series] = new List<LibraryFile> { FileNamed(File, 1), FileNamed(File + 1, 1) };
            Sonarr.History[(series, 1)] = new List<EpisodeHistoryEvent>
            {
                new(4, episodes[1].Id, EpisodeHistoryEvents.Imported, "B", others, File + 1),
                new(3, episodes[0].Id, EpisodeHistoryEvents.Imported, "A", own, File),
                new(2, episodes[1].Id, EpisodeHistoryEvents.Grabbed, "B", others, null),
                new(1, episodes[0].Id, EpisodeHistoryEvents.Grabbed, "A", own, null)
            };

            await Availability.CheckAllAsync();

            Sonarr.DeletedFiles.Should().Equal(File + 1);
            Lines().Should().Equal($"{title} arrived as **{other}** ({otherYear}). Removed, and searching again.");
        }

        // Releases of "The Office (US)" are named "The Office".
        [TestCase("The Office (US)", false)]
        [TestCase("Harry Potter at Home", true)]
        public async Task shows_already_there_are_watched_when_one_goes_on_after_the_other(string title, bool isWatched)
        {
            var other = title.Split(" (")[0].Replace(" at Home", string.Empty);
            Sonarr.Catalog.Add(new MediaLookupResult { Title = title, Year = 2005, TvdbId = 73244, Seasons = new() { 1 } });
            var request = await SentShow(Alice, 73244, 1);
            Sonarr.Catalog.Add(new MediaLookupResult { Title = other, Year = 2001, TvdbId = 78107, Seasons = new() { 1 }, LibraryId = 78 });

            await Availability.CheckAllAsync();

            Watches.On(request.BackendId.Value).Count.Should().Be(isWatched ? 1 : 0);
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task one_added_by_hand_later_is_told_apart_and_what_was_there_is_not_judged()
        {
            Radarr.Catalog.RemoveAll(c => c.TmdbId == TheRunner);
            var request = await SentMovie(Alice, Runner);
            Radarr.Adds.Single().FolderEnding.Should().BeNull();
            Arrived(request, TheRunnerRelease);
            Radarr.Catalog.Add(new MediaLookupResult { Title = "The Runner", Year = 2026, TmdbId = TheRunner, LibraryId = 77 });

            await Availability.CheckAllAsync();
            var writes = Radarr.Writes;
            await Availability.CheckAllAsync();

            Radarr.SeriesTags[request.ExternalItemId.Value].Should().Equal(ProfileFor(Runner).Tags);
            Radarr.SeriesTags[77].Should().Equal(ProfileFor(TheRunner).Tags);
            Radarr.DeletedMovieFiles.Should().BeEmpty();
            Radarr.Writes.Should().Be(writes, "they're told apart once");
        }

        [Test]
        public async Task a_name_of_its_own_is_only_refused_when_the_other_title_is_there()
        {
            Radarr.Catalog.First(c => c.TmdbId == Runner).OtherTitles.Add("The Runner");
            await SentMovie(Alice, Runner);
            Radarr.ReleaseProfiles.Should().BeEmpty();
            Radarr.Adds.Single().FolderEnding.Should().Be($"{{tmdb-{Runner}}}");

            await SentMovie(Alice, TheRunner);
            Radarr.ReleaseProfiles.Should().ContainSingle();
        }

        [Test]
        public async Task a_failed_lookup_never_holds_up_a_request()
        {
            var radarr = Mocker.Resolve<IBackendService>().All().First(b => b.Name == "Radarr");
            Radarr.Unreachable = true;

            var setup = await Mocker.Resolve<ILookalikeService>().PrepareAsync(radarr, ContentType.Movie, new MediaLookupResult { Title = "Runner", Year = 2026, TmdbId = Runner });

            setup.Should().Be(LookalikeSetup.None);
            ExceptionVerification.ExpectedWarns(1);
        }

        private ReleaseProfile ProfileFor(int tmdbId)
        {
            var tag = Radarr.Tags.Single(t => t.Name == $"requestarr-only-{tmdbId}").Id;

            return Radarr.ReleaseProfiles.Single(p => p.Tags.Contains(tag));
        }

        // What the admin channel was told without a card.
        private List<string> Lines() => Admins.Messages.Where(m => !m.Embeds.Any() && m.Content?.Contains("**") is true).Select(m => m.Content).ToList();

        private void Arrived(Request request, string release, int file = File, bool isGrabbed = true)
        {
            var movie = request.ExternalItemId.Value;
            Radarr.MovieHistory[movie] = new List<EpisodeHistoryEvent> { new(2, movie, EpisodeHistoryEvents.Imported, Download, release, file) };

            if (isGrabbed)
            {
                Radarr.MovieHistory[movie].Add(new EpisodeHistoryEvent(1, movie, EpisodeHistoryEvents.Grabbed, Download, release, null));
            }

            Radarr.FilesOf[movie] = new List<LibraryFile> { FileNamed(file, null) };
            Radarr.MovieFiles[movie] = file;
            Radarr.Imported(movie);
        }

        private void Grabbed(Request request, string release) =>
            Radarr.MovieHistory[request.ExternalItemId.Value] = new List<EpisodeHistoryEvent> { new(1, request.ExternalItemId.Value, EpisodeHistoryEvents.Grabbed, Download, release, null) };

        private static LibraryFile FileNamed(int id, int? season) => new(id, new JObject()) { SeasonNumber = season, Path = $"/data/title/{id}.mkv" };
    }
}
