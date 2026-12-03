using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Requests
{
    // Albums of a kind outside the server's default kinds (its Lidarr's metadata profile): the request waits for an admin
    // even with automatic access, and on approval Lidarr changes as little as it can. The artist's metadata profile becomes
    // a copy of it with only the kinds asked for added, and only the albums asked for are monitored.
    [TestFixture]
    public class MusicApprovalFixture : MusicScenario
    {
        private const int StudioAlbums = 0;
        private const int BootlegLiveAlbums = 1;
        private const int LiveAlbums = 3;

        private async Task<Request> AskFor(ulong user, params (int Kind, string[] Titles)[] picks)
        {
            var message = await AskArtist(user);
            var confirm = await PickAlbums(user, message, picks);
            await ClickOn(user, message, confirm.Buttons.First().CustomId);
            return LastRequest;
        }

        [Test]
        public async Task a_live_album_waits_for_an_admin_even_with_automatic_access()
        {
            var request = await AskFor(Alice, (StudioAlbums, new[] { "Kid A" }), (LiveAlbums, new[] { "I Might Be Wrong" }));

            request.Status.Should().Be(RequestStatus.Pending);
            request.Albums.Single(a => a.ForeignId == LiveAlbum).Extra.Should().BeTrue();
            Lidarr.ArtistAdds.Should().BeEmpty();
            LastMessageIn(Alice).Should().Contain("Live albums need an admin's approval here.");
            LastAdminMessage.Content.Should().Contain("Live albums need an admin's approval here.");
        }

        [Test]
        public async Task approved_a_new_artist_goes_in_with_its_profile_widened_by_only_that_kind()
        {
            var request = await AskFor(Alice, (StudioAlbums, new[] { "Kid A" }), (LiveAlbums, new[] { "I Might Be Wrong" }));

            await AdminButton($"req-approve:{request.Id}");

            var widened = Lidarr.MetadataProfiles.Single(p => p.Name == "Standard + live");
            widened.SecondaryTypes.Should().BeEquivalentTo(ReleaseKinds.Studio, "Live");
            widened.Statuses.Should().Equal(ReleaseKinds.Official);

            var (artistId, options) = Lidarr.ArtistAdds.Single();
            options.MetadataProfileId.Should().Be(widened.Id);
            Lidarr.Albums[artistId].Where(a => a.Monitored).Select(a => a.ForeignId).Should().BeEquivalentTo(KidA, LiveAlbum);
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
        }

        [Test]
        public async Task a_profile_that_already_lets_the_kind_in_is_used_instead_of_a_new_one()
        {
            Lidarr.MetadataProfiles.Add(new MetadataProfileInfo(3, "Studio and live", new[] { "Album" }, new[] { ReleaseKinds.Studio, "Live" }, new[] { ReleaseKinds.Official }));
            var request = await AskFor(Alice, (LiveAlbums, new[] { "I Might Be Wrong" }));

            await AdminButton($"req-approve:{request.Id}");

            Lidarr.ArtistAdds.Single().Options.MetadataProfileId.Should().Be(3);
            Lidarr.MetadataProfiles.Should().HaveCount(3, "no profile was added");
        }

        // An artist Lidarr has, taking new releases: the bootleg live album needs live and bootlegs let in, which also
        // brings in the official live album. It stays unmonitored; only the bootleg is monitored and searched for.
        [Test]
        public async Task approved_for_an_artist_in_the_library_it_monitors_only_the_album_asked_for()
        {
            const int ArtistInLidarr = 7;
            Lidarr.Catalog.Single().LibraryId = ArtistInLidarr;
            Lidarr.ArtistProfiles[ArtistInLidarr] = Lossless;
            Lidarr.TakesNewReleases.Add(ArtistInLidarr);
            Lidarr.Albums[ArtistInLidarr] = new List<LibraryAlbum>
            {
                new(70, OkComputer, true, 10, 10), new(71, KidA, true, 10, 10), new(72, Amnesiac, true, 10, 10), new(73, InRainbows, true, 10, 10)
            };

            var request = await AskFor(Bob, (BootlegLiveAlbums, new[] { "Live at the Astoria" }));
            request.Status.Should().Be(RequestStatus.Pending);

            await AdminButton($"req-approve:{request.Id}");

            Lidarr.ArtistAdds.Should().BeEmpty();
            Lidarr.Refreshed.Should().Equal(ArtistInLidarr);
            var widened = Lidarr.MetadataProfiles.Single(p => p.Name == "Standard + live and bootlegs");
            Lidarr.ArtistMetadata[ArtistInLidarr].Should().Be(widened.Id);
            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Lossless, "the quality is left as it is");

            var albums = Lidarr.Albums[ArtistInLidarr];
            albums.Single(a => a.ForeignId == LiveAlbum).Monitored.Should().BeFalse("it came in with the wider profile but wasn't asked for");
            albums.Single(a => a.ForeignId == Bootleg).Monitored.Should().BeTrue();
            albums.Where(a => a.Id < 74).Should().OnlyContain(a => a.Monitored, "the artist's own albums are untouched");
        }

        [Test]
        public async Task a_denial_tells_the_member_and_changes_nothing_in_lidarr()
        {
            var request = await AskFor(Alice, (LiveAlbums, new[] { "I Might Be Wrong" }));

            await AdminModal($"req-deny-reason:{request.Id}", RequestRoutes.ReasonField, "live albums aren't kept here");

            Reload(request.Id).Status.Should().Be(RequestStatus.Denied);
            LastMessageIn(Alice).Should().Contain("live albums aren't kept here");
            Lidarr.ArtistAdds.Should().BeEmpty();
            Lidarr.MetadataProfiles.Should().HaveCount(2);
        }
    }
}
