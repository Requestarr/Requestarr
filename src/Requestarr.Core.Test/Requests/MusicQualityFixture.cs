using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Requests
{
    // An artist's quality is per artist. Lidarr has Radiohead on Standard (a lossy cutoff) and Alice's request for all its
    // albums is in. A higher quality from anyone switches the artist at once and replaces its files as better ones are
    // found; a lower one waits for an admin, warning what it costs, and on approval deletes the files and searches again.
    [TestFixture]
    public class MusicQualityFixture : MusicScenario
    {
        private const int ArtistInLidarr = 7;
        private const int Standard = 3;

        private Request _alices;

        [SetUp]
        public async Task ArtistInTheLibrary()
        {
            Lidarr.Catalog.Single().LibraryId = ArtistInLidarr;
            Lidarr.ArtistProfiles[ArtistInLidarr] = Standard;
            Lidarr.Albums[ArtistInLidarr] = new List<LibraryAlbum> { new(70, OkComputer, true, 10, 10), new(71, KidA, true, 10, 10) };

            var message = await AskArtist(Alice);
            await ClickOn(Alice, message, Message(Alice, message).Buttons.Single(b => b.Label == MusicText.AllAlbums).CustomId);
            _alices = LastRequest;
        }

        // Bob opens the artist's card (Alice's request) and picks a quality there: the card as it then stands.
        private async Task<(ulong Message, InteractionReply Card)> PickQuality(ulong user, int quality)
        {
            var message = await AskArtist(user);
            var menu = Message(user, message).SelectMenu;
            var card = (await ChooseOn(user, message, menu.CustomId, quality.ToString())).LastReply;

            return (message, card);
        }

        [Test]
        public async Task a_higher_quality_from_another_member_switches_the_artist_without_approval()
        {
            var (message, card) = await PickQuality(Bob, Lossless);
            card.Content.Should().Contain(MusicText.HigherQuality("Lossless"));

            var run = await ClickOn(Bob, message, card.Buttons.Single(b => b.Label == MusicText.SwitchQualityLabel).CustomId);

            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Lossless);
            Lidarr.Searches.Should().Contain(ArtistInLidarr);
            Lidarr.FilesDeleted.Should().BeEmpty("a higher quality replaces files as better ones are found");
            Reload(_alices.Id).QualityProfileId.Should().Be(Lossless);
            run.Responder.Responses[^1].Reply.Content.Should().Be(MusicText.QualitySwitched("Radiohead", "Lossless", "Lidarr"));
            ChannelFor(Alice).Messages.Select(m => m.Content).Should().Contain(m => m.Contains(MusicText.QualityRaisedNote("Lossless")));
        }

        [Test]
        public async Task a_lower_quality_warns_and_waits_for_an_admin_who_approves_it()
        {
            Lidarr.ArtistProfiles[ArtistInLidarr] = Lossless;
            _alices.QualityProfileId = Lossless;
            RequestStore.Update(_alices);

            var (message, card) = await PickQuality(Bob, Standard);
            card.Content.Should().ContainAll(MusicText.LowerQualityWarnings("Standard"));

            await ClickOn(Bob, message, card.Buttons.Single(b => b.Label == MusicText.AskQualityLabel).CustomId);

            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Lossless, "nothing changes until an admin approves");
            var ask = Mocker.Resolve<IQualitySwitchRepository>().Pending().Single();
            LastAdminMessage.Content.Should().Contain("from Lossless to **Standard**").And.Contain("deleted to free their space");
            Message(Bob, message).Content.Should().Contain(MusicText.QualityAskWaiting("Standard", "bob"));

            await AdminButton($"{MusicRoutes.ApproveQuality}:{ask.Id}");

            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Standard);
            Lidarr.FilesDeleted.Should().Equal(ArtistInLidarr);
            Lidarr.Searches.Should().Contain(ArtistInLidarr);
            Reload(_alices.Id).QualityProfileId.Should().Be(Standard);
            LastMessageIn(Bob).Should().Contain(MusicText.QualityLoweredNotice("Radiohead", "Standard"));
        }

        [Test]
        public async Task a_denied_lower_quality_tells_the_member_and_changes_nothing()
        {
            Lidarr.ArtistProfiles[ArtistInLidarr] = Lossless;
            var (message, card) = await PickQuality(Bob, Standard);
            await ClickOn(Bob, message, card.Buttons.Single(b => b.Label == MusicText.AskQualityLabel).CustomId);
            var ask = Mocker.Resolve<IQualitySwitchRepository>().Pending().Single();

            await AdminButton($"{MusicRoutes.DenyQuality}:{ask.Id}");

            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Lossless);
            Lidarr.FilesDeleted.Should().BeEmpty();
            LastMessageIn(Bob).Should().Contain(MusicText.QualityAskDeniedNotice("Radiohead", "Standard"));
        }

        [Test]
        public async Task an_admins_switch_on_a_waiting_request_goes_by_the_artist_lidarr_has()
        {
            // The request waits (nothing sent, so it has no library ID) and says Standard; Lidarr's artist is on Lossless.
            Lidarr.ArtistProfiles[ArtistInLidarr] = Lossless;
            _alices.Status = RequestStatus.Pending;
            _alices.ExternalItemId = null;
            _alices.QualityProfileId = Standard;
            RequestStore.Update(_alices);

            var result = await Mocker.Resolve<IQualitySwitchService>().AdminSwitchAsync(_alices.Id, Standard, Requestarr.Core.Audit.Actor.System, "admin");

            result.Success.Should().BeTrue(result.Message);
            Lidarr.ArtistProfiles[ArtistInLidarr].Should().Be(Standard, "the artist's own profile is switched, not only the request's");
            Lidarr.FilesDeleted.Should().Equal(ArtistInLidarr);
            (await Mocker.Resolve<IQualitySwitchService>().QualitiesForAsync(_alices.Id)).Current.Should().Be(Standard);
        }

        [Test]
        public void lidarr_ranks_by_cutoff_then_by_the_best_quality_allowed()
        {
            var lossy = new QualityRank(3, "Standard", 10, 25);

            MusicQuality.Compare(lossy, new QualityRank(2, "Lossless", 30, 30)).Should().Be(QualityChange.Higher);
            MusicQuality.Compare(lossy, new QualityRank(4, "Standard plus", 10, 30)).Should().Be(QualityChange.Higher, "equal cutoffs rank by the best quality allowed");
            MusicQuality.Compare(lossy, new QualityRank(5, "Also standard", 10, 25)).Should().Be(QualityChange.Same);
            MusicQuality.Compare(lossy, new QualityRank(1, "Any", 0, 30)).Should().Be(QualityChange.Lower);
        }
    }
}
