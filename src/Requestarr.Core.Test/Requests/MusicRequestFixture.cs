using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Discord;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Requests
{
    // Requesting music: /request music finds artists through Lidarr, the artist's card offers All albums or Choose albums
    // with a quality to pick, and the album picker lists the artist's albums a kind at a time. What was asked for goes to
    // Lidarr, and the request is there once its albums are.
    [TestFixture]
    public class MusicRequestFixture : MusicScenario
    {
        // Lidarr's kinds menu, by position: the default kinds first, then the rest.
        private const int StudioAlbums = 0;
        private const int LiveAlbums = 3;

        [Test]
        public async Task the_artist_card_offers_all_albums_choose_albums_and_its_quality()
        {
            var card = Message(Alice, await AskArtist(Alice));

            card.Content.Should().Contain("🎵 **Music request**").And.Contain(MusicText.PerArtist);
            card.Embeds.Single().Url.Should().Be($"https://musicbrainz.org/artist/{ArtistId}");
            card.Buttons.Select(b => b.Label).Should().Contain(new[] { MusicText.AllAlbums, MusicText.ChooseAlbumsLabel });
            card.SelectMenu.Options.Select(o => o.Label).Should().Equal("Any", "Lossless", "Standard");
            card.SelectMenu.Options.Single(o => o.Default).Label.Should().Be("Lossless", "the Lidarr's own quality profile is preselected");
        }

        [Test]
        public async Task all_albums_adds_the_artist_with_every_album_and_new_releases()
        {
            var message = await AskArtist(Alice);
            await ClickOn(Alice, message, Message(Alice, message).Buttons.Single(b => b.Label == MusicText.AllAlbums).CustomId);

            var (_, options) = Lidarr.ArtistAdds.Single();
            options.AllAlbums.Should().BeTrue();
            options.QualityProfileId.Should().Be(Lossless);
            options.MetadataProfileId.Should().Be(Lidarr.MetadataProfiles[0].Id, "the server's default kinds");
            options.RootFolder.Should().Be("/data/music");

            var request = LastRequest;
            request.Status.Should().Be(RequestStatus.Approved, "music access is automatic here");
            request.ArtistKey.Should().Be(Artist);
            request.AllSeasons.Should().BeTrue();
            LastMessageIn(Alice).Should().Contain("**Albums:** All albums, including new releases");
        }

        [Test]
        public async Task the_picker_lists_studio_albums_first_and_keeps_picks_across_kinds()
        {
            var message = await AskArtist(Alice);
            var card = Message(Alice, message);
            var picker = (await ClickOn(Alice, message, card.Buttons.Single(b => b.Label == MusicText.ChooseAlbumsLabel).CustomId)).LastReply;

            picker.SelectMenu.Options.Select(o => o.Label).Should().Equal("Studio albums (4)", "Bootleg live albums (1)", "EPs (1)", "Live albums (1)");
            picker.SelectMenu.Options[LiveAlbums].Description.Should().Be(MusicText.KindHint(true));
            picker.MoreMenus.Single().Options.Select(o => o.Label).Should().Equal("OK Computer", "Kid A", "Amnesiac", "In Rainbows");
            (await ClickOn(Alice, message, picker.Buttons.Single(b => b.Label == DiscordText.BackLabel).CustomId)).LastReply.Buttons
                .Should().Contain(b => b.Label == MusicText.ChooseAlbumsLabel, "Back returns to the artist's card");

            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "OK Computer" }), (LiveAlbums, new[] { "I Might Be Wrong" }));

            confirm.Content.Should().Contain("You chose **OK Computer (1997) and I Might Be Wrong (2001)**").And.Contain(MusicText.QualityLine("Lossless"));
        }

        [Test]
        public async Task chosen_albums_go_to_lidarr_with_the_chosen_quality()
        {
            var message = await AskArtist(Alice);
            await ChooseOn(Alice, message, $"{MusicRoutes.Quality}:{Artist}", Any.ToString());
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "OK Computer", "Kid A" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);

            var (_, options) = Lidarr.ArtistAdds.Single();
            options.AllAlbums.Should().BeFalse();
            options.Albums.Should().BeEquivalentTo(OkComputer, KidA);
            options.QualityProfileId.Should().Be(Any);

            var request = LastRequest;
            request.Seasons.Should().BeEquivalentTo(new[] { AlbumKey(OkComputer), AlbumKey(KidA) });
            request.Albums.Select(a => a.Kind).Should().AllBe("studio album");
            request.QualityProfileId.Should().Be(Any);
            Lidarr.Albums[request.ExternalItemId.Value].Where(a => a.Monitored).Select(a => a.ForeignId).Should().BeEquivalentTo(OkComputer, KidA);
        }

        // An artist added to Lidarr outside Requestarr: a request for more of its albums monitors them there.
        [Test]
        public async Task an_artist_in_the_library_gets_the_albums_monitored_and_keeps_its_quality()
        {
            const int ArtistInLidarr = 7;
            Lidarr.Catalog.Single().LibraryId = ArtistInLidarr;
            Lidarr.ArtistProfiles[ArtistInLidarr] = Any;
            Lidarr.Albums[ArtistInLidarr] = new() { new(70, OkComputer, true, 10, 10), new(71, KidA, false, 0, 10) };

            var message = await AskArtist(Bob);
            var card = Message(Bob, message);
            card.Content.Should().Contain(MusicText.InLibrary);
            card.SelectMenu.Options.Single(o => o.Default).Label.Should().Be(MusicText.QualityOption("Any", true), "the artist's own quality is preselected");

            var confirm = await PickAlbums(Bob, message, (StudioAlbums, new[] { "Kid A" }));
            await ClickOn(Bob, message, confirm.Buttons.First().CustomId);

            Lidarr.ArtistAdds.Should().BeEmpty("the artist is there already");
            Lidarr.AlbumMonitors.Single().AlbumIds.Should().Equal(71);
            LastRequest.ExternalItemId.Should().Be(ArtistInLidarr);
            LastRequest.QualityProfileId.Should().Be(Any);
        }

        // The artist may have other albums someone wants: searching again and cancelling touch only the albums asked for.
        [Test]
        public async Task search_again_and_cancel_touch_only_the_albums_asked_for()
        {
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "Kid A" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);
            var request = LastRequest;
            var artistId = request.ExternalItemId.Value;
            var kidA = Lidarr.Albums[artistId].Single(a => a.ForeignId == KidA).Id;
            var requests = Mocker.Resolve<IRequestService>();

            (await requests.SearchAgainAsync(request.Id, Actor.System)).Success.Should().BeTrue();
            Lidarr.AlbumSearches.Single().Should().Equal(kidA);

            Lidarr.Albums[artistId] = Lidarr.Albums[artistId].Select(a => a with { Monitored = true }).ToList();
            (await requests.AdminCancelAsync(request.Id, "no", Actor.System, "admin")).Success.Should().BeTrue();
            Lidarr.Albums[artistId].Where(a => !a.Monitored).Select(a => a.Id).Should().Equal(kidA);
        }

        [Test]
        public async Task the_request_is_ready_once_its_albums_are_imported()
        {
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "OK Computer", "Kid A" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);
            var request = LastRequest;

            Lidarr.AlbumImported(request.ExternalItemId.Value, OkComputer);
            (await ArtistWebhook("Download", request)).Should().Be(WebhookOutcome.Accepted);
            Reload(request.Id).AvailableSeasons.Should().Equal(AlbumKey(OkComputer));
            LastMessageIn(Alice).Should().Contain("Available now: **OK Computer (1997)**");

            Lidarr.AlbumImported(request.ExternalItemId.Value, KidA);
            await ArtistWebhook("Download", request);
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
            LastMessageIn(Alice).Should().Contain("ready to listen to: OK Computer (1997) and Kid A (2000)");
        }

        [Test]
        public async Task picks_made_in_a_list_that_changed_are_picked_again()
        {
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "OK Computer" }));
            Lidarr.Discographies[ArtistId].Add(new Requestarr.Core.Music.MusicAlbum("f0f0", "A Moon Shaped Pool", null, "Album", System.Array.Empty<string>(), new[] { "Official" }));
            Mocker.Resolve<Requestarr.Core.Music.IMusicCatalog>().Should().BeOfType<Requestarr.Core.Music.MusicCatalog>();
            ((Requestarr.Core.Music.MusicCatalog)Mocker.Resolve<Requestarr.Core.Music.IMusicCatalog>()).Clock = () => System.DateTime.UtcNow.AddHours(1);

            var reply = (await ClickOn(Alice, message, confirm.Buttons.First().CustomId)).LastReply;

            reply.Content.Should().Contain(MusicText.ListChanged);
            RequestStore.All().Should().BeEmpty();
        }

        [Test]
        public async Task the_admin_feed_and_approval_card_name_the_albums()
        {
            await SetAccess(Alice, "music", "approval");
            var message = await AskArtist(Alice);
            var confirm = await PickAlbums(Alice, message, (StudioAlbums, new[] { "In Rainbows" }));
            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);

            LastRequest.Status.Should().Be(RequestStatus.Pending);
            LastAdminMessage.Content.Should().Contain("**Albums:** In Rainbows (2007)");
            State(CardOf(LastRequest.Id)).Should().NotBeNullOrEmpty();
            CardOf(LastRequest.Id).Embeds[0].Description.Should().Contain("🎵 Music");

            await AdminButton($"req-approve:{LastRequest.Id}");
            Lidarr.ArtistAdds.Single().Options.Albums.Should().Equal(InRainbows);
        }
    }
}
