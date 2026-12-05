using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.SeriesFixes;

namespace Requestarr.Core.Test.Qa.Web
{
    // Settings, Series Fixes on the dev stack: Auto Apply in the top bar with no help text and no Save button, then every
    // fix filling the page under Name, Description, App, Rule and Used by, with its terms as one phrase, no title ID, and
    // the request that uses it linked by its title (the test member's Pokémon (1997), made by the dev stack's setup).
    // Then Submit Fix: help only under Name and Why, the test Sonarr's library, Pokémon picked, its terms read from the
    // test Sonarr's release profile, and the preview of exactly what would be filed, with nothing about the install in
    // it. Submit is never pressed: dev may hold a real issues token, and a check never files an issue on the public
    // repository. Then that request's page: Details and the Edit window show the fix's terms, not its description.
    // Last, Auto Apply pressed twice, each saved at once, and left as it was found.
    public partial class QaWebChecksFixture
    {
        private const string FixRows = "[...document.querySelectorAll('[class*=\"PageContentBody\"] tbody tr')].map(r => r.innerText.replace(/\\s+/g, ' ').trim())";
        private const string FixName = "Pokémon (1997): no Horizons";
        private const string FixWhy = "Automated check: never filed.";
        private const string FixHeaders = "[...document.querySelectorAll('[class*=\"PageContentBody\"] thead th')].map(h => h.innerText.trim())";
        private const string ModalHelp = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormInputHelpText\"]')].map(h => h.innerText.trim())";

        // Servarr's dropdowns: the open one's choices.
        private const string Choices = "[...document.querySelectorAll('[class*=\"EnhancedSelectInputOption-option\"]')]";

        private const string ToolbarButtonList = "[...document.querySelectorAll('[class*=\"PageToolbar\"] button')]";
        private const string AutoApply = ToolbarButtonList + ".find(b => b.innerText.trim() === 'Auto Apply')";
        private const string AutoApplyIsOn = "!!" + AutoApply + "?.querySelector('[class*=\"AdvancedSettingsButton-enabled\"]')";
        private const string HostConfig = "fetch(window.Requestarr.urlBase + '/api/v1/config/host', { headers: { 'X-Api-Key': window.Requestarr.apiKey } }).then(r => r.json())";
        private const string SavedAutoApply = HostConfig + ".then(h => h.autoApplySeriesFixes)";

        [Test]
        public Task series_fixes_page() => CheckAsync(nameof(series_fixes_page), async (browser, check) =>
        {
            await SignInAsync(browser);

            foreach (var theme in Themes)
            {
                await browser.SetThemeAsync(theme);
                await OpenSeriesFixesAsync(browser);
                await check.ShotAsync(browser, $"series-fixes-{theme}");
            }

            await GlobalSwitchAsync(browser, check);
            var page = await FixListAsync(browser, check);
            await SubmitPreviewAsync(browser, check);
            await TitlePageAsync(browser, check, page);
            await ToggleAutoApplyAsync(browser, check);
        });

        private static async Task OpenSeriesFixesAsync(HeadlessBrowser browser)
        {
            await browser.GoAsync($"{Url}/settings/series-fixes");
            await browser.WaitForAsync($"!!{AutoApply} && !{AutoApply}.disabled && !!document.querySelector('[class*=\"PageContentBody\"] tbody tr')");
        }

        // The switch is a toolbar toggle, before Submit Fix, with no Save button and nothing above the list.
        private static async Task GlobalSwitchAsync(HeadlessBrowser browser, WebCheck check)
        {
            var buttons = await browser.EvalAsync<string[]>(ToolbarButtons);
            var isOn = await browser.EvalAsync<bool>(AutoApplyIsOn);
            var formRows = await browser.EvalAsync<int>("document.querySelectorAll('[class*=\"PageContentBody\"] [class*=\"FormGroup-group\"], [class*=\"PageContentBody\"] [class*=\"FormInputHelpText\"]').length");
            check.Saw($"Toolbar: {string.Join(", ", buttons)}; Auto Apply on {isOn}; form rows on the page {formRows}.");
            buttons.Should().Equal("Auto Apply", "Submit Fix");
            isOn.Should().BeTrue("Auto Apply starts on");
            formRows.Should().Be(0, "the list has the page to itself");
        }

