using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Test.MediaServers;

namespace Requestarr.Core.Test.Qa.Web
{
    // The settings behind movie and show versions: Plex's Editions toggle, on the dev stack with its plex.tv stand-in saying
    // whether the account has Plex Pass, and a connection for Special editions, on the throwaway Requestarr.
    public partial class QaWebChecksFixture
    {
        private const string DefaultVersion = "Default version";
        private const string EditionsGroup = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup-group\"]')].find(g => g.innerText.trim().startsWith('Editions'))";
        private const string EditionsToggle = $"{EditionsGroup}.querySelector('input[type=checkbox]')";
        private const string EditionsLink = $"{EditionsGroup}.querySelector('a')";
        private const string PurposeGroup = $"{ModalGroups}.find(g => g.innerText.trim().startsWith('What this Radarr is for'))";
        private const string PurposeChoices = "[...document.querySelectorAll('[class*=\"EnhancedSelectInput-options\"] [class*=\"EnhancedSelectInputOption-option\"]')]";
        private const string RadarrChoice = "[...document.querySelectorAll('[class*=\"AddConnectionModal-choice-\"]')].find(c => c.innerText.trim().startsWith('Radarr'))";

        [Test]
        public Task plex_editions() => CheckAsync(nameof(plex_editions), async (browser, check) =>
        {
            await SignInAsync(browser);

            try
            {
                foreach (var theme in Themes)
                {
                    await browser.SetThemeAsync(theme);
                    await SetPlexPassAsync(false);
                    await OpenPlexAsync(browser);
                    await browser.WaitForAsync($"{EditionsToggle}?.disabled === true && !!{EditionsLink}");
                    var link = await browser.EvalAsync<string>($"{EditionsLink}.innerText.trim() + ' -> ' + {EditionsLink}.href");
                    check.Saw($"without Plex Pass ({theme}): Editions can't be ticked; {link}");
                    await check.ShotAsync(browser, $"no-plex-pass-{theme}");
                    link.Should().Be("Get Plex Pass -> https://plex.tv/plex-pass");

                    await SetPlexPassAsync(true);
                    await OpenPlexAsync(browser);
                    await browser.WaitForAsync($"{EditionsToggle}?.disabled === false && !{EditionsLink}");
                    check.Saw($"with Plex Pass ({theme}): Editions can be ticked, and there's no link");
                    await check.ShotAsync(browser, $"plex-pass-{theme}");
                }
            }
            finally
            {
                await SetPlexPassAsync(true);
            }
        });

        private static async Task SetPlexPassAsync(bool active)
        {
            using var answer = await LivePlexSharingFixture.StandIn.PostAsync($"/stand-in/plex-pass?active={JsonSerializer.Serialize(active)}", null);
            answer.EnsureSuccessStatusCode();
        }

        private static async Task OpenPlexAsync(HeadlessBrowser browser)
        {
            await browser.GoAsync(Url + "/settings/connections");
            await browser.WaitForAsync($"!!{CardNamed("Plex")}");
            await OpenCardAsync(browser, "Plex");
        }

        // A second Radarr, as an admin adds one for special cuts: what it can be for, and with Special editions picked, no
        // default version of its own. Nothing is saved.
        private static async Task SpecialEditionsAsync(HeadlessBrowser browser, WebCheck check)
        {
            await OpenConnectionsAsync(browser);
            await browser.RunAsync($"{AddCardIn("Media managers")}.click()");
            await browser.WaitForAsync($"!!{RadarrChoice}");
            await browser.RunAsync($"{RadarrChoice}.click()");
            await browser.WaitForAsync($"{PurposeGroup}?.innerText.includes('Nothing yet')");
            await browser.RunAsync($"{PurposeGroup}.querySelector('[class*=\"EnhancedSelectInput-enhancedSelect\"]').click()");
            await browser.WaitForAsync($"{PurposeChoices}.length > 1");
            var choices = await browser.EvalAsync<string[]>($"{PurposeChoices}.map(o => o.innerText.trim())");
            check.Saw($"what a second Radarr can be for: {string.Join(", ", choices)}");
            choices.Should().Equal("All other movies", "Nothing yet", "Special editions");

            await browser.RunAsync($"{PurposeChoices}.find(o => o.innerText.trim() === 'Special editions').click()");
            await browser.WaitForAsync($"{PurposeGroup}.innerText.includes('Special editions') && !{ModalText}.includes('{DefaultVersion}')");
            check.Saw("with Special editions picked, the window has no Default version");
            await check.ShotAsync(browser, "radarr-special-editions");
            await AnswerAsync(browser, "Cancel", true);
        }
    }
}
