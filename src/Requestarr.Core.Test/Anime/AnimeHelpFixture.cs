using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Anime;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;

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
        public async Task admins_get_a_guide_for_switching_and_the_setup_guide_has_the_rest()
        {
            var guide = await Harness.SendAsync(FakeInteraction.Button("help-open:admin:problems/anime:0").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            HelpWalk.Title(guide.LastReply).Should().Be("How to switch an anime's language");
            File.ReadAllText(RepoFiles.Path("docs", "setup-guide.md")).Should().Contain(AnimeDefaults.DubTag).And.Contain(AnimeDefaults.SubTag).And.Contain("different root folders");
        }
    }
}
