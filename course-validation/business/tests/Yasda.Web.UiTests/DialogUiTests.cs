using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

// The two popups every change goes through: the question before it and the result after it.
public sealed class DialogUiTests : UiTest
{
    private static async Task OpenRita(IPage page)
    {
        await page.GotoAsync("/users?search=Rita");
        await page.GetByRole(AriaRole.Link, new() { Name = "Rita Cruz" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rita Cruz" })).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task Escape_answers_no_and_nothing_changes()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenRita(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Expect(Asking(page, "Disable Rita Cruz?")).ToContainTextAsync("They can't sign in");
        await page.Keyboard.PressAsync("Escape");

        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(page.GetByText("This account can sign in.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task The_question_cannot_be_skipped_and_Enter_says_yes()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenRita(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Expect(Asking(page, "Disable Rita Cruz?")).ToBeVisibleAsync();
        await Expect(Asking(page, "Disable Rita Cruz?").GetByRole(AriaRole.Button, new() { Name = "Disable" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");

        await Said(page, "Disabled.");
        await Expect(page.GetByText("Status: Disabled")).ToBeVisibleAsync();

        // Put her back, so the next run finds the account as it was.
        await page.GetByRole(AriaRole.Button, new() { Name = "Enable" }).ClickAsync();
        await Confirm(page);
        await Said(page, "Enabled.");
    }

    [UiFact]
    public async Task A_result_says_Success_and_Enter_closes_it()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenSetting(page, "Attachments");

        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Confirm(page);

        var result = page.GetByRole(AriaRole.Alertdialog);
        await Expect(result.GetByRole(AriaRole.Heading, new() { Name = "Success" })).ToBeVisibleAsync();
        await Expect(result.GetByRole(AriaRole.Button, new() { Name = "OK" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");

        await Expect(result).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task A_change_that_did_not_happen_is_a_Warning_and_a_refusal_is_an_Error()
    {
        var page = await SignIn("agent@yasda.local");
        await page.GotoAsync("/tickets?search=" + Uri.EscapeDataString("Printer on the 3rd floor"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Printer on the 3rd floor won't print" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Printer on the 3rd floor won't print" })).ToBeVisibleAsync();

        // Choosing the priority it already has is explained, not sent.
        var priority = page.GetByLabel("Priority", new() { Exact = true });
        await priority.SelectOptionAsync(await priority.InputValueAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Change priority" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Heading, new() { Name = "Warning" })).ToBeVisibleAsync();
        await Said(page, "is already");

        // An admin may not disable their own account: the API refuses, and that is an Error.
        var admin = await SignIn("admin@yasda.local");
        await admin.GotoAsync("/users?search=admin%40yasda.local");
        await admin.GetByRole(AriaRole.Link, new() { Name = "Ada Mendoza" }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Confirm(admin);
        await Expect(admin.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Heading, new() { Name = "Error" })).ToBeVisibleAsync();
    }
}
