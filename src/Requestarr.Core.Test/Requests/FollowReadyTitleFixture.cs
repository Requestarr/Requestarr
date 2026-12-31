using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Removals;

namespace Requestarr.Core.Test.Requests
{
    // Follow pressed on a title that's ready: each new episode, in any season, and its removal are told once.
    // Upgrades and replacements are in their own fixtures.
    [TestFixture]
    public class FollowReadyTitleFixture : RemovalScenario
    {
        private const string OneNew = "A new episode is ready to watch.";

        private int Told(ulong user) => ChannelFor(user).Messages.Count;

        // Season 1, ready, and Bob following it.
        private async Task<(Request Request, int Series)> FollowedShow()
        {
            var request = await DownloadedShow(Alice, 1);
            await Follow(Bob, request.Id);

            return (request, request.ExternalItemId.Value);
        }

        // Season 2 on its way: an entry in the queue for each episode that isn't here yet.
        private void SeasonTwo(int series, int aired, int here, string trackedStatus = "ok")
        {
            Sonarr.Season(series, 2, aired, here);
            Sonarr.Queues[series] = Sonarr.Episodes[series].Where(e => e.SeasonNumber == 2 && !e.HasFile)
                .Select(e => new QueueEntry(2, "Release", "downloading", trackedStatus, "importing", 1000, 0, null) { EpisodeId = e.Id }).ToList();
        }

