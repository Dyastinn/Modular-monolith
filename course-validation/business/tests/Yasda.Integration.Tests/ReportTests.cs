using System.Net;
using System.Net.Http.Json;
using System.Text;
using AwesomeAssertions;

namespace Yasda.Integration.Tests;

// The reports through the real API and database: who may read them, whose tickets each reader gets, and that the numbers count what
// really happened (an answered ticket is measured and met, a CSV file is a file).
[Collection("Integration")]
public class ReportTests(CustomWebAppFactory factory)
{
    private const string Requester = "requester@yasda.local", Agent = "agent@yasda.local", Lead = "lead@yasda.local", Admin = "admin@yasda.local",
        KbEditor = "editor@yasda.local";

    private sealed record Created(long Id);
    private sealed record Compliance(string TeamName, string CategoryName, string Priority, long Tickets, long ResponseMeasured, long ResponseMet,
        long ResolutionMeasured, long ResolutionMet, double? ResponseMetPercent);
    private sealed record Times(string TeamName, string Priority, long Answered, double? ResponseMedian, double? ResponseP90, long Resolved, double? ResolveMedian);
    private sealed record Volume(string WeekStart, string TeamName, string CategoryName, long Created, long Resolved, long Backlog);
    private sealed record Breached(long Id, string Subject, string TeamName, bool ResponseBreached, bool ResolveBreached);
    private sealed record Quality(long Id, string Title, long HelpfulVotes, long UnhelpfulVotes, double? HelpfulPercent);

    // A team of its own with a category routed to it, and one ticket filed in that category. Nobody from the seed is in the team.
    private async Task<(string TeamName, long TicketId)> TicketInANewTeam(HttpClient requester, string priority = "Normal", string? subject = null)
    {
        var admin = await factory.ClientFor(Admin);
        var lead = await factory.ClientFor(Lead);
        var teamName = $"Team {Guid.NewGuid():N}";
        var team = await admin.PostAsJsonAsync("/api/teams", new { name = teamName });
        var teamId = (await team.Content.ReadFromJsonAsync<Created>())!.Id;
        var category = await lead.PostAsJsonAsync("/api/categories", new { name = $"Category {Guid.NewGuid():N}", teamId });
        var categoryId = (await category.Content.ReadFromJsonAsync<Created>())!.Id;

        var ticket = await requester.PostAsJsonAsync("/api/tickets", new { subject = subject ?? "Report me", message = "Details.", priority, categoryId });
        ticket.StatusCode.Should().Be(HttpStatusCode.Created);
        return (teamName, (await ticket.Content.ReadFromJsonAsync<Created>())!.Id);
    }

    private async Task<List<T>> Report<T>(string email, string address)
    {
        var client = await factory.ClientFor(email);
        return (await client.GetFromJsonAsync<List<T>>(address))!;
    }

    // ---- Who may read them ----

