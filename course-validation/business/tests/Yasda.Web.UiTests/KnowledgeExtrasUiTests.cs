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
        await Expect(StatusSaying(page, "Thanks for letting us know.")).ToBeVisibleAsync();
        await Expect(page.GetByText("You answered: it helped.")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "No, it didn't" }).ClickAsync();
        await Expect(page.GetByText("You answered: it didn't help.")).ToBeVisibleAsync();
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
        await author.GetByLabel("Tags").FillAsync("Printers, New-Hire, printers");
        await author.GetByRole(AriaRole.Button, new() { Name = "Save draft" }).ClickAsync();
        await Expect(author.GetByText("Tags: printers, new-hire")).ToBeVisibleAsync();
        await author.GetByRole(AriaRole.Button, new() { Name = "Submit for review" }).ClickAsync();
        await Expect(StatusSaying(author, "Sent for review.")).ToBeVisibleAsync();
        var address = new Uri(author.Url).PathAndQuery;

        var editor = await SignIn("editor@yasda.local");
        await editor.GotoAsync(address);
        await editor.GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
        await Expect(StatusSaying(editor, "Published.")).ToBeVisibleAsync();
        await editor.GetByRole(AriaRole.Button, new() { Name = "Mark as reviewed" }).ClickAsync();
        await Expect(StatusSaying(editor, "Marked as reviewed.")).ToBeVisibleAsync();
        await Expect(editor.GetByRole(AriaRole.Cell, new() { Name = "Confirmed the article is still right" })).ToBeVisibleAsync();
        await Expect(editor.GetByText("Readers' answers to \"Was this helpful?\": 0 yes, 0 no.")).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task An_admin_switches_article_reviews_on_and_off()
    {
        var admin = await SignIn("admin@yasda.local");
        await MainNav(admin).GetByRole(AriaRole.Link, new() { Name = "Article reviews" }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "Article reviews" })).ToBeVisibleAsync();

        await admin.GetByLabel("Flag articles that have not been reviewed for a while").CheckAsync();
        await admin.GetByLabel("Months without a review").FillAsync("3");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(StatusSaying(admin, "Saved.")).ToBeVisibleAsync();
        await Expect(admin.GetByLabel("Months without a review")).ToHaveValueAsync("3");

        await admin.GetByLabel("Flag articles that have not been reviewed for a while").UncheckAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(StatusSaying(admin, "Saved.")).ToBeVisibleAsync();
        await Expect(admin.GetByLabel("Months without a review")).ToHaveCountAsync(0);
    }
}
