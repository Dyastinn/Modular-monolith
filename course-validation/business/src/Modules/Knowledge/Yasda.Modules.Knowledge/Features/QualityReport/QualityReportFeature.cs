using System.Text;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Knowledge.Features;

internal sealed record QualityQuery(string? Format = null);

internal sealed record QualityRow(long Id, string Title, string Visibility, long HelpfulVotes, long UnhelpfulVotes, DateTime? ReviewedUtc, bool ReviewDue)
{
    public double? HelpfulPercent
    {
        get
        {
            var votes = HelpfulVotes + UnhelpfulVotes;
            if (votes == 0) return null;
            return Math.Round(HelpfulVotes * 100.0 / votes, 1);
        }
    }
}

internal sealed class QualityReportHandler(IDbConnectionFactory connections, TimeProvider time)
{
    public async Task<IReadOnlyList<QualityRow>> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<QualityRow>(new CommandDefinition(
            "SELECT * FROM knowledge.report_quality(@Now)", new { Now = time.GetUtcNow().UtcDateTime }, cancellationToken: ct));
        return rows.ToList();
    }
}

internal static class QualityReportEndpoint
{
    // KbEditors and Admins, who keep the articles in shape. JSON for the screen, or a CSV file (?format=csv).
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/kb/reports/quality", async Task<Results<Ok<IReadOnlyList<QualityRow>>, FileContentHttpResult>> (
            [AsParameters] QualityQuery query, QualityReportHandler handler, CancellationToken ct) =>
        {
            var rows = await handler.HandleAsync(ct);
            if (query.Format != "csv") return TypedResults.Ok(rows);

            var csv = Csv.Build(
                ["Article", "Title", "Who can read it", "Helpful", "Not helpful", "Helpful %", "Last reviewed", "Review due"],
                rows.Select(r => new object?[] { r.Id, r.Title, r.Visibility, r.HelpfulVotes, r.UnhelpfulVotes, r.HelpfulPercent, r.ReviewedUtc, r.ReviewDue }));
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
            return TypedResults.File(bytes, "text/csv; charset=utf-8", "article-quality.csv");
        })
        .RequireAuthorization(policy => policy.RequireRole(KnowledgeRoles.Editors));
    }
}
