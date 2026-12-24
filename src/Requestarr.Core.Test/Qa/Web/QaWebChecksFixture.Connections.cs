using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;

namespace Requestarr.Core.Test.Qa.Web
{
    // A Sonarr, Radarr or Lidarr's edit window, on the throwaway Requestarr the run starts beside the dev stack (dev's
    // connections come from its provisioning file and can't be changed): two Sonarrs, one for all other shows and one for
    // anime, a Radarr and a Lidarr, saved in its web app against the dev stack's test Sonarr, Radarr and Lidarr.
    public partial class QaWebChecksFixture
    {
        private const string ThrowawayContainer = "requestarr-dev-throwaway";
        private const string DevNetwork = "requestarr-dev_default";
        private const string ModalGroups = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup-group\"]')]";
        private const string FooterParts = "[...document.querySelector('[class*=\"ModalFooter-modalFooter\"]').children].map(e => e.innerText.trim() || (e.className.includes('AdvancedSettings') || e.querySelector('[class*=\"AdvancedSettings\"]') ? 'the Show Advanced gear' : e.title))";
        private const string AlertText = "[...document.querySelectorAll('[class*=\"PageContentBody\"] [class*=\"Alert-\"]')].map(a => a.innerText.trim()).join(' | ')";

        // Asked before regular show requests stop, in a window on top of the edit window.
        private const string AllOtherShowsWarning = "Regular show requests will stop until another Sonarr is set to take all other shows.";
        private const string WarningWindow = $"{Windows}.at(-1)";

        // A section's "+" card: Discord has one too, for adding the bot to a server, so each is found by its section.
        private static string AddCardIn(string legend) =>
            $"[...document.querySelectorAll('fieldset')].find(f => f.querySelector('legend')?.innerText.trim() === '{legend}').querySelector('[class*=\"ConnectionCard-addConnection\"]')";

        // The Add window's Lidarr tile; the trailing dash keeps the list around the tiles (its "choices") from matching.
        private const string LidarrChoice =
            "[...document.querySelectorAll('[class*=\"AddConnectionModal-choice-\"]')].find(c => c.innerText.trim().startsWith('Lidarr'))";

        // The window's words as the owner reviewed them (the bot setup's before-and-after table, with each app's own name
        // where the window names it and the routing by content's purpose): each field's label and a part of its help.
        private static readonly (string Label, string Help)[] SonarrWords =
        {
            ("Name", "What admins see on cards and requests. No two share a name."),
            ("Use this Sonarr", "Off: no new requests are sent here. Requests it already handled keep their history."),
            ("What this Sonarr is for", "every request this Sonarr can take that no other Sonarr is for."),
            ("Address", "Not localhost: inside Requestarr's container, that means Requestarr itself."),
            ("Address for links", "Leave it empty if it's the same as the address above."),
            ("API key", "From Sonarr's Settings, then General."),
            ("Quality profile", "The profile new requests are added with. The list loads once the address and API key work."),
            ("Root folder", "Where new requests are saved. The list loads once the address and API key work."),
            ("Series type for new shows", "Anime is detected for you and always added as Anime."),
            ("Default language", "The language new anime requests on this Sonarr get. Shows already set keep theirs."),
            ("Default access for new members", "What someone you add gets for this type. You can change it for each person later."),
            ("Apply series fixes", "Global Default (On)"),
            (DefaultVersion, "Standard"),
            ("Extended episodes", "Replace standard"),
            ("Subtitles or English dub for anime", "Off: anime is added with your quality profile only."),
            ("English dub: release must contain", "Words an English dub release needs."),
            ("English dub: release must not contain", "Words that rule out an English dub release."),
            ("Subtitled: release must contain", "Words a subtitled release needs."),
            ("Subtitled: release must not contain", "Words that rule out a subtitled release."),
            ("480p", "Moving up to this tier"),
            ("480p", "Better copies within the tier"),
            ("720p", "Moving up to this tier"),
            ("1080p", "Moving up to this tier"),
            ("2160p", "Moving up to this tier"),
            ("2160p", "Better copies within the tier"),
        };

