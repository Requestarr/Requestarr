using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Test.Discord.Harness
{
    // A Lidarr connected beside the Radarrs and the Sonarr, with one artist: four studio albums, a live album, a bootleg and
    // an EP. Its default kinds are Lidarr's Standard (studio albums) and its quality profile is Lossless.
    public abstract class MusicScenario : FeedScenario
    {
        public const string ArtistId = "a74b1b7f-71a5-4011-9441-d0b5e4122711";
        public const string OkComputer = "b1392450-e666-3926-a536-22c65f834433";
        public const string KidA = "51dd2f7f-b1d8-3dd2-8e33-6c3ef2b6d2f6";
        public const string Amnesiac = "c1f7c4a0-4d5d-3ae4-9b0e-1fbd4b9f7a3a";
        public const string InRainbows = "6e335887-60ba-38f0-95af-fae7774336bf";
        public const string LiveAlbum = "8a1c2e70-8a4b-3c69-8a5b-1fdfa3bfbe4e";
        public const string Bootleg = "e7c2b8a5-0b9d-4f1c-a1f4-5b0f0c2b2f3d";
        public const string AnEp = "0e5a8d3a-5b7c-3d4c-9d1e-2f4b6a8c0e1f";

        protected const int Lossless = 2;
        protected const int Any = 1;

        protected override void UseBackends()
        {
            base.UseBackends();
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Radarr", Url = "http://radarr-test:7878", ApiKey = "k", DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/media", Default = true },
                    new() { Name = "Radarr 4K", Url = "http://radarr-4k:7878", ApiKey = "k", DefaultAccess = "approval", QualityProfile = "Any", RootFolder = "/data/media" }
                },
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr", Url = "http://sonarr-test:8989", ApiKey = "k", DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/media", SeriesType = "anime" }
                },
                Lidarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Lidarr", Url = "http://lidarr-test:8686", ApiKey = "k", DefaultAccess = "auto", QualityProfile = "Lossless", RootFolder = "/data/music" }
                }
            });

            Lidarr.Catalog.Add(new MediaLookupResult { Title = "Radiohead", MusicBrainzId = ArtistId, TitleSlug = ArtistId, Genres = new List<string> { "Rock" }, Status = "continuing" });
            Lidarr.Discographies[ArtistId] = new List<MusicAlbum>
            {
                Album(KidA, "Kid A", 2000),
                Album(OkComputer, "OK Computer", 1997),
                Album(Amnesiac, "Amnesiac", 2001),
                Album(InRainbows, "In Rainbows", 2007),
                Album(LiveAlbum, "I Might Be Wrong", 2001, secondary: "Live"),
                Album(Bootleg, "Live at the Astoria", 1994, secondary: "Live", status: "Bootleg"),
                Album(AnEp, "My Iron Lung", 1994, primary: "EP")
            };
        }

        private static MusicAlbum Album(string id, string title, int year, string primary = "Album", string secondary = null, string status = "Official") =>
            new(id, title, new DateTime(year, 6, 1, 0, 0, 0, DateTimeKind.Utc), primary, secondary == null ? Array.Empty<string>() : new[] { secondary }, new[] { status });

        protected int Artist => Mocker.Resolve<IMusicKeyService>().KeyFor(ArtistId);

        protected int AlbumKey(string albumId) => Mocker.Resolve<IMusicKeyService>().KeyFor(albumId);

        // The artist's card after /request music radiohead (one match goes straight to it); returns its message.
        protected Task<ulong> AskArtist(ulong user) => Ask(user, "music", "radiohead");

        // Choose albums on the card, the albums picked from each kind (the kinds menu's position, then album titles), then
        // Continue: the confirmation.
        protected async Task<InteractionReply> PickAlbums(ulong user, ulong message, params (int Kind, string[] Titles)[] picks)
        {
            var card = Message(user, message);
            var picker = (await ClickOn(user, message, card.Buttons.Single(b => b.Label == MusicText.ChooseAlbumsLabel).CustomId)).LastReply;

            foreach (var (kind, titles) in picks)
            {
                picker = (await ChooseOn(user, message, picker.SelectMenu.CustomId, kind.ToString())).LastReply;
                var albums = picker.MoreMenus.Single();
                var values = albums.Options.Where(o => titles.Contains(o.Label)).Select(o => o.Value).ToArray();
                picker = (await ChooseOn(user, message, albums.CustomId, values)).LastReply;
            }

            return (await ClickOn(user, message, picker.Buttons.Single(b => b.Label == DiscordText.ContinueLabel).CustomId)).LastReply;
        }

        protected Task<WebhookOutcome> ArtistWebhook(string eventType, Request request) =>
            Availability.HandleWebhookAsync(request.BackendId.Value, Token(request.BackendId.Value), eventType, null, null, ArtistId);
    }
}
