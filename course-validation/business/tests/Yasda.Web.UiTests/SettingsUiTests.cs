using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class SettingsUiTests : UiTest
{
    // One page for everything that can be set up, each with what is set now, and a way back from each setting.
    [UiFact]
    public async Task An_admin_finds_every_setting_on_one_page_with_its_current_value()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        foreach (var setting in new[] { "Users", "Teams", "Categories", "SLA policies", "Business hours", "Automatic rules", "Attachments", "Article reviews" })
            await Expect(main.GetByRole(AriaRole.Link, new() { Name = setting, Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByText("Time zone Asia/Manila")).ToBeVisibleAsync();
        await Expect(main.GetByText("Files up to ")).ToBeVisibleAsync();

        await main.GetByRole(AriaRole.Link, new() { Name = "Business hours", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Business hours" })).ToBeVisibleAsync();
        await Expect(MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Settings" })).ToHaveAttributeAsync("aria-current", "true");

        await page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" }).GetByRole(AriaRole.Link, new() { Name = "Settings" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Settings" })).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task A_team_lead_sees_only_the_settings_they_may_change()
    {
        var page = await SignIn("lead@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Categories", Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "SLA policies", Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Users", Exact = true })).ToHaveCountAsync(0);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Business hours", Exact = true })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task An_agent_has_the_page_but_only_the_appearance_setting()
    {
        var page = await SignIn("agent@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        await Expect(main.GetByLabel("Theme")).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Categories", Exact = true })).ToHaveCountAsync(0);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Users", Exact = true })).ToHaveCountAsync(0);
    }
}
