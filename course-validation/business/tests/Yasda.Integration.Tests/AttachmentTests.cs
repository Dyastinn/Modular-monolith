using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Integration.Tests;

// Files on tickets through the real API: who may add, see and remove them, what is accepted, and how a download is sent.
[Collection("Integration")]
public class AttachmentTests(CustomWebAppFactory factory)
{
    private const string Requester = "requester@yasda.local", Agent = "agent@yasda.local", Lead = "lead@yasda.local", Admin = "admin@yasda.local";

    private sealed record Created(long Id);
    private sealed record Attachment(long Id, string FileName, string ContentType, long SizeBytes, bool IsInternal);
    private sealed record TicketView(List<Attachment> Attachments);
    private sealed record Settings(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText);

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static async Task<long> FileTicket(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/tickets", new { subject = "Printer won't print", message = "It says paper jam." });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    // The file is the request's body, sent as application/octet-stream.
    private static Task<HttpResponseMessage> Upload(HttpClient client, long ticketId, string fileName, byte[] bytes, bool isInternal = false, string contentType = "application/octet-stream")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var address = $"/api/tickets/{ticketId}/attachments?fileName={Uri.EscapeDataString(fileName)}&isInternal={isInternal.ToString().ToLowerInvariant()}";
        return client.PostAsync(address, content);
    }

    private static async Task<long> UploadOk(HttpClient client, long ticketId, string fileName, byte[] bytes, bool isInternal = false)
    {
        var response = await Upload(client, ticketId, fileName, bytes, isInternal);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("code").GetString();
    }

