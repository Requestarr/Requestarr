using System;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Qa.Web
{
    // Bazarr's window under Connections, Subtitles, on the throwaway Requestarr, with a throwaway Bazarr beside the dev stack
    // (docker/test-bazarr.py).
    public partial class QaWebChecksFixture
    {
        private const int DesktopWidth = 1366;
        private const string BazarrScript = "test-bazarr.py";
        private const string TypeGroup = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup-group\"]')].find(g => g.innerText.trim().startsWith('Default type'))";
        private const string TypesHelp = "document.querySelector('[class*=\"Popover\"]')";
        private const string BazarrTile = "[...document.querySelectorAll('[class*=\"AddConnectionModal-choice-\"]')].find(c => c.innerText.trim().startsWith('Bazarr'))";

        // Added as an admin adds it: what it starts on, what the info icon shows, a wrong key's Test, then the right one's,
        // Save, and its card, at desktop and phone width.
        private static async Task BazarrAsync(HeadlessBrowser browser, WebCheck check)
        {
            var bazarr = JObject.Parse(LiveStackScript.Run(BazarrScript, "up"));

            try
            {
                await OpenConnectionsAsync(browser);
                await browser.WaitForAsync("[...document.querySelectorAll('fieldset')].some(f => f.querySelector('legend')?.innerText.trim() === 'Subtitles' && f.querySelector('[class*=\"ConnectionCard-addConnection\"]'))");
                await browser.RunAsync($"{AddCardIn("Subtitles")}.click()");
                await browser.WaitForAsync($"!!{BazarrTile}");
                await browser.RunAsync($"{BazarrTile}.click()");
                await browser.WaitForAsync($"!!{ModalInput("url")} && {TypeGroup}?.innerText.includes('Full')");
                var starts = await browser.EvalAsync<string[]>($"{ModalGroups}.map(g => g.innerText.replace(/\\s+/g, ' ').trim())");
                check.Saw($"a new Bazarr's window: {string.Join(" | ", starts)}");
                starts.Should().Contain("Default language English").And.Contain("Default type Full");

                await TypeAsync(browser, ModalInput("url"), (string)bazarr["network"]);
                await TypeAsync(browser, ModalInput("apiKey"), "wrong");
                await browser.RunAsync($"{ModalInput("apiKey")}.style.webkitTextSecurity = 'disc'");
                await AnswerAsync(browser, "Test", true);
                await browser.WaitForAsync($"{ModalText}.includes('The API key was refused.')");
                check.Saw("Test with a wrong key: The API key was refused.");

                await TypeAsync(browser, ModalInput("apiKey"), (string)bazarr["key"]);
                await BazarrWindowShotsAsync(browser, check);
                await AnswerAsync(browser, "Save", true);
                await browser.WaitForAsync($"!!{CardNamed("Bazarr")} && !document.querySelector('[class*=\"ModalFooter-modalFooter\"]')", TimeSpan.FromMinutes(1));
                await browser.RunAsync($"{CardNamed("Bazarr")}.scrollIntoView({{ block: 'center' }})");
                check.Saw($"saved: its card says {await browser.EvalAsync<string>($"{CardNamed("Bazarr")}.innerText.replace(/\\s+/g, ' ').trim()")}");
                await check.ShotAsync(browser, "bazarr-card");
            }
            finally
            {
                await browser.SetWidthAsync(DesktopWidth);
                LiveStackScript.Run(BazarrScript, "down");
            }
        }

        private static async Task BazarrWindowShotsAsync(HeadlessBrowser browser, WebCheck check)
        {
            foreach (var (width, name) in new[] { (DesktopWidth, "desktop"), (PhoneWidth, "phone") })
            {
                await browser.SetWidthAsync(width);

                foreach (var theme in Themes)
                {
                    await browser.SetThemeAsync(theme);
                    await browser.RunAsync($"{TypeGroup}.scrollIntoView({{ block: 'center' }})");
                    await browser.HoverAsync($"{TypeGroup}.querySelector('label svg')");
                    await browser.WaitForAsync($"!!{TypesHelp}");
                    await check.ShotAsync(browser, $"bazarr-window-{name}-{theme}");
                }

                var help = await browser.EvalAsync<string>($"{TypesHelp}.innerText");
                check.Saw($"the info icon beside Default type ({name}): {help.Replace("\n", " | ")}");
                help.Should().Contain("Full: all spoken words").And.Contain("SDH: spoken words and sounds").And.Contain("Forced: foreign language parts only");
            }
        }

        private static string ModalInput(string name) => $"document.querySelector('[class*=\"ModalBody\"] input[name=\"{name}\"]')";
    }
}