        private static readonly (string Label, string Help)[] RadarrWords =
        {
            ("Name", "What admins see on cards and requests. No two share a name."),
            ("Use this Radarr", "Off: no new requests are sent here. Requests it already handled keep their history."),
            ("Address", "Not localhost: inside Requestarr's container, that means Requestarr itself."),
            ("Address for links", "Leave it empty if it's the same as the address above."),
            ("API key", "From Radarr's Settings, then General."),
            ("Quality profile", "The profile new requests are added with. The list loads once the address and API key work."),
            ("Root folder", "Where new requests are saved. The list loads once the address and API key work."),
            ("Default access for new members", "What someone you add gets for this type. You can change it for each person later."),
            ("Apply series fixes", "Global Default (On)"),
            (DefaultVersion, "Standard"),
            ("480p", "Moving up to this tier"),
            ("480p", "Better copies within the tier"),
            ("720p", "Moving up to this tier"),
            ("1080p", "Moving up to this tier"),
            ("2160p", "Moving up to this tier"),
            ("2160p", "Better copies within the tier"),
        };

        private static readonly (string Label, string Help)[] LidarrWords =
        {
            ("Name", "What admins see on cards and requests. No two share a name."),
            ("Use this Lidarr", "Off: no new requests are sent here. Requests it already handled keep their history."),
            ("Address", "Not localhost: inside Requestarr's container, that means Requestarr itself."),
            ("Address for links", "Leave it empty if it's the same as the address above."),
            ("API key", "From Lidarr's Settings, then General."),
            ("Quality profile", "The profile new requests are added with. The list loads once the address and API key work."),
            ("Root folder", "Where new requests are saved. The list loads once the address and API key work."),
            ("Default access for new members", "What someone you add gets for this type. You can change it for each person later."),
            ("Metadata profile", "A request for any other kind, such as a live album, waits for an admin's approval. Members get studio albums without approval."),
            ("Lossy", "Moving up to this tier"),
            ("Lossless", "Moving up to this tier"),
            ("Lossless", "Better copies within the tier"),
        };

        // Each connection's Upgrades as saved without them: every tier automatic with better copies on, but 2160p needs an
        // admin's approval (the tier, its Moving up choice's number, and the toggle).
        private static readonly string[] DefaultUpgrades =
        {
            "Sonarr: 480p 2 true, 720p 2 true, 1080p 2 true, 2160p 1 true",
            "Sonarr (Anime): 480p 2 true, 720p 2 true, 1080p 2 true, 2160p 1 true",
            "Radarr: 480p 2 true, 720p 2 true, 1080p 2 true, 2160p 1 true",
            "Lidarr: Lossy 2 true, Lossless 2 true",
        };

        private static string ThrowawayUrl => Environment.GetEnvironmentVariable("QA_CHECKS_THROWAWAY_URL")?.TrimEnd('/');

        // Each window's labels and help, footer and Updates line; Test All Connections when every connection passes and
        // when they can't be reached; and the warning before regular show requests stop, on Save and on Delete.
        [Test]
        public Task connection_windows() => CheckAsync(nameof(connection_windows), async (browser, check) =>
        {
            ThrowawayUrl.Should().NotBeNullOrEmpty("the run starts a throwaway Requestarr for this check");
            await browser.GoAsync($"{ThrowawayUrl}/settings/connections");
            await browser.WaitForAsync("!!window.Requestarr?.apiKey");
            await AddConnectionsAsync(browser, check);
            await NewLidarrAsync(browser, check);
            await DefaultLanguageAsync(browser, check);
            await UpgradeDefaultsAsync(browser, check);
            await SpecialEditionsAsync(browser, check);

            foreach (var theme in Themes)
            {
                await browser.SetThemeAsync(theme);
                await OpenConnectionsAsync(browser);
                await EditWindowWordsAsync(browser, check, theme, "Sonarr", SonarrWords);
                await EditWindowWordsAsync(browser, check, theme, "Radarr", RadarrWords);
                await EditWindowWordsAsync(browser, check, theme, "Lidarr", LidarrWords);
            }

            await TestAllAsync(browser, check);
            await AllOtherShowsWarningAsync(browser, check);
            await BazarrAsync(browser, check);
        });

