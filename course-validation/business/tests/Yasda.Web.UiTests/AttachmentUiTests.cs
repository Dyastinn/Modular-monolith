using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class AttachmentUiTests : UiTest
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static FilePayload File(string name, byte[] bytes) => new() { Name = name, MimeType = "application/octet-stream", Buffer = bytes };

    // Files a ticket through the form, as a requester would, and returns the page of the ticket.
    private async Task<IPage> FileTicket(string subject)
    {
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync(subject);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync("It shows paper jam, but there's no paper stuck.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = subject })).ToBeVisibleAsync();
        return page;
    }

    [UiFact]
    public async Task A_requester_attaches_a_file_sees_it_listed_and_removes_it_after_confirming()
    {
        var page = await FileTicket("Printer shows an error code");

        await page.GetByLabel("Attach a file").SetInputFilesAsync(File("screenshot.png", Png));
        await Expect(StatusSaying(page, "File added.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove screenshot.png" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("It can't be brought back.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Not yet" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove screenshot.png" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Yes, remove screenshot.png" }).ClickAsync();
        await Expect(StatusSaying(page, "File removed.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task A_file_that_is_not_what_its_name_says_is_refused_with_its_code()
    {
        var page = await FileTicket("Printer shows another error code");

        await page.GetByLabel("Attach a file").SetInputFilesAsync(File("holiday.png", [0x4D, 0x5A, 0x90, 0x00, 0x03]));

        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That kind of file isn't accepted");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "holiday.png" })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task An_internal_file_is_seen_by_staff_and_not_by_the_requester()
    {
        var requester = await FileTicket("Printer shows a third error code");
        var address = new Uri(requester.Url).PathAndQuery;

        var agent = await SignIn("agent@yasda.local");
        await agent.GotoAsync(address);
        await agent.GetByLabel("Internal file: only staff will see it").CheckAsync();
        await agent.GetByLabel("Attach a file").SetInputFilesAsync(File("diagnosis.log", "fuser again"u8.ToArray()));
        await Expect(agent.GetByRole(AriaRole.Link, new() { Name = "diagnosis.log" })).ToBeVisibleAsync();
        await Expect(agent.GetByText("Internal:")).ToBeVisibleAsync();

        await requester.ReloadAsync();
        await Expect(requester.GetByRole(AriaRole.Heading, new() { Name = "Files" })).ToBeVisibleAsync();
        await Expect(requester.GetByRole(AriaRole.Link, new() { Name = "diagnosis.log" })).ToHaveCountAsync(0);
        await Expect(requester.GetByLabel("Internal file: only staff will see it")).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task An_admin_lowers_the_limit_and_switches_a_kind_off()
    {
        var admin = await SignIn("admin@yasda.local");
        await MainNav(admin).GetByRole(AriaRole.Link, new() { Name = "Attachments" }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "Attachments" })).ToBeVisibleAsync();

        await admin.GetByLabel("Largest file, in MB").FillAsync("3");
        await admin.GetByLabel("PDF documents").UncheckAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(StatusSaying(admin, "Saved.")).ToBeVisibleAsync();

        var page = await FileTicket("Printer shows a fourth error code");
        await Expect(page.GetByText("Up to 3 MB: images, Word, Excel and PowerPoint files, text files")).ToBeVisibleAsync();

        // Put the limits back for the tests that follow.
        await admin.GetByLabel("Largest file, in MB").FillAsync("10");
        await admin.GetByLabel("PDF documents").CheckAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(StatusSaying(admin, "Saved.")).ToBeVisibleAsync();
    }

    // A requester attaches while filing: the files wait in the form, can be taken back, and go to the ticket once it exists.
    [UiFact]
    public async Task A_requester_attaches_files_while_filing_a_ticket_and_can_take_one_back()
    {
        var subject = $"Printer jam with a photo {Guid.NewGuid():N}";
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync(subject);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync("The paper folds in the middle.");

        // Two separate choices: the second adds to the list, it does not replace it.
        await page.GetByLabel("Attach files").SetInputFilesAsync(File("screenshot.png", Png));
        var list = page.GetByRole(AriaRole.List, new() { Name = "Files to attach" });
        await Expect(list.GetByText("screenshot.png")).ToBeVisibleAsync();
        await page.GetByLabel("Attach files").SetInputFilesAsync(File("error.log", "Paper jam in tray 2"u8.ToArray()));
        await Expect(list.GetByText("error.log")).ToBeVisibleAsync();
        await Expect(list.GetByText("screenshot.png")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove error.log" }).ClickAsync();
        await Expect(list.GetByText("error.log")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = subject })).ToBeVisibleAsync();
        await Expect(StatusSaying(page, "Ticket sent with 1 file.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "error.log" })).ToHaveCountAsync(0);
    }

    // A refused file does not undo the ticket: it is sent, and the person is told which file did not go.
    [UiFact]
    public async Task A_refused_file_still_sends_the_ticket_and_names_the_file()
    {
        var subject = $"Holiday photos {Guid.NewGuid():N}";
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync(subject);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync("See the attached files.");

        await page.GetByLabel("Attach files").SetInputFilesAsync([File("good.png", Png), File("holiday.png", [0x4D, 0x5A, 0x90, 0x00, 0x03])]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = subject })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("these files could not be attached: holiday.png");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "good.png" })).ToBeVisibleAsync();
    }
}
