using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Anime;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Anime
{
    // Help explains sub or dub: users with TV access get how the language is chosen, admins how it's set up and ranked.
    [TestFixture]
    public class AnimeHelpFixture : AnimeScenario
    {
        [Test]
        public async Task users_with_tv_get_the_anime_guides()
        {
            HelpWalk.Title((await Click(Alice, "help-open:user:ask/anime:0")).LastReply).Should().Be("Anime");
            HelpWalk.Text((await Click(Alice, "help-open:user:ask/anime/switch:0")).LastReply).Should().Contain("**Ask to switch to Dub**").And.Contain("an admin decides");

            await SetAccess(Alice, "tv", "off");
            HelpWalk.Title((await Click(Alice, "help-open:user:ask/anime:0")).LastReply).Should().NotBe("Anime");
        }

        [Test]
        public async Task admins_get_the_anime_setup_and_default_language_topic()
        {
            var topic = await Harness.SendAsync(FakeInteraction.SelectMenu("help:admin", "anime").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            topic.LastReply.Content.Should().StartWith("**Anime, sub/dub and the default language**")
                .And.Contain(AnimeDefaults.DubTag).And.Contain(AnimeDefaults.SubProfile)
                .And.Contain("anime.language").And.Contain("approve or deny").And.Contain("different root folders");
            HelpCatalog.AdminTopics.Select(t => t.Key).Should().Contain("anime");
        }
    }
}