        // Saved through the web app's own API, as its Save does, with the test Sonarr's and Radarr's keys (never written
        // to the evidence).
        private static async Task AddConnectionsAsync(HeadlessBrowser browser, WebCheck check)
        {
            var sonarrKey = JsonSerializer.Serialize(Environment.GetEnvironmentVariable("SONARR_TEST_API_KEY"));
            var radarrKey = JsonSerializer.Serialize(Environment.GetEnvironmentVariable("RADARR_TEST_API_KEY"));
            var added = await browser.EvalAsync<string[]>(
                "(async () => { const h = { 'X-Api-Key': window.Requestarr.apiKey, 'Content-Type': 'application/json' }; " +
                "const schema = await (await fetch('/api/v1/mediamanager/schema', { headers: h })).json(); " +
                "const add = async (app, name, url, key, purpose) => { const s = structuredClone(schema.find(x => x.implementation === app)); s.name = name; s.enable = true; " +
                "const set = (n, v) => { s.fields.find(f => f.name === n).value = v; }; set('url', url); set('apiKey', key); set('purposeChoice', purpose); " +
                "const r = await fetch('/api/v1/mediamanager', { method: 'POST', headers: h, body: JSON.stringify(s) }); return `${name}: ${r.status}${r.ok ? '' : ' ' + (await r.json()).map(e => e.errorMessage).join('; ')}`; }; " +
                $"return [await add('Sonarr', 'Sonarr', 'http://sonarr-test:8989', {sonarrKey}, 0), await add('Sonarr', 'Sonarr (Anime)', 'http://sonarr-test:8989', {sonarrKey}, 1), " +
                $"await add('Radarr', 'Radarr', 'http://radarr-test:7878', {radarrKey}, 0)]; }})()");
            check.Saw($"throwaway Requestarr: saved {string.Join(", ", added)}");
            added.Should().OnlyContain(a => a.EndsWith(": 201", StringComparison.Ordinal), "each connection saves against the test Sonarr and Radarr");
        }

        // A Lidarr added as an admin adds one: the address and API key typed in, then the metadata profile named Standard
        // chosen for them, with what it lets in, and saved. The key is shown as dots in the screenshot.
        private static async Task NewLidarrAsync(HeadlessBrowser browser, WebCheck check)
        {
            const string Input = "document.querySelector('[class*=\"ModalBody\"] input[name=\"{0}\"]')";
            const string Group = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup-group\"]')].find(g => g.innerText.trim().startsWith('Metadata profile'))";
            await OpenConnectionsAsync(browser);
            await browser.RunAsync($"{AddCardIn("Media managers")}.click()");
            await browser.WaitForAsync($"!!{LidarrChoice}");
            check.Saw($"the Add window's Lidarr choice: {await browser.EvalAsync<string>($"{LidarrChoice}.innerText.replace(/\\s+/g, ' ')")}");
            await browser.RunAsync($"{LidarrChoice}.click()");
            await browser.WaitForAsync($"!!{string.Format(Input, "url")}");
            await TypeAsync(browser, string.Format(Input, "name"), "Lidarr");
            await TypeAsync(browser, string.Format(Input, "url"), "http://lidarr-test:8686");
            await TypeAsync(browser, string.Format(Input, "apiKey"), Environment.GetEnvironmentVariable("LIDARR_TEST_API_KEY"));
            await browser.RunAsync($"{string.Format(Input, "apiKey")}.style.webkitTextSecurity = 'disc'");
            await browser.WaitForAsync($"{Group}?.innerText.includes('Members get studio albums without approval.')", TimeSpan.FromMinutes(1));
            var group = await browser.EvalAsync<string>($"{Group}.innerText.replace(/\\s+/g, ' ').trim()");
            check.Saw($"a new Lidarr's window, address and key typed in: {group}");
            await check.ShotAsync(browser, "lidarr-new-window");
            group.Should().StartWith("Metadata profile Standard", "a new Lidarr starts on Lidarr's Standard profile");

            await AnswerAsync(browser, "Save", true);
            await browser.WaitForAsync("!document.querySelector('[class*=\"ModalFooter-modalFooter\"]')", TimeSpan.FromMinutes(1));
            await browser.WaitForAsync($"!!{CardNamed("Lidarr")}");
            check.Saw("saved: the Lidarr card is on Connections");
        }