        // A press saves at once, read back from the server; a second puts it back. Whatever fails, the server is left as
        // it was found, so the next run and the connection windows check start from it.
        private static async Task ToggleAutoApplyAsync(HeadlessBrowser browser, WebCheck check)
        {
            await OpenSeriesFixesAsync(browser);
            var start = await browser.EvalAsync<bool>(SavedAutoApply);

            try
            {
                foreach (var expected in new[] { !start, start })
                {
                    await browser.RunAsync($"{AutoApply}.click()");
                    await browser.WaitForAsync($"{AutoApplyIsOn} === {Js(expected)} && !{AutoApply}.disabled", TimeSpan.FromSeconds(30));
                    var saved = await browser.EvalAsync<bool>(SavedAutoApply);
                    check.Saw($"Auto Apply pressed: shows {expected}, saved {saved}.");
                    await check.ShotAsync(browser, $"auto-apply-{(expected ? "on" : "off")}");
                    saved.Should().Be(expected, "a press saves it");
                }
            }
            finally
            {
                await browser.EvalAsync<bool>($"{HostConfig}.then(h => h.autoApplySeriesFixes === {Js(start)} || fetch(window.Requestarr.urlBase + '/api/v1/config/host/' + h.id, {{ method: 'PUT', headers: {{ 'X-Api-Key': window.Requestarr.apiKey, 'Content-Type': 'application/json' }}, body: JSON.stringify({{ ...h, autoApplySeriesFixes: {Js(start)} }}) }})).then(() => true)");
            }
        }

        private static string Js(bool value) => value ? "true" : "false";

        // Every shipped fix is a row with its words, and Pokémon's row links the request that uses it.
        private static async Task<string> FixListAsync(HeadlessBrowser browser, WebCheck check)
        {
            var headers = await browser.EvalAsync<string[]>(FixHeaders);
            var rows = await browser.EvalAsync<string[]>(FixRows);
            check.Saw($"Columns: {string.Join(", ", headers)}; fixes: {string.Join(" | ", rows)}");
            headers.Should().Equal("Name", "Description", "App", "Rule", "Used by");

            foreach (var fix in ShippedFixes.All)
            {
                rows.Should().Contain(r => r.Contains(fix.Name) && r.Contains(fix.Description) && r.Contains(Rule(fix)), $"{fix.Name} is listed with its words");
                rows.Should().NotContain(r => r.Contains(fix.ExternalId.ToString()), "no title ID is shown");
            }

            var pokemon = rows.Single(r => r.Contains(FixName));
            pokemon.Should().Contain("Sonarr").And.Contain("Not: Horizons").And.EndWith("Pokémon (1997)");

            var link = await browser.EvalAsync<string>($"[...document.querySelectorAll('[class*=\"PageContentBody\"] tbody tr')].find(r => r.innerText.includes({JsonSerializer.Serialize(FixName)}))?.querySelector('a[href*=\"/requests/\"]')?.getAttribute('href') ?? ''");
            check.Saw($"{FixName}: used by the request at \"{link}\".");
            link.Should().MatchRegex(@"/requests/\d+$", "the dev stack's Pokémon request uses the fix");
            return link;
        }

        // Submit Fix up to its preview, never further.
        private static async Task SubmitPreviewAsync(HeadlessBrowser browser, WebCheck check)
        {
            await PressToolbarAsync(browser, "Submit Fix");
            await browser.WaitForAsync($"!!{Group("Connection")}");
            await ChooseAsync(browser, "Connection", "Sonarr");
            await ChooseAsync(browser, "Title", "Pokémon (1997)");
            var help = await browser.EvalAsync<string[]>(ModalHelp);
            help.Should().HaveCount(2, "only Name and Why have help").And.Contain("What goes wrong without it.");

            // The name's help shows an example with "Horizons" too, so the field itself is read.
            await browser.WaitForAsync($"{Group("Must not contain")}.innerText.includes('Horizons')", TimeSpan.FromSeconds(30));
            check.Saw($"Submit Fix, Pokémon (1997) in the test Sonarr: {await browser.EvalAsync<string>(ModalText)}");
            await check.ShotAsync(browser, "submit-prefilled");

            await FillAsync(browser, "input[name=name]", FixName);
            await FillAsync(browser, "input[name=description]", "Keeps Pokémon Horizons episodes out of the original series.");
            await FillAsync(browser, "textarea[name=why]", FixWhy);
            await browser.RunAsync($"{ModalButton}.find(b => b.innerText.trim() === 'Preview').click()");
            await browser.WaitForAsync("!!document.querySelector('[class*=\"ModalContent\"] pre')", TimeSpan.FromSeconds(30));

            var preview = await browser.EvalAsync<string>("document.querySelector('[class*=\"ModalContent\"]').innerText");
            var buttons = await browser.EvalAsync<string[]>($"{ModalButton}.map(b => b.innerText.trim())");
            check.Saw($"Preview: {preview.Replace('\n', ' ')}; buttons {string.Join(", ", buttons)}. Submit not pressed.");
            await ShotBothAsync(browser, check, "submit-preview");

            preview.Should().Contain($"Series fix: {FixName} (TheTVDB {ShippedFixes.PokemonTvdbId})").And.Contain("| Must not contain | Horizons |").And.Contain(FixWhy).And.Contain("| Requestarr | ");
            preview.Should().NotContain("http", "no address of the install is filed").And.NotContain(Url.Replace("http://", string.Empty));
            await AnswerAsync(browser, "Cancel", false);
        }

