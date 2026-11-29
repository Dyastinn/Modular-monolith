using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class KnowledgeExtrasUiTests : UiTest
{
    // Tags are separate words to read and to tap: one link must not run into the next.
    [UiFact]
    public async Task Tags_are_set_apart_from_each_other()
    {
        var page = await SignIn("requester@yasda.local");
        await page.GotoAsync("/kb");
        var tags = page.GetByRole(AriaRole.Navigation, new() { Name = "Tags" }).GetByRole(AriaRole.Link);
        await Expect(tags.Nth(1)).ToBeVisibleAsync();

        var first = await tags.Nth(0).BoundingBoxAsync();
        var second = await tags.Nth(1).BoundingBoxAsync();

        Assert.True(second!.X - (first!.X + first.Width) >= 8, "the tags touch each other");
    }

    [UiFact]
    public async Task A_reader_follows_a_tag_to_the_articles_that_carry_it()
    {
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Knowledge base" }).ClickAsync();

        await page.GetByRole(AriaRole.Navigation, new() { Name = "Tags" }).GetByRole(AriaRole.Link, new() { Name = "password (1)" }).ClickAsync();

        await Expect(page.GetByText("Showing: tagged \"password\".")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Reset your password" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Set up the VPN on a home laptop" })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task A_reader_says_whether_the_article_helped_and_can_change_their_mind()
    {
        var page = await SignIn("requester@yasda.local");
        await page.GotoAsync("/kb?search=reset your password");
        await page.GetByRole(AriaRole.Link, new() { Name = "Reset your password" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Was this helpful?" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Yes, it helped" }).ClickAsync();
        await Confirm(page);
        await Said(page, "Thanks for letting us know.");
        await Expect(page.GetByText("You answered: it helped.")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "No, it didn't" }).ClickAsync();
        await ConfirmAndClose(page);
        await Expect(page.GetByText("You answered: it didn't help.")).ToBeVisibleAsync();
    }

    private static async Task AddTags(IPage page, params string[] tags)
    {
        foreach (var tag in tags)
        {
            await page.GetByLabel("Tags", new() { Exact = true }).FillAsync(tag);
            await page.GetByLabel("Tags", new() { Exact = true }).PressAsync("Enter");
        }
    }

    [UiFact]
    public async Task Tags_are_added_one_by_one_and_removed_one_by_one()
    {
        var page = await SignIn("agent@yasda.local");
        await page.GotoAsync("/kb/manage/new");
        var box = page.GetByLabel("Tags", new() { Exact = true });

        await box.FillAsync("Printers");
        await box.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove printers" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "New article" })).ToBeVisibleAsync();   // Enter did not save the form
        await Expect(box).ToHaveValueAsync("");

        await box.PressSequentiallyAsync("vpn,new hire,");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove vpn" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove new-hire" })).ToBeVisibleAsync();

        await box.FillAsync("VPN");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add tag" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove vpn" })).ToHaveCountAsync(1);

        await box.FillAsync("no way!");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add tag" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "is not a valid tag" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove vpn" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove vpn" })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove printers" })).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task A_tag_typed_but_not_added_is_still_saved()
    {
        var title = $"Typed tag {Guid.NewGuid():N}"[..40];
        var author = await SignIn("agent@yasda.local");
        await author.GotoAsync("/kb/manage/new");
        await author.GetByLabel("Title").FillAsync(title);
        await author.GetByLabel("Summary").FillAsync("A short summary.");
        await author.GetByLabel("Body").FillAsync("The steps.");
        await author.GetByLabel("Tags", new() { Exact = true }).FillAsync("lastminute");
        await author.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await ConfirmAndClose(author);
        await Expect(author.GetByText("Tags: lastminute")).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task The_tags_box_offers_the_tags_already_in_use()
    {
        var page = await SignIn("agent@yasda.local");
        await page.GotoAsync("/kb/manage/new");

        await Expect(page.Locator("datalist#tags-suggestions option[value='password']")).ToHaveCountAsync(1);
    }

    [UiFact]
    public async Task An_author_adds_tags_and_an_editor_marks_the_published_article_as_reviewed()
    {
        var title = $"Tagged article {Guid.NewGuid():N}"[..40];
        var author = await SignIn("agent@yasda.local");
        await author.GotoAsync("/kb/manage/new");
        await author.GetByLabel("Title").FillAsync(title);
        await author.GetByLabel("Summary").FillAsync("A short summary.");
        await author.GetByLabel("Body").FillAsync("The steps.");
        await AddTags(author, "Printers", "New-Hire", "printers");
        await author.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await ConfirmAndClose(author);
        await Expect(author.GetByText("Tags: printers, new-hire")).ToBeVisibleAsync();
        await author.GetByRole(AriaRole.Button, new() { Name = "Submit for review" }).ClickAsync();
        await Confirm(author);
        await Said(author, "Sent for review.");
        var address = new Uri(author.Url).PathAndQuery;

        var editor = await SignIn("editor@yasda.local");
        await editor.GotoAsync(address);
        await editor.GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
        await Confirm(editor);
        await Said(editor, "Published.");
        await editor.GetByRole(AriaRole.Button, new() { Name = "Mark as reviewed" }).ClickAsync();
        await Confirm(editor);
        await Said(editor, "Marked as reviewed.");
        await Expect(editor.GetByRole(AriaRole.Cell, new() { Name = "Confirmed the article is still right" })).ToBeVisibleAsync();
        await Expect(editor.GetByText("Readers' answers to \"Was this helpful?\": 0 yes, 0 no.")).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task An_admin_switches_article_reviews_on_and_off()
    {
        var admin = await SignIn("admin@yasda.local");
        await OpenSetting(admin, "Article reviews");
        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "Article reviews" })).ToBeVisibleAsync();

        await admin.GetByLabel("Flag articles that have not been reviewed for a while").CheckAsync();
        await admin.GetByLabel("Months without a review").FillAsync("3");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Confirm(admin);
        await Said(admin, "Saved.");
        await Expect(admin.GetByLabel("Months without a review")).ToHaveValueAsync("3");

        await admin.GetByLabel("Flag articles that have not been reviewed for a while").UncheckAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Confirm(admin);
        await Said(admin, "Saved.");
        await Expect(admin.GetByLabel("Months without a review")).ToHaveCountAsync(0);
    }
}