        // A new Sonarr's Default language: the value the form starts on and its list's order, read from the web app's own
        // API (the schema the form is built from and the list's provider action), then what the Sonarr window shows. The
        // Sonarr saved above kept the schema's value, as a new one does.
        private static async Task DefaultLanguageAsync(HeadlessBrowser browser, WebCheck check)
        {
            var read = await browser.EvalAsync<string[]>(
                "(async () => { const h = { 'X-Api-Key': window.Requestarr.apiKey, 'Content-Type': 'application/json' }; " +
                "const schema = (await (await fetch('/api/v1/mediamanager/schema', { headers: h })).json()).find(x => x.implementation === 'Sonarr'); " +
                "const field = schema.fields.find(f => f.name === 'animeLanguage'); " +
                "const list = await (await fetch('/api/v1/mediamanager/action/' + field.selectOptionsProviderAction, { method: 'POST', headers: h, body: JSON.stringify(schema) })).json(); " +
                "return [field.label + ': ' + field.value, ...list.options.map(o => o.value + ' = ' + o.name)]; })()");
            check.Saw($"a new Sonarr's Default language, then its list in order: {string.Join("; ", read)}");
            read.Should().Equal("Default language: dub", "dub = Dub (English audio)", "sub = Sub (original audio with subtitles)");

            await OpenConnectionsAsync(browser);
            await OpenCardAsync(browser, "Sonarr");
            const string Group = "[...document.querySelectorAll('[class*=\"ModalBody\"] [class*=\"FormGroup-group\"]')].find(g => g.innerText.trim().startsWith('Default language'))";
            await browser.WaitForAsync($"{Group}?.innerText.includes('Dub (English audio)')");
            check.Saw($"the Sonarr window's Default language: {await browser.EvalAsync<string>($"{Group}.innerText.replace(/\\s+/g, ' ').trim()")}");
            await check.ShotAsync(browser, "sonarr-default-language");
            await AnswerAsync(browser, "Cancel", true);
        }

        // The Upgrades rows each connection saved with, read from the web app's own API, then the Radarr window's rows.
        // Every connection holds the rows of both kinds, and its window shows only its own kind's.
        private static async Task UpgradeDefaultsAsync(HeadlessBrowser browser, WebCheck check)
        {
            var saved = await browser.EvalAsync<string[]>(
                "(async () => { const h = { 'X-Api-Key': window.Requestarr.apiKey }; " +
                "const all = await (await fetch('/api/v1/mediamanager', { headers: h })).json(); " +
                "return all.map(c => c.name + ': ' + c.fields.filter(f => f.name.startsWith('upgradeTo') && f.section === (c.implementation === 'Lidarr' ? 'musicUpgrades' : 'videoUpgrades')).map(f => { const tier = f.name.slice(9); " +
                "return tier + ' ' + f.value + ' ' + c.fields.find(w => w.name === 'upgradeWithin' + tier).value; }).join(', ')); })()");
            check.Saw($"each connection's Upgrades as saved: {string.Join("; ", saved)}");
            saved.Should().BeEquivalentTo(DefaultUpgrades);

            const string Upgrades = "[...document.querySelectorAll('[class*=\"ModalBody\"] fieldset')].find(f => f.querySelector('legend')?.innerText.trim() === 'Upgrades')";
            await OpenConnectionsAsync(browser);
            await OpenCardAsync(browser, "Radarr");
            await browser.WaitForAsync($"!!{Upgrades}");
            await browser.RunAsync($"{Upgrades}.scrollIntoView()");
            check.Saw($"the Radarr window's Upgrades: {await browser.EvalAsync<string>($"[...{Upgrades}.querySelectorAll('[class*=\"FormGroup-group\"]')].map(g => g.innerText.replace(/\\s+/g, ' ').trim() + (g.querySelector('input[type=checkbox]')?.checked ? ' (ticked)' : ' (not ticked)')).join(' | ')")}");
            var giveUp = await browser.EvalAsync<string>($"(() => {{ const g = [...{Upgrades}.querySelectorAll('[class*=\"FormGroup-group\"]')].at(-1); return g.innerText.trim() + ': ' + g.querySelector('input')?.value; }})()");
            check.Saw($"the last row: {giveUp}");
            giveUp.Should().Be("Give up after (days): 7", "it isn't followed by a list of profiles before any upgrade");
            await check.ShotAsync(browser, "radarr-upgrades");
            await AnswerAsync(browser, "Cancel", true);
        }

        private static async Task OpenConnectionsAsync(HeadlessBrowser browser)
        {
            await browser.GoAsync($"{ThrowawayUrl}/settings/connections");
            await browser.WaitForAsync($"{Cards}.filter(c => c.innerText.includes('Sonarr') || c.innerText.includes('Radarr')).length >= 3");
        }

        private static string CardNamed(string name) =>
            $"{Cards}.find(c => c.querySelector('[class*=\"ConnectionCard-name\"]')?.innerText.trim() === '{name}')";

        private static async Task OpenCardAsync(HeadlessBrowser browser, string name)
        {
            await browser.RunAsync($"{CardNamed(name)}.click()");
            await browser.WaitForAsync("!!document.querySelector('[class*=\"ModalFooter-modalFooter\"]')");
        }

