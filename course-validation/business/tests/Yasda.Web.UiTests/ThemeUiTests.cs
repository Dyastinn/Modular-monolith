using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class ThemeUiTests : UiTest
{
    // The choice is made on the Settings page, applies at once, and is still there after a reload (it is kept in the browser).
    [UiFact]
    public async Task A_person_chooses_a_theme_and_it_stays_after_a_reload()
    {
        var page = await SignIn("requester@yasda.local");
        var html = page.Locator("html");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", new System.Text.RegularExpressions.Regex(".+"));

        await OpenSettings(page);
        await page.GetByLabel("Theme").SelectOptionAsync("dark");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(22, 24, 29)");

        await page.ReloadAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(page.GetByLabel("Theme")).ToHaveValueAsync("dark");

        await page.GetByLabel("Theme").SelectOptionAsync("light");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(255, 255, 255)");

        await page.GetByLabel("Theme").SelectOptionAsync("reader");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", new System.Text.RegularExpressions.Regex(".+"));
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(254, 241, 205)");
    }

    // The choice is kept before sign-in too, so the sign-in page already looks the way the person chose.
    [UiFact]
    public async Task The_sign_in_page_uses_the_chosen_theme()
    {
        var page = await SignIn("requester@yasda.local");
        await OpenSettings(page);
        await page.GetByLabel("Theme").SelectOptionAsync("dark");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
    }
}
