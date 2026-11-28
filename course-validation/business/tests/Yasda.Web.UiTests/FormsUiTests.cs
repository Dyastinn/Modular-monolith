using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

// How lists and forms are laid out for everyone: a pager at both ends of a list, and a red star on what must be filled in.
public sealed class FormsUiTests : UiTest
{
    // A long list can be turned over from either end, so the pager is above the table and below it, each with its own name.
    [UiFact]
    public async Task A_list_has_its_pager_above_and_below()
    {
        var page = await SignIn("agent@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Tickets", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "Tickets" })).ToBeVisibleAsync();

        var above = page.GetByRole(AriaRole.Navigation, new() { Name = "Pages, above the list" });
        var below = page.GetByRole(AriaRole.Navigation, new() { Name = "Pages, below the list" });
        await Expect(above).ToContainTextAsync("Page 1 of");
        await Expect(below).ToContainTextAsync("Page 1 of");

        var table = await page.GetByRole(AriaRole.Region, new() { Name = "Tickets" }).BoundingBoxAsync();
        var top = await above.BoundingBoxAsync();
        var bottom = await below.BoundingBoxAsync();
        Assert.True(top!.Y < table!.Y, "the first pager is not above the table");
        Assert.True(bottom!.Y > table.Y + table.Height - 1, "the second pager is not below the table");
    }

    // A field that must be filled in has a red star after its label; one that need not be has none. The star is drawn by the
    // stylesheet from the field's own "required", and it is not read out: a screen reader already hears "required".
    [UiFact]
    public async Task A_required_field_has_a_red_star_and_an_optional_one_has_none()
    {
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await Expect(page.GetByLabel("Subject", new() { Exact = true })).ToBeVisibleAsync();

        var subject = page.Locator("label[for=subject]");
        var category = page.Locator("label[for=category]");

        Assert.Contains("*", await subject.EvaluateAsync<string>("e => getComputedStyle(e, '::after').content"));
        Assert.Equal("rgb(176, 0, 32)", await subject.EvaluateAsync<string>("e => getComputedStyle(e, '::after').color"));
        Assert.DoesNotContain("*", await category.EvaluateAsync<string>("e => getComputedStyle(e, '::after').content"));
    }

    [UiFact]
    public async Task The_article_body_is_marked_required_too()
    {
        var page = await SignIn("agent@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Manage articles" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "New article" }).ClickAsync();
        await Expect(page.GetByLabel("Body", new() { Exact = true })).ToBeVisibleAsync();

        Assert.Contains("*", await page.Locator("label[id=body-label]").EvaluateAsync<string>("e => getComputedStyle(e, '::after').content"));
        await Expect(page.GetByLabel("Body", new() { Exact = true })).ToHaveAttributeAsync("aria-required", "true");
    }
}
