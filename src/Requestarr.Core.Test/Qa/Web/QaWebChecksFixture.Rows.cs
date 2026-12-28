using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;

namespace Requestarr.Core.Test.Qa.Web
{
    public partial class QaWebChecksFixture
    {
        // A row of Members and Requests opens its page wherever it's pressed, here on its status; so does a row of a
        // member's own requests. In select mode the press ticks the row and stays on the list, and with Shift every row up to it.
        [Test]
        public Task rows_open_their_page() => CheckAsync(nameof(rows_open_their_page), async (browser, check) =>
        {
            await SignInAsync(browser);
            await browser.GoAsync($"{Url}/members");
            await PressARowAsync(browser, check, "members", "MembersTableRow-status", "Select Members");

            await browser.WaitForAsync("!!document.querySelector('tbody tr a[href*=\"/requests/\"]')");
            await browser.RunAsync("document.querySelector('tbody tr a[href*=\"/requests/\"]').closest('tr').lastElementChild.click()");
            await browser.WaitForAsync("/\\/requests\\/\\d+$/.test(location.pathname)");
            check.Saw($"a row of their requests, pressed beside its links: opened {await PathAsync(browser)}");

            await OpenRequestsTableAsync(browser);
            await PressARowAsync(browser, check, "requests", "RequestIndexRow-status", "Select Requests");
        });

        private static Task<string> PathAsync(HeadlessBrowser browser) => browser.EvalAsync<string>("location.pathname");

        private static async Task PressARowAsync(HeadlessBrowser browser, WebCheck check, string page, string cell, string selectMode)
        {
            // The first row with requests to open, on Members; any row, on Requests.
            const string Rows = "[...document.querySelectorAll('[class*=\"IndexTable-row\"]')]";
            var row = $"{Rows}.find(r => r.querySelector('[class*=\"MembersTableRow-requests\"]')?.innerText.trim() !== '0')";
            var press = $"{row}.querySelector('[class*=\"{cell}\"]').click()";
            await browser.WaitForAsync($"!!{row}");

            await PressToolbarAsync(browser, selectMode);
            await browser.WaitForAsync($"!!{row}.querySelector('input[type=checkbox]')");
            await browser.RunAsync(press);
            await browser.WaitForAsync($"{row}.querySelector('input[type=checkbox]').checked");
            (await PathAsync(browser)).Should().EndWith("/" + page, "a press while picking ticks the row and stays on the list");
            check.Saw($"{page}, {selectMode}: a press on the row's status ticked it");

            await browser.ShiftPressAsync($"{Rows}[{Rows}.indexOf({row}) + 2].querySelector('[class*=\"{cell}\"]')");
            await browser.WaitForAsync($"{Rows}.filter(r => r.querySelector('input[type=checkbox]').checked).length === 3");
            check.Saw($"{page}, {selectMode}: Shift and a press two rows down ticked all three");
            await check.ShotAsync(browser, $"{page}-picked");
            await PressToolbarAsync(browser, "Stop Selecting");
            await browser.WaitForAsync($"!{row}.querySelector('input[type=checkbox]')");

            var opens = await browser.EvalAsync<string>($"{row}.querySelector('a[href*=\"/{page}/\"]').getAttribute('href')");
            await browser.RunAsync(press);
            await browser.WaitForAsync($"location.pathname === '{opens}'");
            check.Saw($"{page}: a press on the row's status opened {opens}");
        }
    }
}
