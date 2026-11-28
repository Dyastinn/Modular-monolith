using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class ReportUiTests : UiTest
{
    [UiFact]
    public async Task A_team_lead_reads_the_reports_for_a_range_of_days_and_can_download_them()
    {
        var page = await SignIn("lead@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Reports" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Reports" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "SLA compliance" })).ToBeVisibleAsync();
        // The sample tickets get their clocks a moment after the app starts, so the table may still be the empty message.
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "SLA compliance" }).Or(page.GetByText("No tickets were filed on these days.").First)).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Download as CSV" })).ToHaveCountAsync(4);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tickets per week" })).ToBeVisibleAsync();

        await page.GetByLabel("First day").FillAsync("2020-01-01");
        await page.GetByLabel("Last day").FillAsync("2020-01-31");
        await page.GetByRole(AriaRole.Button, new() { Name = "Show" }).ClickAsync();

        await Expect(page.GetByText("No tickets were filed on these days.").First).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("from=2020-01-01&to=2020-01-31"));
    }

    [UiFact]
    public async Task An_agent_has_no_reports()
    {
        var page = await SignIn("agent@yasda.local");

        // Wait until the navigation is drawn, or "no Reports link" would be true of a page that has no links yet.
        await Expect(MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Tickets" })).ToBeVisibleAsync();
        await Expect(MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Reports" })).ToHaveCountAsync(0);
        await page.GotoAsync("/reports");
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("You don't have access to this page.");
    }

    [UiFact]
    public async Task A_kb_editor_reads_how_helpful_the_articles_are()
    {
        var page = await SignIn("editor@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Article quality" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Article quality" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Reset your password" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Download as CSV" })).ToBeVisibleAsync();
    }
}