    [Theory]
    [InlineData("/api/reports/sla-compliance")]
    [InlineData("/api/reports/times")]
    [InlineData("/api/reports/volume")]
    [InlineData("/api/reports/breached")]
    public async Task Only_team_leads_and_admins_read_a_ticket_report(string address)
    {
        (await (await factory.ClientFor(Requester)).GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await factory.ClientFor(Agent)).GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await factory.ClientFor(KbEditor)).GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await factory.ClientFor(Lead)).GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await factory.ClientFor(Admin)).GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.CreateClient().GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_team_lead_sees_only_their_own_teams_and_an_admin_sees_every_team()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, _) = await TicketInANewTeam(requester);
        await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"), rows => rows.Any(r => r.TeamName == teamName));

        var asAdmin = await Report<Compliance>(Admin, "/api/reports/sla-compliance");
        var asLead = await Report<Compliance>(Lead, "/api/reports/sla-compliance");

        asAdmin.Should().Contain(r => r.TeamName == teamName);
        asLead.Should().NotContain(r => r.TeamName == teamName);
    }

    // ---- The numbers ----

    [Fact]
    public async Task A_ticket_answered_and_resolved_in_time_is_measured_and_met()
    {
        var requester = await factory.ClientFor(Requester);
        var admin = await factory.ClientFor(Admin);
        var (teamName, id) = await TicketInANewTeam(requester, priority: "Low");
        (await admin.PostAsync($"/api/tickets/{id}/take", null)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/tickets/{id}/replies", new { body = "On it." })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/tickets/{id}/resolve", null)).EnsureSuccessStatusCode();

        var rows = await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"),
            r => r.Any(x => x.TeamName == teamName && x.ResolutionMeasured == 1));

        var row = rows.Single(r => r.TeamName == teamName);
        row.Priority.Should().Be("Low");
        row.Tickets.Should().Be(1);
        row.ResponseMeasured.Should().Be(1);
        row.ResponseMet.Should().Be(1);
        row.ResolutionMet.Should().Be(1);
        row.ResponseMetPercent.Should().Be(100);
    }

    [Fact]
    public async Task A_ticket_nobody_answered_is_counted_but_not_measured()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, _) = await TicketInANewTeam(requester);

        var rows = await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"), r => r.Any(x => x.TeamName == teamName));

        var row = rows.Single(r => r.TeamName == teamName);
        row.Tickets.Should().Be(1);
        row.ResponseMeasured.Should().Be(0);
        row.ResponseMetPercent.Should().BeNull();
    }

    [Fact]
    public async Task A_cancelled_ticket_is_not_counted()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, id) = await TicketInANewTeam(requester);
        (await requester.PostAsJsonAsync($"/api/tickets/{id}/cancel", new { reason = "Duplicate" })).EnsureSuccessStatusCode();
        await Waiting.OutboxesAreDrainedAsync(factory.OpenDatabase());

        var rows = await Report<Compliance>(Admin, "/api/reports/sla-compliance");

        rows.Should().NotContain(r => r.TeamName == teamName);
    }

    [Fact]
    public async Task The_time_to_answer_is_reported_in_open_minutes_with_a_median()
    {
        var requester = await factory.ClientFor(Requester);
        var admin = await factory.ClientFor(Admin);
        var (teamName, id) = await TicketInANewTeam(requester, priority: "High");
        (await admin.PostAsJsonAsync($"/api/tickets/{id}/replies", new { body = "Looking." })).EnsureSuccessStatusCode();

        var rows = await Waiting.Eventually(async () => await Report<Times>(Admin, "/api/reports/times"),
            r => r.Any(x => x.TeamName == teamName && x.Answered == 1));

        var row = rows.Single(r => r.TeamName == teamName);
        row.Priority.Should().Be("High");
        row.ResponseMedian.Should().BeGreaterThanOrEqualTo(0);
        row.ResponseP90.Should().BeGreaterThanOrEqualTo(row.ResponseMedian!.Value);
        row.Resolved.Should().Be(0);
        row.ResolveMedian.Should().BeNull();
    }

    [Fact]
    public async Task The_volume_report_counts_filed_resolved_and_still_open_by_week()
    {
        var requester = await factory.ClientFor(Requester);
        var admin = await factory.ClientFor(Admin);
        var (teamName, first) = await TicketInANewTeam(requester);
        (await admin.PostAsync($"/api/tickets/{first}/take", null)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/tickets/{first}/replies", new { body = "Done." })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/tickets/{first}/resolve", null)).EnsureSuccessStatusCode();

        var rows = (await Report<Volume>(Admin, "/api/reports/volume")).Where(r => r.TeamName == teamName).ToList();

        rows.Should().ContainSingle();
        rows[0].Created.Should().Be(1);
        rows[0].Resolved.Should().Be(1);
        rows[0].Backlog.Should().Be(0);
    }

    [Fact]
    public async Task A_ticket_that_is_still_open_is_in_the_backlog_of_its_week()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, _) = await TicketInANewTeam(requester);

        var rows = (await Report<Volume>(Admin, "/api/reports/volume")).Where(r => r.TeamName == teamName).ToList();

        rows.Should().ContainSingle();
        rows[0].Created.Should().Be(1);
        rows[0].Backlog.Should().Be(1);
    }

    [Fact]
    public async Task A_range_in_the_past_is_empty_and_a_range_of_today_holds_todays_ticket()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, _) = await TicketInANewTeam(requester);
        await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"), r => r.Any(x => x.TeamName == teamName));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var old = await Report<Compliance>(Admin, "/api/reports/sla-compliance?from=2020-01-01&to=2020-01-31");
        var recent = await Report<Compliance>(Admin, $"/api/reports/sla-compliance?from={today.AddDays(-1):yyyy-MM-dd}&to={today.AddDays(1):yyyy-MM-dd}");

        old.Should().BeEmpty();
        recent.Should().Contain(r => r.TeamName == teamName);
    }

    [Fact]
    public async Task A_ticket_past_its_response_deadline_is_on_the_breached_list_and_one_in_time_is_not()
    {
        var requester = await factory.ClientFor(Requester);
        var (lateTeam, late) = await TicketInANewTeam(requester, subject: "=Not a formula");
        var (_, inTime) = await TicketInANewTeam(requester);
        await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"), r => r.Any(x => x.TeamName == lateTeam));
        await using (var conn = factory.OpenDatabase())
        {
            // The deadline passed an hour ago: the same state a ticket nobody answered would be in after a day.
            await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE tickets.ticket_sla SET response_due_utc = now() - interval '1 hour' WHERE ticket_id = @Id", new { Id = late });
        }

        var rows = await Report<Breached>(Admin, "/api/reports/breached");
        var csv = await (await (await factory.ClientFor(Admin)).GetAsync("/api/reports/breached?format=csv")).Content.ReadAsStringAsync();

        var row = rows.Single(b => b.Id == late);
        row.ResponseBreached.Should().BeTrue();
        row.TeamName.Should().Be(lateTeam);
        rows.Should().NotContain(b => b.Id == inTime);
        csv.Should().Contain("'=Not a formula");
    }

    // ---- Asking for the wrong thing, and files ----

    [Theory]
    [InlineData("from=2026-11-10&to=2026-11-01")]
    [InlineData("from=2024-01-01&to=2026-01-01")]
    [InlineData("format=xml")]
    [InlineData("from=notadate")]
    public async Task A_bad_range_or_format_is_a_bad_request(string query)
    {
        var admin = await factory.ClientFor(Admin);

        var response = await admin.GetAsync($"/api/reports/volume?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_report_can_be_downloaded_as_a_csv_file()
    {
        var requester = await factory.ClientFor(Requester);
        var (teamName, _) = await TicketInANewTeam(requester);
        await Waiting.Eventually(async () => await Report<Compliance>(Admin, "/api/reports/sla-compliance"), r => r.Any(x => x.TeamName == teamName));
        var admin = await factory.ClientFor(Admin);

        var response = await admin.GetAsync("/api/reports/sla-compliance?format=csv");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        response.Content.Headers.ContentDisposition.FileName.Should().Be("sla-compliance.csv");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var text = Encoding.UTF8.GetString(bytes);
        text.Should().Contain("Team,Category,Priority,Tickets").And.Contain(teamName);
    }

    // ---- Knowledge base quality ----

    [Fact]
    public async Task The_article_quality_report_lists_votes_and_is_for_editors_and_admins_only()
    {
        var author = await factory.ClientFor(Agent);
        var editor = await factory.ClientFor(KbEditor);
        var title = KnowledgeApi.UniqueTitle("Quality");
        var id = await KnowledgeApi.CreatePublishedAsync(author, editor, title);
        var requester = await factory.ClientFor(Requester);
        (await requester.PutAsJsonAsync($"/api/kb/articles/{id}/vote", new { helpful = true })).EnsureSuccessStatusCode();
        (await (await factory.ClientFor(await factory.CreateUserAsync("Requester"))).PutAsJsonAsync($"/api/kb/articles/{id}/vote", new { helpful = false })).EnsureSuccessStatusCode();

        var asEditor = await editor.GetFromJsonAsync<List<Quality>>("/api/kb/reports/quality");
        var asAgent = await author.GetAsync("/api/kb/reports/quality");
        var csv = await editor.GetAsync("/api/kb/reports/quality?format=csv");

        var row = asEditor!.Single(a => a.Id == id);
        row.HelpfulVotes.Should().Be(1);
        row.UnhelpfulVotes.Should().Be(1);
        row.HelpfulPercent.Should().Be(50);
        asAgent.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        csv.Content.Headers.ContentDisposition!.FileName.Should().Be("article-quality.csv");
    }
}