    private static byte[] WordFile()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("[Content_Types].xml");
            zip.CreateEntry("word/document.xml");
        }
        return stream.ToArray();
    }

    // Runs the test with the limits changed, and puts them back, because the tests share one database.
    private async Task WithSettings(Settings during, Func<Task> test)
    {
        var admin = await factory.ClientFor(Admin);
        var before = await admin.GetFromJsonAsync<Settings>("/api/attachment-settings");
        (await admin.PutAsJsonAsync("/api/attachment-settings", during)).EnsureSuccessStatusCode();
        try
        {
            await test();
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/attachment-settings", before)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task A_file_is_added_listed_and_downloaded_with_safe_headers()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var attachmentId = await UploadOk(requester, id, "screenshot.png", Png);

        var ticket = await requester.GetFromJsonAsync<TicketView>($"/api/tickets/{id}");
        ticket!.Attachments.Should().ContainSingle().Which.Should().Be(new Attachment(attachmentId, "screenshot.png", "image/png", Png.Length, false));

        var download = await requester.GetAsync($"/api/tickets/{id}/attachments/{attachmentId}");
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).Should().Equal(Png);
        download.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        download.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        download.Content.Headers.ContentDisposition.FileNameStar.Should().Be("screenshot.png");
        download.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
    }

    [Fact]
    public async Task A_file_is_stored_under_a_generated_name_outside_the_database_and_the_web_root()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        await UploadOk(requester, id, "../../secret name.png", Png);

        var stored = Directory.GetFiles(factory.AttachmentsDirectory);
        stored.Should().NotBeEmpty();
        foreach (var path in stored)
            Guid.TryParseExact(Path.GetFileName(path), "N", out _).Should().BeTrue($"{path} should be named by a generated id");
    }

    [Fact]
    public async Task Only_a_raw_body_is_accepted_not_a_form()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var asText = await Upload(requester, id, "a.png", Png, contentType: "text/plain");
        var asForm = await Upload(requester, id, "a.png", Png, contentType: "multipart/form-data");

        asText.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        asForm.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task A_program_renamed_to_png_is_refused()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var response = await Upload(requester, id, "holiday.png", [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00]);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodeOf(response)).Should().Be("TICKETS-0021");
    }

    [Fact]
    public async Task A_script_is_refused_even_though_it_is_text()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var response = await Upload(requester, id, "run.sh", "echo hello"u8.ToArray());

        (await CodeOf(response)).Should().Be("TICKETS-0021");
    }

    [Fact]
    public async Task A_log_and_a_word_file_are_accepted()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        await UploadOk(requester, id, "error.log", "Could not connect to the VPN"u8.ToArray());
        await UploadOk(requester, id, "report.docx", WordFile());

        var ticket = await requester.GetFromJsonAsync<TicketView>($"/api/tickets/{id}");
        ticket!.Attachments.Select(a => a.FileName).Should().Equal("error.log", "report.docx");
    }

    [Fact]
    public async Task An_empty_file_is_refused()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var response = await Upload(requester, id, "empty.txt", []);

        (await CodeOf(response)).Should().Be("TICKETS-0019");
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused_and_one_at_the_limit_is_not()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);
        var oneMegabyte = 1024 * 1024;

        await WithSettings(new Settings(1, true, true, true, true), async () =>
        {
            var exactly = await Upload(requester, id, "exact.txt", new string('a', oneMegabyte).Select(c => (byte)c).ToArray());
            var over = await Upload(requester, id, "over.txt", new string('a', oneMegabyte + 1).Select(c => (byte)c).ToArray());

            exactly.StatusCode.Should().Be(HttpStatusCode.Created);
            over.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await CodeOf(over)).Should().Be("TICKETS-0020");
        });
    }

    [Fact]
    public async Task A_kind_the_admin_switched_off_is_refused()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        await WithSettings(new Settings(10, AllowImages: false, true, true, true), async () =>
        {
            var response = await Upload(requester, id, "screenshot.png", Png);

            (await CodeOf(response)).Should().Be("TICKETS-0021");
        });
    }

    [Fact]
    public async Task A_ticket_takes_twenty_files_and_no_more()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);
        for (var i = 0; i < 20; i++)
            await UploadOk(requester, id, $"note-{i}.txt", "text"u8.ToArray());

        var response = await Upload(requester, id, "one-too-many.txt", "text"u8.ToArray());

        (await CodeOf(response)).Should().Be("TICKETS-0022");
    }

    [Fact]
    public async Task Another_requester_cannot_see_add_download_or_remove_files_on_the_ticket()
    {
        var requester = await factory.ClientFor(Requester);
        var someoneElse = await factory.ClientFor(await factory.CreateUserAsync(Roles.Requester));
        var id = await FileTicket(requester);
        var attachmentId = await UploadOk(requester, id, "screenshot.png", Png);

        (await Upload(someoneElse, id, "mine.png", Png)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await someoneElse.GetAsync($"/api/tickets/{id}/attachments/{attachmentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await someoneElse.DeleteAsync($"/api/tickets/{id}/attachments/{attachmentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_internal_file_is_hidden_from_the_requester()
    {
        var requester = await factory.ClientFor(Requester);
        var agent = await factory.ClientFor(Agent);
        var id = await FileTicket(requester);
        var internalId = await UploadOk(agent, id, "diagnosis.log", "fuser again"u8.ToArray(), isInternal: true);

        var asRequester = await requester.GetFromJsonAsync<TicketView>($"/api/tickets/{id}");
        var asAgent = await agent.GetFromJsonAsync<TicketView>($"/api/tickets/{id}");

        asRequester!.Attachments.Should().BeEmpty();
        asAgent!.Attachments.Should().ContainSingle(a => a.IsInternal);
        (await requester.GetAsync($"/api/tickets/{id}/attachments/{internalId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await requester.DeleteAsync($"/api/tickets/{id}/attachments/{internalId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_requester_cannot_add_an_internal_file()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var response = await Upload(requester, id, "a.png", Png, isInternal: true);

        (await CodeOf(response)).Should().Be("TICKETS-0023");
    }

    [Fact]
    public async Task Only_the_one_who_added_a_file_or_a_team_lead_can_remove_it()
    {
        var requester = await factory.ClientFor(Requester);
        var agent = await factory.ClientFor(Agent);
        var lead = await factory.ClientFor(Lead);
        var id = await FileTicket(requester);
        var first = await UploadOk(requester, id, "first.png", Png);
        var second = await UploadOk(requester, id, "second.png", Png);

        var byAgent = await agent.DeleteAsync($"/api/tickets/{id}/attachments/{first}");
        var byLead = await lead.DeleteAsync($"/api/tickets/{id}/attachments/{first}");
        var byOwner = await requester.DeleteAsync($"/api/tickets/{id}/attachments/{second}");

        (await CodeOf(byAgent)).Should().Be("TICKETS-0024");
        byLead.StatusCode.Should().Be(HttpStatusCode.NoContent);
        byOwner.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await requester.GetFromJsonAsync<TicketView>($"/api/tickets/{id}"))!.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task Removing_a_file_deletes_it_from_the_folder_too()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);
        var before = Directory.GetFiles(factory.AttachmentsDirectory).Length;
        var attachmentId = await UploadOk(requester, id, "temporary.png", Png);
        Directory.GetFiles(factory.AttachmentsDirectory).Length.Should().Be(before + 1);

        (await requester.DeleteAsync($"/api/tickets/{id}/attachments/{attachmentId}")).EnsureSuccessStatusCode();

        Directory.GetFiles(factory.AttachmentsDirectory).Length.Should().Be(before);
    }

    [Fact]
    public async Task A_file_without_a_name_is_a_bad_request()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var response = await Upload(requester, id, "", Png);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Everyone_signed_in_can_read_the_limits_but_only_an_admin_changes_them()
    {
        var requester = await factory.ClientFor(Requester);
        var lead = await factory.ClientFor(Lead);

        var read = await requester.GetFromJsonAsync<Settings>("/api/attachment-settings");
        var change = await lead.PutAsJsonAsync("/api/attachment-settings", new Settings(5, true, true, true, true));
        var tooBig = await (await factory.ClientFor(Admin)).PutAsJsonAsync("/api/attachment-settings", new Settings(26, true, true, true, true));

        read!.MaxSizeMb.Should().BeInRange(1, 25);
        change.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        tooBig.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Signed_out_nobody_gets_a_file()
    {
        var response = await factory.CreateClient().GetAsync("/api/tickets/1/attachments/1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