        // The request's page: Details shows the fix's terms and whether it's applied in one plain row, and Edit's first
        // choice names its connection's value, with the terms under it.
        private static async Task TitlePageAsync(HeadlessBrowser browser, WebCheck check, string page)
        {
            await browser.GoAsync(Url + page[page.IndexOf("/requests/", StringComparison.Ordinal)..]);
            await browser.WaitForAsync("[...document.querySelectorAll('dt')].some(d => d.innerText.trim() === 'Series fix')");
            var details = await browser.EvalAsync<string[]>("[...document.querySelectorAll('dt')].map(d => d.innerText.trim() + ': ' + (d.nextElementSibling?.innerText.trim() ?? ''))");
            check.Saw($"Pokémon's Details: {string.Join(" | ", details)}");
            var fix = ShippedFixes.All.Single(f => f.ExternalId == ShippedFixes.PokemonTvdbId);
            details.Should().Contain(d => d == $"Series fix: {Rule(fix)} (On)" || d == $"Series fix: {Rule(fix)} (Off)");
            details.Should().NotContain(d => d.StartsWith("Apply series fix", StringComparison.Ordinal), "the fix and whether it's applied are one row");
            details.Should().NotContain(d => d.Contains("default", StringComparison.OrdinalIgnoreCase), "Details shows plain values");

            await PressToolbarAsync(browser, "Edit");
            await browser.WaitForAsync($"!!{Group("Apply series fix")}");
            await browser.RunAsync($"{Group("Apply series fix")}.querySelector('button').click()");
            await browser.WaitForAsync($"{Choices}.length > 0");
            var options = await browser.EvalAsync<string[]>($"{Choices}.map(o => o.innerText.trim())");
            var help = await browser.EvalAsync<string>(ModalText);
            check.Saw($"Edit, Apply series fix: {string.Join(", ", options)}; the window reads: {help}");
            await ShotBothAsync(browser, check, "title-edit");
            options.Should().HaveCount(3);
            options[0].Should().MatchRegex(@"^Connection Default \((On|Off)\)$");
            options.Skip(1).Should().Equal("On", "Off");
            help.Should().Contain(Rule(fix)).And.NotContain(fix.Description);
            await browser.RunAsync($"{Group("Apply series fix")}.querySelector('button').click()");
            await AnswerAsync(browser, "Cancel", false);
        }

        // A fix's terms as the web app phrases them: "Needs: Dual Audio · Not: Dubbed".
        private static string Rule(TitleFix fix) =>
            string.Join(" · ", new[] { (Label: "Needs", Terms: fix.MustContain), (Label: "Not", Terms: fix.MustNotContain) }
                .Where(p => p.Terms.Count > 0)
                .Select(p => $"{p.Label}: {string.Join(", ", p.Terms)}"));

        // The window's field by its label.
        private static string Group(string label) =>
            $"[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup\"]')].find(g => g.querySelector('label')?.innerText.trim() === {JsonSerializer.Serialize(label)})";

        // A Servarr dropdown opened and the choice with these words picked, as a person picks it; its list loads first.
        private static async Task ChooseAsync(HeadlessBrowser browser, string label, string words)
        {
            var choice = $"{Choices}.find(o => o.innerText.includes({JsonSerializer.Serialize(words)}))";
            await browser.RunAsync($"{Group(label)}.querySelector('button').click()");
            await browser.WaitForAsync($"!!{choice}", TimeSpan.FromSeconds(30));
            await browser.RunAsync($"{choice}.click()");
        }

        private static Task FillAsync(HeadlessBrowser browser, string selector, string words)
        {
            var kind = selector.StartsWith("textarea", StringComparison.Ordinal) ? "HTMLTextAreaElement" : "HTMLInputElement";
            return browser.RunAsync($"const e = document.querySelector({JsonSerializer.Serialize(selector)}); Object.getOwnPropertyDescriptor({kind}.prototype, 'value').set.call(e, {JsonSerializer.Serialize(words)}); e.dispatchEvent(new Event('input', {{ bubbles: true }}))");
        }
    }
}
