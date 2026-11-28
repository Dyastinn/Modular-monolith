using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal static class ReportsEndpoints
{
    // Team leads see their own teams' numbers and Admins everyone's. Each report answers JSON for the screen, or a CSV file when asked
    // (?format=csv): the same rows, one column each.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/reports/sla-compliance", async Task<Results<Ok<IReadOnlyList<ComplianceRow>>, FileContentHttpResult>> (
            [AsParameters] ReportQuery query, SlaComplianceReportHandler handler, CancellationToken ct) =>
        {
            var rows = await handler.HandleAsync(query, ct);
            if (query.Format != "csv") return TypedResults.Ok(rows);

            var csv = Csv.Build(
                ["Team", "Category", "Priority", "Tickets", "Response measured", "Response met", "Response met %", "Resolution measured", "Resolution met", "Resolution met %"],
                rows.Select(r => new object?[] { r.TeamName, r.CategoryName, r.Priority, r.Tickets, r.ResponseMeasured, r.ResponseMet, r.ResponseMetPercent,
                    r.ResolutionMeasured, r.ResolutionMet, r.ResolutionMetPercent }));
            return CsvFile(csv, "sla-compliance.csv");
        })
        .RequireAuthorization(policy => policy.RequireRole(TicketRoles.Leads));

        app.MapGet("/reports/times", async Task<Results<Ok<IReadOnlyList<TimesRow>>, FileContentHttpResult>> (
            [AsParameters] ReportQuery query, TimesReportHandler handler, CancellationToken ct) =>
        {
            var rows = await handler.HandleAsync(query, ct);
            if (query.Format != "csv") return TypedResults.Ok(rows);

            var csv = Csv.Build(
                ["Team", "Priority", "Answered", "Response median (min)", "Response 90th percentile (min)", "Resolved", "Resolve median (min)", "Resolve 90th percentile (min)"],
                rows.Select(r => new object?[] { r.TeamName, r.Priority, r.Answered, r.ResponseMedian, r.ResponseP90, r.Resolved, r.ResolveMedian, r.ResolveP90 }));
            return CsvFile(csv, "times.csv");
        })
        .RequireAuthorization(policy => policy.RequireRole(TicketRoles.Leads));

        app.MapGet("/reports/volume", async Task<Results<Ok<IReadOnlyList<VolumeRow>>, FileContentHttpResult>> (
            [AsParameters] ReportQuery query, VolumeReportHandler handler, CancellationToken ct) =>
        {
            var rows = await handler.HandleAsync(query, ct);
            if (query.Format != "csv") return TypedResults.Ok(rows);

            var csv = Csv.Build(
                ["Week starting", "Team", "Category", "Filed", "Resolved", "Open at the end of the week"],
                rows.Select(r => new object?[] { r.WeekStart, r.TeamName, r.CategoryName, r.Created, r.Resolved, r.Backlog }));
            return CsvFile(csv, "volume.csv");
        })
        .RequireAuthorization(policy => policy.RequireRole(TicketRoles.Leads));

        app.MapGet("/reports/breached", async Task<Results<Ok<IReadOnlyList<BreachedRow>>, FileContentHttpResult>> (
            [AsParameters] ReportQuery query, BreachedReportHandler handler, CancellationToken ct) =>
        {
            var rows = await handler.HandleAsync(query, ct);
            if (query.Format != "csv") return TypedResults.Ok(rows);

            var csv = Csv.Build(
                ["Ticket", "Subject", "Team", "Category", "Priority", "Status", "Filed", "Response due", "Response missed", "Resolve due", "Resolve missed"],
                rows.Select(r => new object?[] { r.Id, r.Subject, r.TeamName, r.CategoryName, r.Priority, r.Status, r.CreatedUtc, r.ResponseDueUtc,
                    r.ResponseBreached, r.ResolveDueUtc, r.ResolveBreached }));
            return CsvFile(csv, "breached.csv");
        })
        .RequireAuthorization(policy => policy.RequireRole(TicketRoles.Leads));
    }

    // A download, never shown in the page. The bytes are UTF-8 with a mark at the start, so Excel reads accents (Peña) correctly.
    private static FileContentHttpResult CsvFile(string csv, string fileName)
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return TypedResults.File(bytes, "text/csv; charset=utf-8", fileName);
    }
}