        private static async Task ShowAdvancedAsync(HeadlessBrowser browser)
        {
            const string Gear = "document.querySelector('[class*=\"ModalFooter-modalFooter\"] [class*=\"AdvancedSettingsButton\"]')";

            if (!await browser.EvalAsync<bool>($"{ModalText}.includes('English dub: release must not contain') || {ModalText}.includes('Address for links')"))
            {
                await browser.RunAsync($"({Gear}.closest('button, a') ?? {Gear}).click()");
                await browser.WaitForAsync($"{ModalText}.includes('Address for links')");
            }
        }

        // With Show Advanced on: every field's label and help as reviewed, no other app named, the footer's order and
        // the Updates line.
        private static async Task EditWindowWordsAsync(HeadlessBrowser browser, WebCheck check, string theme, string name, (string Label, string Help)[] words)
        {
            await OpenCardAsync(browser, name);
            await ShowAdvancedAsync(browser);

            // The profile lists load after the window opens, and a Lidarr's "Members get …" line with them.
            await browser.WaitForAsync($"{JsonSerializer.Serialize(words.Select(w => w.Help))}.every(h => {ModalText}.includes(h))", TimeSpan.FromMinutes(1));
            var groups = await browser.EvalAsync<string[]>($"{ModalGroups}.map(g => g.innerText.replace(/\\s+/g, ' ').trim())");
            var footer = await browser.EvalAsync<string[]>(FooterParts);
            var updates = await browser.EvalAsync<string>("[...document.querySelectorAll('[class*=\"ModalBody\"] *')].map(e => e.innerText?.trim() ?? '').find(t => t.startsWith('Updates:') && !t.includes('\\n')) ?? ''");
            var all = await browser.EvalAsync<string>(ModalText);
            check.Saw($"{name} window ({theme}), Show Advanced on: {string.Join(" | ", groups)}");
            check.Saw($"{name} window ({theme}): footer {string.Join(", ", footer)}; {updates}");
            await check.ShotAsync(browser, $"{name.ToLowerInvariant()}-window-{theme}");

            if (words.Any(w => w.Label == DefaultVersion))
            {
                await browser.RunAsync($"{ModalGroups}.find(g => g.innerText.trim().startsWith('{DefaultVersion}')).scrollIntoView({{ block: 'center' }})");
                await check.ShotAsync(browser, $"{name.ToLowerInvariant()}-version-{theme}");
            }

            foreach (var (label, help) in words)
            {
                groups.Should().Contain(g => g.StartsWith(label + " ", StringComparison.Ordinal) && g.Contains(help), $"the {name} window's {label} reads as reviewed");
            }

            var seriesFixes = name == "Lidarr" ? Array.Empty<string>() : new[] { "Apply series fixes Global Default (On)" };
            groups.Where(g => g.StartsWith("Apply series fixes ", StringComparison.Ordinal)).Should().Equal(seriesFixes, "the choice needs no help text, and Lidarr has no series fixes");

            foreach (var other in new[] { "Sonarr", "Radarr", "Lidarr" }.Where(app => app != name))
            {
                all.Should().NotContain(other, "a window names only its own app");
            }

            footer.Should().Equal("Delete", "the Show Advanced gear", "Test", "Cancel", "Save");
            updates.Should().MatchRegex(@"^Updates: (right away|every \d+ minutes, (because|until|as) .+)$", "it says right away or on a timer, with its reason");

            await AnswerAsync(browser, "Cancel", true);
        }

