using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Anime
{
    // One Piece is anime in the fake Sonarr (genre "Anime"); Severance is not.
    public abstract class AnimeScenario : RequestMessageScenario
    {
        protected AnimeService Anime => (AnimeService)Mocker.Resolve<IAnimeService>();

        protected BackendInstance SonarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Tv);

        protected ILanguageSwitchRepository LanguageAsks => Mocker.Resolve<ILanguageSwitchRepository>();

        [SetUp]
        public async Task AutoApproveTvForEveryone()
        {
            await SetAccess(Alice, "tv", "auto");
            await SetAccess(Bob, "tv", "auto");
        }

        // The Sonarr's Default language ("dub" or "sub"), and whether sub/dub is used there at all.
        protected void DefaultLanguage(string language, bool enabled = true)
        {
            var repo = Mocker.Resolve<IBackendRepository>();
            var instance = SonarrInstance;
            instance.Config.AnimeLanguage = language;
            instance.Config.AnimeEnabled = enabled;
            repo.Update(instance);
        }

        protected async Task<AnimeTags> SetUp() => (await Anime.EnsureAsync(SonarrInstance)).Tags;

        // All seasons on the anime card: the request gets the instance's default language. Returns the request message.
        protected async Task<ulong> RequestAnime(ulong user, int tvdbId = OnePiece)
        {
            var message = await Ask(user, "tv", $"tvdb:{tvdbId}");
            await ClickOn(user, message, $"req-tv-all:{tvdbId}");
            return message;
        }

        // "Ask to switch to Dub" ("d") or Sub ("s") on the card of a series that's requested or in the library.
        protected async Task<InteractionRun> AskLanguage(ulong user, string language, int tvdbId = OnePiece)
        {
            var message = await Ask(user, "tv", $"tvdb:{tvdbId}");
            return await ClickOn(user, message, $"req-tv-lang:{tvdbId}:{language}");
        }

        // The ask's card in the admin channel: Approve or Deny, as the server owner.
        protected Task<InteractionRun> DecideAsk(string route, int askId) =>
            Harness.SendAsync(FakeInteraction.Button($"{route}:{askId}").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

        protected LanguageSwitch PendingAsk() => LanguageAsks.Pending().Single();

        protected Request RequestFor(int tvdbId = OnePiece) => RequestStore.All().Single(r => r.TvdbId == tvdbId);
    }
}
