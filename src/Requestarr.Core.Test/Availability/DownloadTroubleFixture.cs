using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Admin;
using Requestarr.Core.Announcements;
using Requestarr.Core.Availability;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Availability
{
    // A request is stuck or failed only once something it misses is out of options, and has a card in the admin channel for
    // exactly that long.
    [TestFixture]
    public class DownloadTroubleFixture : FeedScenario
    {
        private const string MoreEpisodes = "Episode file on disk contains more episodes than this file contains";

        // As SABnzbd names its downloads: capitals and all.
        private const string BadCopy = "SABnzbd_nzo_Bad1";

        private Request _request;
        private int _series;
        private int[] _episodes;

        // The case the owner saw: every missing episode has a download on its way, whatever became of an earlier one.
        [Test]
        public async Task refused_and_failed_downloads_are_no_trouble_while_others_are_on_their_way()
        {
            await SeasonAsync(episodes: 4, withFiles: 1);
            Refuse(_episodes[0], "second-copy");
            Sonarr.Queue(_series, _episodes[1], "failed-copy", "error", "failedPending", "failed", message: "Unpacking failed");
            Refuse(_episodes[2], BadCopy);

            foreach (var episode in _episodes.Skip(1))
            {
                Sonarr.Queue(_series, episode, $"good-{episode}");
            }

            await CheckUntilOutOfOptionsAsync();

            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            NobodyHeardOfTrouble();
            FeedCardOf(_request.Id).Embeds.Single().Description.Should().Be("TV · Downloading, 1 of 4 episodes");
        }

        [Test]
        public async Task a_refused_import_of_an_episode_thats_there_is_no_trouble()
        {
            await SeasonAsync(episodes: 2, withFiles: 1);
            Refuse(_episodes[0], "second-copy");

            await CheckUntilOutOfOptionsAsync();

            Reload(_request.Id).Progress.Should().Be(DownloadProgress.None, "the other one is still searched for");
            NobodyHeardOfTrouble();
        }

        [Test]
        public async Task an_episode_out_of_options_gives_one_card_that_names_it_while_the_rest_goes_on()
        {
            await SeasonAsync(episodes: 3, withFiles: 0);
            Refuse(_episodes[1], BadCopy);
            Sonarr.Queue(_series, _episodes[0], "good-1", left: 900);
            Sonarr.Queue(_series, _episodes[2], "good-3", left: 900);

            await Availability.CheckAllAsync();
            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Downloading, "another copy may still come");
            CardsFor(_request.Id).Should().Be(0);

            Now = Now.Add(DownloadJudge.ReplaceWithin);
            Sonarr.Queue(_series, _episodes[0], "good-1", left: 300);
            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            CardsFor(_request.Id).Should().Be(1);
            State(TroubleCard()).Should().Be($"{DiscordText.FinalStalled}: S1E2 ({MoreEpisodes})");
            Latest(Alice).Content.Should().Contain("Some of Severance").And.Contain("The rest goes on.").And.NotContain(MoreEpisodes);
            var messages = ChannelFor(Alice).MessageIds.ToList();

            // A second one joins it: the same card, and nobody is pinged again.
            Sonarr.Queues[_series].RemoveAll(q => q.PartId == _episodes[2]);
            Sonarr.FailedBefore(_series, _episodes[2], Now, "Unpacking failed");
            await CheckUntilOutOfOptionsAsync();

            CardsFor(_request.Id).Should().Be(1);
            State(TroubleCard()).Should().Be($"{DiscordText.FinalStalled}: S1E2 ({MoreEpisodes}); S1E3 (Unpacking failed)");
            ChannelFor(Alice).MessageIds.Should().Equal(messages);

            // Other copies come: it's over, and its card is gone.
            Sonarr.Queue(_series, _episodes[1], "good-2");
            Sonarr.Queue(_series, _episodes[2], "good-4");
            await Availability.CheckAllAsync();

            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            CardsFor(_request.Id).Should().Be(0);
            Reload(_request.Id).TroubleMessageId.Should().BeNull();
        }

        // Sonarr looks at a refused download again and for a moment has no warning on it: that solved nothing.
        [Test]
        public async Task a_refused_import_looked_at_again_stays_the_same_trouble()
        {
            await SeasonAsync(episodes: 1, withFiles: 0);
            Refuse(_episodes[0], BadCopy);
            await CheckUntilOutOfOptionsAsync();
            var (card, messages) = (Reload(_request.Id).TroubleMessageId, ChannelFor(Alice).MessageIds.ToList());

            Sonarr.Queue(_series, _episodes[0], BadCopy, "ok", "importPending", "completed", left: 0);
            await Availability.CheckAllAsync();
            Refuse(_episodes[0], BadCopy);
            await Availability.CheckAllAsync();

            Reload(_request.Id).TroubleMessageId.Should().Be(card);
            CardsFor(_request.Id).Should().Be(1);
            ChannelFor(Alice).MessageIds.Should().Equal(messages);
        }

        // A failed download next to a refused one: the trouble they heard of, with another name.
        [Test]
        public async Task trouble_that_changes_its_kind_isnt_told_again()
        {
            await SeasonAsync(episodes: 2, withFiles: 0);
            Sonarr.Queue(_series, _episodes[0], "one", "error", "failedPending", "failed", message: "Unpacking failed");
            Refuse(_episodes[1], BadCopy);
            await CheckUntilOutOfOptionsAsync();
            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Stalled);
            var messages = ChannelFor(Alice).MessageIds.ToList();

            Sonarr.Queue(_series, _episodes[1], BadCopy, "error", "failedPending", "failed", left: 0, message: "Unpacking failed");
            await Availability.CheckAllAsync();

            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Failed);
            ChannelFor(Alice).MessageIds.Should().Equal(messages);
            State(TroubleCard()).Should().Be($"{DiscordText.FinalDownloadFailed}: S1E1, S1E2 (Unpacking failed)");
        }

        [Test]
        public async Task when_only_the_last_episode_is_the_trouble_the_member_hears_its_some_of_it()
        {
            await SeasonAsync(episodes: 10, withFiles: 9);
            Refuse(_episodes[9], BadCopy);

            await CheckUntilOutOfOptionsAsync();

            Latest(Alice).Content.Should().Contain("Some of Severance").And.NotContain("The rest goes on.", "the rest is there");
        }

        // Failed between two checks: the queue never showed it, only Sonarr's history does.
        [Test]
        public async Task a_failure_only_the_history_shows_counts_from_when_it_failed()
        {
            await SeasonAsync(episodes: 2, withFiles: 1);
            Sonarr.FailedBefore(_series, _episodes[1], Now.AddYears(-1), "from before the request");
            await CheckUntilOutOfOptionsAsync();
            Reload(_request.Id).Progress.Should().Be(DownloadProgress.None);

            Sonarr.FailedBefore(_series, _episodes[1], Now.AddMinutes(1), "Unpacking failed");
            await CheckUntilOutOfOptionsAsync();
            Reload(_request.Id).Progress.Should().Be(DownloadProgress.None, "29 minutes");

            Now = Now.AddMinutes(1);
            await Availability.CheckAllAsync();
            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Failed);
            State(TroubleCard()).Should().Be($"{DiscordText.FinalDownloadFailed}: S1E2 (Unpacking failed)");
        }

        [Test]
        public async Task while_it_only_searches_the_history_is_asked_every_half_hour_at_most()
        {
            await SeasonAsync(episodes: 2, withFiles: 1);

            for (var minute = 0; minute < 60; minute += 5)
            {
                await Availability.CheckAllAsync();
                Now = Now.AddMinutes(5);
            }

            Sonarr.HistoryReads.Should().Be(2);
        }

        // Twelve at once: those behind the others wait for their turn, and aren't stuck for it.
        [Test]
        public async Task a_queued_download_moves_as_long_as_the_requests_others_do()
        {
            await SeasonAsync(episodes: 2, withFiles: 0);
            Sonarr.Queue(_series, _episodes[1], "second", status: "queued", left: 1000);

            for (var left = 900; left > 100; left -= 100)
            {
                Sonarr.Queue(_series, _episodes[0], "first", left: left);
                await Availability.CheckAllAsync();
                Now = Now.AddHours(1);
            }

            Reload(_request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            NobodyHeardOfTrouble();

            // Both stand still now.
            Now = Now.Add(DownloadJudge.StallAfter);
            await Availability.CheckAllAsync();
            State(TroubleCard()).Should().Be($"{DiscordText.FinalStalled}: S1E1, S1E2 ({DiscordText.NoProgressFor(6)})");
        }

        [Test]
        public async Task a_restart_keeps_what_is_due_and_tells_nobody_twice()
        {
            var movie = await SentMovie();
            Radarr.QueueIssue(movie.ExternalItemId.Value, "failed", "error", "failedPending", "Unpacking failed");
            await Availability.CheckAllAsync();
            Reload(movie.Id).Progress.Should().Be(DownloadProgress.None, "still searching");

            // Radarr dropped the failed one from its queue meanwhile. Everything needed is with the request.
            Radarr.Queues.Clear();
            Now = Now.Add(DownloadJudge.ReplaceWithin);
            await Mocker.Resolve<IAdminCards>().CatchUpAsync();
            await Availability.CheckAllAsync();
            var messages = ChannelFor(Alice).MessageIds.ToList();
            await Mocker.Resolve<IAdminCards>().CatchUpAsync();
            await Availability.CheckAllAsync();

            CardsFor(movie.Id).Should().Be(1);
            State(TroubleCard(movie.Id)).Should().Be($"{DiscordText.FinalDownloadFailed}: Unpacking failed");
            ChannelFor(Alice).MessageIds.Should().Equal(messages);
        }

        // From before the parts were watched one by one: real trouble is still trouble, and no news to anyone.
        [Test]
        public async Task trouble_from_before_the_update_isnt_told_again()
        {
            await SeasonAsync(episodes: 1, withFiles: 0);
            Refuse(_episodes[0], BadCopy);
            await CheckUntilOutOfOptionsAsync();
            var before = Reload(_request.Id);
            before.Watched = null;
            before.ProgressDetail = MoreEpisodes;
            RequestStore.Update(before);
            var messages = ChannelFor(Alice).MessageIds.ToList();

            await Availability.CheckAllAsync();

            ChannelFor(Alice).MessageIds.Should().Equal(messages);
            CardsFor(_request.Id).Should().Be(1);
            State(TroubleCard()).Should().Be($"{DiscordText.FinalStalled}: S1E1 ({MoreEpisodes})");
        }

        [Test]
        public async Task cancelling_or_losing_the_title_takes_the_card_away_too()
        {
            var movie = await SentMovie();
            Radarr.QueueIssue(movie.ExternalItemId.Value, "failed", "error", "failedPending", "Unpacking failed");
            await CheckUntilOutOfOptionsAsync();
            CardsFor(movie.Id).Should().Be(1);

            await CardCancel(movie.Id);

            Reload(movie.Id).Status.Should().Be(RequestStatus.Cancelled);
            CardsFor(movie.Id).Should().Be(0);
        }

        [Test]
        public async Task a_card_discord_couldnt_delete_goes_at_the_next_start()
        {
            var movie = await SentMovie();
            Radarr.QueueIssue(movie.ExternalItemId.Value, "failed", "error", "failedPending", "Unpacking failed");
            await CheckUntilOutOfOptionsAsync();
            var request = Reload(movie.Id);
            request.Progress = DownloadProgress.Downloading;
            RequestStore.Update(request);

            Discord.IsConnected = false;
            await Mocker.Resolve<IAdminCards>().UpdateTroubleAsync(request);
            Reload(movie.Id).TroubleMessageId.Should().NotBeNull();

            Discord.IsConnected = true;
            await Mocker.Resolve<IAdminCards>().CatchUpAsync();
            CardsFor(movie.Id).Should().Be(0);
            Reload(movie.Id).TroubleMessageId.Should().BeNull();
        }

        [Test]
        public async Task cards_earlier_versions_left_behind_are_removed_once()
        {
            var over = await SentMovie();
            var stuck = await SentMovie(Bob, DuneTwo);
            Radarr.QueueIssue(stuck.ExternalItemId.Value, "failed", "error", "failedPending", "Unpacking failed");
            await CheckUntilOutOfOptionsAsync();
            await PendingMovie(Alice, Arrival);
            var kept = Admins.MessageIds.ToList();
            await LeaveBehindAsync(over);

            Start();
            Admins.MessageIds.Should().Equal(kept, "approvals, decided or not, and the card of a request in trouble stay");

            await LeaveBehindAsync(over);
            Start();
            Admins.MessageIds.Should().HaveCount(kept.Count + 1, "only the first start after the update looks for them");
        }

        private void Start() => Mocker.Resolve<AdminCards>().HandleAsync(new DiscordReadyEvent());

        private Task<ulong> LeaveBehindAsync(Request request) =>
            Discord.SendMessageAsync(AdminChannel, Mocker.Resolve<IAdminCards>().CardFor(request));

        private async Task SeasonAsync(int episodes, int withFiles)
        {
            _request = await SentShow(Alice, Severance, 1);
            _series = _request.ExternalItemId.Value;
            Sonarr.Season(_series, 1, episodes, withFiles);
            _episodes = Sonarr.Episodes[_series].Where(e => e.SeasonNumber == 1).Select(e => e.Id).ToArray();
        }

        private void Refuse(int episode, string download) =>
            Sonarr.Queue(_series, episode, download, "warning", "importBlocked", "completed", left: 0, message: MoreEpisodes);

        private InteractionReply TroubleCard(int? requestId = null) =>
            Admins.Messages[Admins.MessageIds.IndexOf(ulong.Parse(Reload(requestId ?? _request.Id).TroubleMessageId))];

        private void NobodyHeardOfTrouble()
        {
            CardsFor(_request.Id).Should().Be(0);
            AuditTrail.Should().NotContain(a => a.Action == "request.progress" && (a.Detail.StartsWith("Stalled") || a.Detail.StartsWith("Failed")));
            Latest(Alice).Content.Should().NotContain("stopped downloading").And.NotContain("failed");
        }
    }

    [TestFixture]
    public class AlbumTroubleFixture : MusicScenario
    {
        private const int StudioAlbums = 0;

        [Test]
        public async Task an_album_out_of_options_is_named_while_the_other_one_goes_on()
        {
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "OK Computer", "Kid A" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);
            var request = LastRequest;
            var artist = request.ExternalItemId.Value;
            var (okComputer, kidA) = (AlbumId(artist, OkComputer), AlbumId(artist, KidA));
            Lidarr.Queue(artist, kidA, "good", left: 900);
            Lidarr.Queue(artist, okComputer, "bad", "error", "downloadFailedPending", "failed", message: "Unpacking failed");

            await Availability.CheckAllAsync();
            Reload(request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            CardsFor(request.Id).Should().Be(0);

            Now = Now.Add(DownloadJudge.ReplaceWithin);
            await Availability.CheckAllAsync();

            CardsFor(request.Id).Should().Be(1);
            State(CardOf(request.Id)).Should().Be($"{DiscordText.FinalDownloadFailed}: OK Computer (1997) (Unpacking failed)");
            LastMessageIn(Alice).Should().Contain("The rest goes on.");

            Lidarr.Queue(artist, okComputer, "another");
            await Availability.CheckAllAsync();

            Reload(request.Id).Progress.Should().Be(DownloadProgress.Downloading);
            CardsFor(request.Id).Should().Be(0);
        }

        private int AlbumId(int artist, string album) => Lidarr.Albums[artist].Single(a => a.ForeignId == album).Id;
    }
}
