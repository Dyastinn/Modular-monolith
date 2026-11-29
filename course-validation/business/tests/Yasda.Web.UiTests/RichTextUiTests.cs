using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class RichTextUiTests : UiTest
{
    private static ILocator Field(IPage page, string label) => page.GetByLabel(label, new() { Exact = true });

    private static async Task OpenNewArticle(IPage page)
    {
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Manage articles" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "New article" }).ClickAsync();
        await Expect(Field(page, "Body")).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task Quill_is_downloaded_only_by_a_page_that_has_an_editor()
    {
        var page = await SignIn("agent@yasda.local");
        var downloads = new List<string>();
        page.Request += (_, request) => downloads.Add(request.Url);

        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Knowledge base" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Knowledge base" })).ToBeVisibleAsync();
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Tickets", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tickets" })).ToBeVisibleAsync();
        Assert.DoesNotContain(downloads, url => url.Contains("quill") || url.Contains("editor.js"));

        await OpenNewArticle(page);
        await Expect(page.Locator(".ql-editor")).ToBeVisibleAsync();
        Assert.Contains(downloads, url => url.Contains("quill.js"));
        Assert.Contains(downloads, url => url.Contains("quill.snow.css"));
    }

    // The author sends the draft for review, an editor publishes it, and a requester opens it: what readers get.
    private async Task<IPage> ReadAsRequester(IPage author, string title)
    {
        await author.GetByRole(AriaRole.Button, new() { Name = "Submit for review" }).ClickAsync();
        await Confirm(author);
        await Said(author, "Sent for review.");

        var editor = await SignIn("editor@yasda.local");
        await editor.GotoAsync("/kb/manage?search=" + Uri.EscapeDataString(title));
        await editor.GetByRole(AriaRole.Link, new() { Name = title }).ClickAsync();
        await editor.GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
        await Confirm(editor);
        await Said(editor, "Published.");

        var requester = await SignIn("requester@yasda.local");
        await requester.GotoAsync("/kb?search=" + Uri.EscapeDataString(title));
        await requester.GetByRole(AriaRole.Link, new() { Name = title }).ClickAsync();
        await Expect(requester.GetByRole(AriaRole.Heading, new() { Name = title })).ToBeVisibleAsync();
        return requester;
    }

    // The author formats with the buttons and the saved article shows it: a heading, bold text, a list and a link.
    [UiFact]
    public async Task An_author_formats_the_body_with_the_buttons()
    {
        var title = $"Formatted {Guid.NewGuid():N}";
        var page = await SignIn("agent@yasda.local");
        await OpenNewArticle(page);
        await Field(page, "Title").FillAsync(title);
        await Field(page, "Summary").FillAsync("Fix it yourself in two minutes.");

        var body = Field(page, "Body");
        await body.PressSequentiallyAsync("Open settings");
        await page.GetByRole(AriaRole.Button, new() { Name = "Heading", Exact = true }).ClickAsync();
        await body.PressAsync("Enter");
        await page.GetByRole(AriaRole.Button, new() { Name = "Heading", Exact = true }).ClickAsync();
        await body.PressSequentiallyAsync("Then press careful");
        await body.PressAsync("Shift+Home");
        await page.GetByRole(AriaRole.Button, new() { Name = "Bold" }).ClickAsync();
        await body.PressAsync("End");
        await body.PressAsync("Enter");
        await page.GetByRole(AriaRole.Button, new() { Name = "Bulleted list" }).ClickAsync();
        await body.PressSequentiallyAsync("first");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await ConfirmAndClose(page);

        await Expect(page.GetByText("Status: Draft")).ToBeVisibleAsync();

        var requester = await ReadAsRequester(page, title);
        var article = requester.GetByRole(AriaRole.Region, new() { Name = "Article" });
        await Expect(article.GetByRole(AriaRole.Heading, new() { Name = "Open settings" })).ToBeVisibleAsync();
        await Expect(article.Locator("strong")).ToHaveTextAsync("Then press careful");
        await Expect(article.GetByRole(AriaRole.Listitem)).ToHaveTextAsync("first");
    }

    // A link is added from the keyboard: select the words, press Link, type the address in the box that opens, press Enter.
    [UiFact]
    public async Task An_author_adds_a_link_from_the_keyboard()
    {
        var title = $"Linked {Guid.NewGuid():N}";
        var page = await SignIn("agent@yasda.local");
        await OpenNewArticle(page);
        await Field(page, "Title").FillAsync(title);
        await Field(page, "Summary").FillAsync("Where to read more.");

        var body = Field(page, "Body");
        await body.PressSequentiallyAsync("Read the guide");
        await body.PressAsync("Shift+Home");
        await page.GetByRole(AriaRole.Button, new() { Name = "Link" }).ClickAsync();
        var address = page.GetByPlaceholder("https://quilljs.com");
        await address.FillAsync("https://example.com/guide");
        await address.PressAsync("Enter");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await ConfirmAndClose(page);

        await Expect(page.GetByText("Status: Draft")).ToBeVisibleAsync();

        var requester = await ReadAsRequester(page, title);
        var link = requester.GetByRole(AriaRole.Region, new() { Name = "Article" }).GetByRole(AriaRole.Link, new() { Name = "Read the guide" });
        await Expect(link).ToHaveAttributeAsync("href", "https://example.com/guide");
        await Expect(link).ToHaveAttributeAsync("rel", "noopener noreferrer");
    }

    // Opening a saved draft puts its text back into the box.
    [UiFact]
    public async Task A_saved_body_comes_back_into_the_editor()
    {
        var title = $"Again {Guid.NewGuid():N}";
        var page = await SignIn("agent@yasda.local");
        await OpenNewArticle(page);
        await Field(page, "Title").FillAsync(title);
        await Field(page, "Summary").FillAsync("Come back to it.");
        await Field(page, "Body").PressSequentiallyAsync("Half written");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await ConfirmAndClose(page);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = title })).ToBeVisibleAsync();

        await page.ReloadAsync();

        await Expect(Field(page, "Body")).ToContainTextAsync("Half written");
    }

    // The editor runs under the strict Content-Security-Policy (no inline script or style). A blocked call would show up here.
    [UiFact]
    public async Task The_editor_starts_without_a_single_console_error()
    {
        var page = await SignIn("agent@yasda.local");
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error") errors.Add(message.Text);
        };

        await OpenNewArticle(page);
        await Field(page, "Body").PressSequentiallyAsync("Typing works");
        await page.GetByRole(AriaRole.Button, new() { Name = "Bold" }).ClickAsync();

        Assert.Empty(errors);
    }
}
