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

        // Added as an admin adds it: what it starts on and what the info icon shows, at desktop and phone width in both
        // themes, a wrong key's Test, then Save with the right one, and its card.
        private static async Task BazarrAsync(HeadlessBrowser browser, WebCheck check)
        {
            var bazarr = JObject.Parse(LiveStackScript.Run(BazarrScript, "up"));

            try
            {
                foreach (var (width, name) in new[] { (PhoneWidth, "phone"), (DesktopWidth, "desktop") })
                {
                    await browser.SetWidthAsync(width);

                    foreach (var theme in Themes)
                    {
                        await browser.SetThemeAsync(theme);
                        await OpenNewBazarrAsync(browser);
                        await TypesHelpAsync(browser, check, $"{name}-{theme}");
                    }
                }

                await SaveBazarrAsync(browser, check, (string)bazarr["network"], (string)bazarr["key"]);
            }
            finally
            {
                await browser.SetWidthAsync(DesktopWidth);
                LiveStackScript.Run(BazarrScript, "down");
            }
        }

        private static async Task OpenNewBazarrAsync(HeadlessBrowser browser)
        {
            await OpenConnectionsAsync(browser);
            await browser.WaitForAsync("[...document.querySelectorAll('fieldset')].some(f => f.querySelector('legend')?.innerText.trim() === 'Subtitles' && f.querySelector('[class*=\"ConnectionCard-addConnection\"]'))");
            await browser.RunAsync($"{AddCardIn("Subtitles")}.click()");
            await browser.WaitForAsync($"!!{BazarrTile}");
            await browser.RunAsync($"{BazarrTile}.click()");
            await browser.WaitForAsync($"!!{ModalInput("url")} && {TypeGroup}?.innerText.includes('Full')");
        }

        private static async Task TypesHelpAsync(HeadlessBrowser browser, WebCheck check, string where)
        {
            var starts = await browser.EvalAsync<string[]>($"{ModalGroups}.map(g => g.innerText.replace(/\\s+/g, ' ').trim())");
            starts.Should().Equal("Name", "Address", "API key", "Default language English", "Default type Full");

            await browser.HoverAsync($"{TypeGroup}.querySelector('label svg')");
            await browser.WaitForAsync($"!!{TypesHelp}");
            var help = await browser.EvalAsync<string>($"{TypesHelp}.innerText");
            check.Saw($"a new Bazarr's window ({where}): {string.Join(" | ", starts)}; the info icon: {help.Replace("\n", " | ")}");
            await check.ShotAsync(browser, $"bazarr-window-{where}");
            help.Should().Contain("Full: all spoken words").And.Contain("SDH: spoken words and sounds").And.Contain("Forced: foreign language parts only");
        }

        // The key is shown as dots in the screenshots.
        private static async Task SaveBazarrAsync(HeadlessBrowser browser, WebCheck check, string address, string key)
        {
            await TypeAsync(browser, ModalInput("url"), address);
            await TypeAsync(browser, ModalInput("apiKey"), "wrong");
            await browser.RunAsync($"{ModalInput("apiKey")}.style.webkitTextSecurity = 'disc'");
            await AnswerAsync(browser, "Test", true);
            await browser.WaitForAsync($"{ModalText}.includes('The API key was refused.')");
            check.Saw("Test with a wrong key: The API key was refused.");

            await TypeAsync(browser, ModalInput("apiKey"), key);
            await AnswerAsync(browser, "Save", true);
            await browser.WaitForAsync($"!!{CardNamed("Bazarr")} && !document.querySelector('[class*=\"ModalFooter-modalFooter\"]')", TimeSpan.FromMinutes(1));
            await browser.RunAsync($"{CardNamed("Bazarr")}.scrollIntoView({{ block: 'center' }})");
            check.Saw($"saved: its card says {await browser.EvalAsync<string>($"{CardNamed("Bazarr")}.innerText.replace(/\\s+/g, ' ').trim()")}");
            await check.ShotAsync(browser, "bazarr-card");
        }

        private static string ModalInput(string name) => $"document.querySelector('[class*=\"ModalBody\"] input[name=\"{name}\"]')";
    }
}
