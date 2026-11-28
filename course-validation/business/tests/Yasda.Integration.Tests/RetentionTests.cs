using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AwesomeAssertions;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Yasda.Modules.Tickets.Features;

namespace Yasda.Integration.Tests;

// The retention rule through the real API, database and files: an Admin switches it on, and a ticket over for long enough is deleted
// with its messages, its files and its SLA clock, while a newer or still-open ticket is left alone. Like the other rule tests it moves
// dates into the past in the database and always switches the rule off again.
[Collection("Integration")]
public class RetentionTests(CustomWebAppFactory factory)
{
    private const string Admin = "admin@yasda.local", Agent = "agent@yasda.local", Requester = "requester@yasda.local";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private sealed record Created(long Id);

    private async Task SetRetention(int? days)
    {
        var admin = await factory.ClientFor(Admin);
        var response = await admin.PutAsJsonAsync("/api/automation", new { deleteClosedAfterDays = days });
        response.EnsureSuccessStatusCode();
    }

    private async Task<AutomationResult> RunRules()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TicketAutomationRunner>().RunAsync(CancellationToken.None);
    }

    // A ticket with one file on it, closed and then moved into the past.
    private async Task<long> ClosedTicketWithAFile(int closedDaysAgo)
    {
        var requester = await factory.ClientFor(Requester);
        var agent = await factory.ClientFor(Agent);
        var created = await requester.PostAsJsonAsync("/api/tickets", new { subject = $"Old {Guid.NewGuid():N}", message = "Please help.", priority = "Low" });
        var id = (await created.Content.ReadFromJsonAsync<Created>())!.Id;

        var content = new ByteArrayContent(Png);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        (await requester.PostAsync($"/api/tickets/{id}/attachments?fileName=screenshot.png", content)).EnsureSuccessStatusCode();

        (await agent.PostAsync($"/api/tickets/{id}/take", null)).EnsureSuccessStatusCode();
        (await agent.PostAsync($"/api/tickets/{id}/resolve", null)).EnsureSuccessStatusCode();
        (await agent.PostAsync($"/api/tickets/{id}/close", null)).EnsureSuccessStatusCode();
        await Waiting.OutboxesAreDrainedAsync(factory.OpenDatabase());
        await using var conn = factory.OpenDatabase();
        await conn.ExecuteAsync("UPDATE tickets.ticket SET closed_utc = now() - make_interval(days => @days) WHERE id = @id", new { id, days = closedDaysAgo });
        return id;
    }

    private async Task<bool> RowExists(string table, string column, long id)
    {
        await using var conn = factory.OpenDatabase();
        return await conn.ExecuteScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM {table} WHERE {column} = @id)", new { id });
    }

    [Fact]
    public async Task With_the_rule_off_an_old_closed_ticket_stays()
    {
        var id = await ClosedTicketWithAFile(closedDaysAgo: 4000);

        var result = await RunRules();

        result.Deleted.Should().Be(0);
        (await RowExists("tickets.ticket", "id", id)).Should().BeTrue();
    }

    [Fact]
    public async Task An_old_closed_ticket_is_deleted_with_its_messages_files_and_clock_and_a_newer_one_is_kept()
    {
        var old = await ClosedTicketWithAFile(closedDaysAgo: 800);
        var recent = await ClosedTicketWithAFile(closedDaysAgo: 100);
        var filesBefore = Directory.GetFiles(factory.AttachmentsDirectory).Length;
        try
        {
            await SetRetention(730);

            var result = await RunRules();

            result.Deleted.Should().BeGreaterThanOrEqualTo(1);
            (await RowExists("tickets.ticket", "id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_message", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_attachment", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket_sla", "ticket_id", old)).Should().BeFalse();
            (await RowExists("tickets.ticket", "id", recent)).Should().BeTrue();
            Directory.GetFiles(factory.AttachmentsDirectory).Length.Should().BeLessThan(filesBefore, "the old ticket's file goes with it");
            await Waiting.OutboxesAreDrainedAsync(factory.OpenDatabase());
            (await Waiting.Eventually(async () => await RowExists("sla.sla_clock", "ticket_id", old), exists => !exists)).Should().BeFalse("its SLA clock goes too");
        }
        finally
        {
            await SetRetention(null);
        }
    }

    [Fact]
    public async Task A_ticket_that_is_still_open_is_never_deleted_however_old()
    {
        var agent = await factory.ClientFor(Agent);
        var requester = await factory.ClientFor(Requester);
        var created = await requester.PostAsJsonAsync("/api/tickets", new { subject = $"Still open {Guid.NewGuid():N}", message = "Please help.", priority = "Low" });
        var id = (await created.Content.ReadFromJsonAsync<Created>())!.Id;
        (await agent.PostAsync($"/api/tickets/{id}/take", null)).EnsureSuccessStatusCode();
        await using (var conn = factory.OpenDatabase())
            await conn.ExecuteAsync("UPDATE tickets.ticket SET created_utc = now() - interval '4000 days', updated_utc = now() - interval '4000 days' WHERE id = @id", new { id });
        try
        {
            await SetRetention(30);

            await RunRules();

            (await RowExists("tickets.ticket", "id", id)).Should().BeTrue();
        }
        finally
        {
            await SetRetention(null);
        }
    }

    [Fact]
    public async Task The_retention_days_have_a_sensible_range()
    {
        var admin = await factory.ClientFor(Admin);

        (await admin.PutAsJsonAsync("/api/automation", new { deleteClosedAfterDays = 5 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync("/api/automation", new { deleteClosedAfterDays = 4000 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync("/api/automation", new { deleteClosedAfterDays = 30 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await SetRetention(null);
    }
}