        [Test]
        public async Task a_ready_movie_can_be_followed_and_left_again()
        {
            var request = await DownloadedMovie();

            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.FeedFollowing("Dune (2021)"));
            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.FeedNotFollowing("Dune (2021)"));
            (await Follow(Alice, request.Id)).LastReply.Content.Should().Be(DiscordText.FeedOwnRequest("Dune (2021)"));
        }

        [Test]
        public async Task a_new_episode_is_told_once_and_only_to_followers()
        {
            var (_, series) = await FollowedShow();
            var (alices, bobs) = (Told(Alice), Told(Bob));

            Sonarr.Season(series, 1, aired: 4, withFiles: 3);
            await Availability.CheckAllAsync();
            Told(Bob).Should().Be(bobs, "it has aired but isn't here yet");

            Sonarr.Season(series, 1, aired: 4, withFiles: 4);
            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            Told(Bob).Should().Be(bobs + 1);
            Latest(Bob).Content.Should().Contain(OneNew).And.NotContain("alice");
            Told(Alice).Should().Be(alices, "whoever asked hears what they always did");
        }

        [Test]
        public async Task a_season_after_the_one_on_the_card_is_told_too()
        {
            var (request, series) = await FollowedShow();
            var bobs = Told(Bob);

            Sonarr.Season(series, 2, aired: 2, withFiles: 2);
            await Webhook("Download", request);
            await Availability.CheckAllAsync();

            Told(Bob).Should().Be(bobs + 1);
            Latest(Bob).Content.Should().Contain(DiscordText.NewEpisodes(2));
        }

        [Test]
        public async Task a_season_that_comes_in_piece_by_piece_is_one_message()
        {
            var (request, series) = await FollowedShow();
            var bobs = Told(Bob);

            foreach (var here in new[] { 1, 2, 3 })
            {
                SeasonTwo(series, aired: 4, here);
                await Webhook("Download", request);
            }

            Told(Bob).Should().Be(bobs, "the rest is still coming in");

            SeasonTwo(series, aired: 4, here: 4);
            await Webhook("Download", request);

            Told(Bob).Should().Be(bobs + 1);
            Latest(Bob).Content.Should().Contain(DiscordText.NewEpisodes(4));
        }

        [Test]
        public async Task what_is_here_is_told_when_the_rest_is_stuck_or_takes_too_long()
        {
            var (request, series) = await FollowedShow();
            var bobs = Told(Bob);

            SeasonTwo(series, aired: 4, here: 1, trackedStatus: "warning");
            await Webhook("Download", request);
            Told(Bob).Should().Be(bobs + 1, "a download that needs a person holds nothing back");

            SeasonTwo(series, aired: 4, here: 2);
            var told = ChannelFor(Bob).MessageIds[^1];
            await Webhook("Download", request);
            ChannelFor(Bob).MessageIds[^1].Should().Be(told, "the rest is on its way again");

            Now += RequestService.SeasonWait;
            await Webhook("Download", request);
            ChannelFor(Bob).MessageIds[^1].Should().NotBe(told);
        }

        [Test]
        public async Task an_episode_whose_file_is_replaced_isnt_a_new_one()
        {
            var (_, series) = await FollowedShow();
            var bobs = Told(Bob);

            Sonarr.Season(series, 1, aired: 3, withFiles: 2);
            await Availability.CheckAllAsync();
            Sonarr.Season(series, 1, aired: 3, withFiles: 3);
            await Availability.CheckAllAsync();

            Told(Bob).Should().Be(bobs);
        }

        [Test]
        public async Task a_show_from_before_the_update_starts_with_what_it_has()
        {
            var (request, series) = await FollowedShow();
            var before = Reload(request.Id);
            before.EpisodesSeen = null;
            RequestStore.SetFields(before, r => r.EpisodesSeen);
            var bobs = Told(Bob);

            Sonarr.Season(series, 2, aired: 2, withFiles: 1);
            await Availability.CheckAllAsync();
            Told(Bob).Should().Be(bobs, "it was here before the first look");

            Sonarr.Season(series, 2, aired: 2, withFiles: 2);
            await Availability.CheckAllAsync();
            Told(Bob).Should().Be(bobs + 1);
        }

        [Test]
        public async Task seasons_added_to_a_ready_show_lose_no_news()
        {
            var (request, series) = await FollowedShow();
            await Mocker.Resolve<IRequestService>().AddSeasonsAsync(request.Id, UserFor(Alice), false, Actor.System, new SeasonChoice(false, new[] { 2 }, false));
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);

            await Mocker.Resolve<IRequestService>().TellFollowersAsync(request.BackendId.Value, series, UserFor(Alice).Id, "A better copy is in.");
            Latest(Bob).Content.Should().Be($"<@{Bob}> A better copy is in.");

            Sonarr.Season(series, 2, aired: 2, withFiles: 2);
            Sonarr.Season(series, 3, aired: 1, withFiles: 1);
            await Availability.CheckAllAsync();
            Latest(Bob).Content.Should().Contain("ready to watch: seasons 1–2");

            await Availability.CheckAllAsync();
            Latest(Bob).Content.Should().Contain(OneNew, "season 3 wasn't asked for, so the first message didn't cover it");
        }

        [Test]
        public async Task a_show_an_admin_marks_available_doesnt_tell_of_the_same_episodes_again()
        {
            var (request, series) = await FollowedShow();
            await Mocker.Resolve<IRequestService>().AddSeasonsAsync(request.Id, UserFor(Alice), false, Actor.System, new SeasonChoice(false, new[] { 2 }, false));
            Sonarr.Season(series, 2, aired: 4, withFiles: 2);
            await Mocker.Resolve<IRequestService>().MarkAvailableAsync(request.Id, Actor.System, null);
            var told = ChannelFor(Bob).MessageIds[^1];

            await Availability.CheckAllAsync();

            ChannelFor(Bob).MessageIds[^1].Should().Be(told);
        }

        [Test]
        public async Task someone_who_follows_two_versions_of_a_show_hears_each_thing_once()
        {
            var (request, series) = await FollowedShow();
            var other = Reload(request.Id);
            other.Id = 0;
            other.FeedMessageId = "999";
            other = RequestStore.Insert(other);
            await Follow(Bob, other.Id);
            var bobs = Told(Bob);

            Sonarr.Season(series, 2, aired: 1, withFiles: 1);
            await Availability.CheckAllAsync();
            Told(Bob).Should().Be(bobs + 1);

            await AdminStart(request, force: true);
            Reload(other.Id).Status.Should().Be(RequestStatus.Removed);
            MessagesOf(Bob, DiscordText.FinalRemoved).Should().ContainSingle();
        }

        [Test]
        public async Task a_slow_save_of_the_request_doesnt_bring_old_news_back()
        {
            var (request, series) = await FollowedShow();
            var early = Reload(request.Id);
            Sonarr.Season(series, 2, aired: 1, withFiles: 1);
            await Availability.CheckAllAsync();
            var told = ChannelFor(Bob).MessageIds[^1];

            RequestStore.Update(early);
            await Availability.CheckAllAsync();

            ChannelFor(Bob).MessageIds[^1].Should().Be(told);
        }

        [Test]
        public async Task a_follower_who_got_the_vote_hears_of_the_removal_from_it_alone()
        {
            var request = await DownloadedMovie();
            await Follow(Bob, request.Id);
            await UserStartVote(Alice, request.Id);

            await Tick(TimeSpan.FromDays(7));

            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            MessagesOf(Bob, "Removed").Should().ContainSingle().Which.Content.Should().Contain("nobody asked to keep it");
        }

        [Test]
        public async Task a_follower_who_got_the_vote_and_has_a_message_about_the_title_is_mentioned_once()
        {
            var (request, series) = await FollowedShow();
            Sonarr.Season(series, 1, aired: 4, withFiles: 4);
            await Availability.CheckAllAsync();
            var message = ChannelFor(Bob).MessageIds[^1];
            await UserStartVote(Alice, request.Id);

            await Tick(TimeSpan.FromDays(7));

            ChannelFor(Bob).Edited.Should().Contain(message, "it shows the title is gone, with no ping");
            Message(Bob, message).Content.Should().Contain(DiscordText.FinalRemoved);
            Latest(Bob).Content.Should().Contain("nobody asked to keep it");
        }

        [Test]
        public async Task a_follower_hears_of_a_removal_that_had_no_vote()
        {
            var request = await DownloadedMovie();
            await Follow(Bob, request.Id);
            var bobs = Told(Bob);

            await AdminStart(request, force: true);

            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            Told(Bob).Should().Be(bobs + 1);
            Latest(Bob).Content.Should().Contain(DiscordText.FinalRemoved);
        }
    }

    [TestFixture]
    public class FollowReadyMusicFixture : MusicScenario
    {
        [Test]
        public async Task a_ready_album_keeps_follow_and_can_be_followed()
        {
            await AddMusicAccess(Bob);
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (0, new[] { "Kid A" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);
            var request = RequestStore.All().Single();
            await Mocker.Resolve<IRequestService>().ApplyProgressAsync(request, new Core.Availability.ProgressSnapshot(true, request.Seasons, DownloadProgress.Imported, null, null));

            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
            ButtonIds(FeedCardOf(request.Id)).Should().Equal($"feed-follow:{request.Id}");
            (await Follow(Bob, request.Id)).LastReply.Content.Should().StartWith("You're following Radiohead");
            (await Follow(Bob, request.Id)).LastReply.Content.Should().StartWith("You stopped following Radiohead");
        }

        private Task AddMusicAccess(ulong user) => SetAccess(user, "music", "approval");
    }
}
