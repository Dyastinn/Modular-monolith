using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class ThemeUiTests : UiTest
{
    // The choice is made in the side column, applies at once, and is still there after a reload (it is kept in the browser).
    [UiFact]
    public async Task A_person_chooses_a_theme_and_it_stays_after_a_reload()
    {
        var page = await SignIn("requester@yasda.local");
        var html = page.Locator("html");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", new System.Text.RegularExpressions.Regex(".+"));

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

    // The sign-in page has the picker too, so a person can choose before they sign in.
    [UiFact]
    public async Task The_sign_in_page_can_change_theme_too()
    {
        var page = await NewPage();
        await page.GotoAsync("/login");

        await page.GetByLabel("Theme").SelectOptionAsync("dark");

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
    }
}