        // Every connection passes; then, with the throwaway cut off from the test Sonarr and Radarr, each is named with
        // why it failed, and no app is named where the card's own name isn't.
        private static async Task TestAllAsync(HeadlessBrowser browser, WebCheck check)
        {
            const string Result = "[...document.querySelectorAll('[class*=\"PageContentBody\"] [class*=\"Alert-\"]')].find(a => /passed its test|: /.test(a.innerText))";
            await OpenConnectionsAsync(browser);
            await PressToolbarAsync(browser, "Test All Connections");
            await browser.WaitForAsync($"{AlertText}.includes('Every connection passed its test.')");
            var passed = await browser.EvalAsync<string>(AlertText);
            check.Saw($"Test All Connections: {passed}");
            await check.ShotAsync(browser, "test-all-passed");
            passed.Should().NotContainAny("Sonarr", "Radarr", "Lidarr");

            Docker("network", "disconnect", DevNetwork, ThrowawayContainer);

            try
            {
                await OpenConnectionsAsync(browser);
                await PressToolbarAsync(browser, "Test All Connections");
                await browser.WaitForAsync($"!!{Result} && !{Result}.innerText.includes('passed its test')", TimeSpan.FromMinutes(3));
                var failed = await browser.EvalAsync<string[]>($"[...{Result}.querySelectorAll('li')].map(l => l.innerText.trim())");
                check.Saw($"Test All Connections, cut off: {string.Join(" | ", failed)}");
                await check.ShotAsync(browser, "test-all-failed");
                failed.Should().NotBeEmpty();
                failed.Should().OnlyContain(f => new[] { "Sonarr: ", "Sonarr (Anime): ", "Radarr: ", "Lidarr: " }.Any(n => f.StartsWith(n, StringComparison.Ordinal)) && f.Length > f.IndexOf(": ", StringComparison.Ordinal) + 2,
                    "each failing connection is named by its card, with its reason");
            }
            finally
            {
                Docker("network", "connect", DevNetwork, ThrowawayContainer);
            }
        }

        // Turning off the Sonarr for all other shows warns first, on Save and on Delete; confirming it pauses regular
        // show requests (the queue says so).
        private static async Task AllOtherShowsWarningAsync(HeadlessBrowser browser, WebCheck check)
        {
            const string UseThis = "document.querySelector('[class*=\"ModalBody\"] input[name=\"enable\"]')";
            await OpenConnectionsAsync(browser);
            await OpenCardAsync(browser, "Sonarr");
            await browser.RunAsync($"{UseThis}.click()");
            await browser.WaitForAsync($"!{UseThis}.checked");
            await WarnsThenCancelAsync(browser, check, "Save", "Use this Sonarr off, then Save", "save-warning");
            await WarnsThenCancelAsync(browser, check, "Delete", "Delete", "delete-warning");

            // Saved after all: the confirm's Save turns it off, and regular show requests wait.
            await AnswerAsync(browser, "Save", true);
            await browser.WaitForAsync($"{WarningWindow}.innerText.includes('{AllOtherShowsWarning}')");
            await PressInWarningAsync(browser, "Save");
            await browser.WaitForAsync("!document.querySelector('[class*=\"ModalFooter-modalFooter\"]')", TimeSpan.FromMinutes(1));
            await browser.GoAsync($"{ThrowawayUrl}/queue");
            await browser.WaitForAsync("document.body.innerText.includes('Requests paused')");
            var queue = await browser.EvalAsync<string>("[...document.querySelectorAll('tr')].map(r => r.innerText.replace(/\\s+/g, ' ').trim()).find(t => t.includes('Requests paused')) ?? ''");
            check.Saw($"confirmed, the queue: {queue}");
            await check.ShotAsync(browser, "requests-paused");
            queue.Should().NotBeEmpty("regular show requests are paused until another Sonarr takes all other shows");
        }

        // The window's button warns before regular show requests stop; the warning is read, then cancelled.
        private static async Task WarnsThenCancelAsync(HeadlessBrowser browser, WebCheck check, string button, string pressed, string shot)
        {
            await AnswerAsync(browser, button, true);
            await browser.WaitForAsync($"{WarningWindow}.innerText.includes('{AllOtherShowsWarning}')");
            check.Saw($"{pressed}: {await browser.EvalAsync<string>($"{WarningWindow}.innerText.replace(/\\s+/g, ' ')")}");
            await check.ShotAsync(browser, shot);
            await PressInWarningAsync(browser, "Cancel");
            await browser.WaitForAsync($"!{WarningWindow}.innerText.includes('{AllOtherShowsWarning}')");
        }

        private static Task PressInWarningAsync(HeadlessBrowser browser, string label) =>
            browser.RunAsync($"[...{WarningWindow}.querySelectorAll('button')].find(b => b.innerText.trim() === '{label}').click()");

        // A docker command the check needs (cutting the throwaway off its network and back): it fails the check when docker
        // does.
        private static void Docker(params string[] args)
        {
            var start = new ProcessStartInfo("docker") { RedirectStandardError = true, RedirectStandardOutput = true };

            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start);
            process.WaitForExit();
            process.ExitCode.Should().Be(0, $"docker {string.Join(" ", args)}: {process.StandardError.ReadToEnd()}");
        }
    }
}
