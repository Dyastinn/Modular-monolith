using Dapper;
using FluentValidation;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

// The days a report covers, in the company's time zone. Without them: the last 30 days, today included. Format "csv" asks for a file.
internal sealed record ReportQuery(DateOnly? From = null, DateOnly? To = null, string? Format = null);

internal sealed class ReportQueryValidator : AbstractValidator<ReportQuery>
{
    private const int MostDays = 366;

    public ReportQueryValidator()
    {
        RuleFor(x => x.Format).Must(f => f is null or "csv").WithMessage("Format is \"csv\" or empty.");
        RuleFor(x => x).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("The first day can't be after the last day.");
        RuleFor(x => x).Must(q => q.From is null || q.To is null || q.To.Value.DayNumber - q.From.Value.DayNumber < MostDays)
            .WithMessage("A report covers at most a year.");
    }
}

// What every report needs first: which days, and whose tickets. A team lead's reports cover their own teams only; an Admin's cover every team.
internal sealed class ReportScope(ICurrentUser currentUser, ITeamDirectory teams, TimeProvider time)
{
    private const int DefaultDays = 30;

    public ReportRange RangeOf(ReportQuery q)
    {
        var last = q.To ?? time.Today();
        var first = q.From ?? last.AddDays(1 - DefaultDays);
        return ReportRange.Of(first, last, time.LocalTimeZone);
    }

    public async Task<BigintArrayParameter> TeamIdsAsync(CancellationToken ct)
    {
        if (currentUser.Role == Roles.Admin) return new BigintArrayParameter(null);

        var mine = await teams.TeamIdsOfAsync(currentUser.UserId, ct);
        return new BigintArrayParameter(mine.ToArray());
    }
}

internal sealed record ComplianceRow(string TeamName, string CategoryName, string Priority, long Tickets,
    long ResponseMeasured, long ResponseMet, long ResolutionMeasured, long ResolutionMet)
{
    public double? ResponseMetPercent => Percent(ResponseMet, ResponseMeasured);
    public double? ResolutionMetPercent => Percent(ResolutionMet, ResolutionMeasured);

    private static double? Percent(long part, long whole)
    {
        if (whole == 0) return null;
        return Math.Round(part * 100.0 / whole, 1);
    }
}

internal sealed class SlaComplianceReportHandler(IDbConnectionFactory connections, ReportScope scope)
{
    public async Task<IReadOnlyList<ComplianceRow>> HandleAsync(ReportQuery q, CancellationToken ct)
    {
        var range = scope.RangeOf(q);
        var teamIds = await scope.TeamIdsAsync(ct);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<ComplianceRow>(new CommandDefinition(
            "SELECT * FROM tickets.report_sla_compliance(@From, @To, @TeamIds)",
            new { From = range.FromUtc, To = range.ToUtc, TeamIds = teamIds }, cancellationToken: ct));
        return rows.ToList();
    }
}

internal sealed record TimesRow(string TeamName, string Priority, long Answered, double? ResponseMedian, double? ResponseP90,
    long Resolved, double? ResolveMedian, double? ResolveP90);

internal sealed class TimesReportHandler(IDbConnectionFactory connections, ReportScope scope)
{
    public async Task<IReadOnlyList<TimesRow>> HandleAsync(ReportQuery q, CancellationToken ct)
    {
        var range = scope.RangeOf(q);
        var teamIds = await scope.TeamIdsAsync(ct);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<TimesRow>(new CommandDefinition(
            "SELECT * FROM tickets.report_times(@From, @To, @TeamIds)",
            new { From = range.FromUtc, To = range.ToUtc, TeamIds = teamIds }, cancellationToken: ct));
        return rows.ToList();
    }
}

internal sealed record VolumeRow(DateOnly WeekStart, string TeamName, string CategoryName, long Created, long Resolved, long Backlog);

internal sealed class VolumeReportHandler(IDbConnectionFactory connections, ReportScope scope, TimeProvider time)
{
    public async Task<IReadOnlyList<VolumeRow>> HandleAsync(ReportQuery q, CancellationToken ct)
    {
        var range = scope.RangeOf(q);
        var teamIds = await scope.TeamIdsAsync(ct);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<VolumeRow>(new CommandDefinition(
            "SELECT * FROM tickets.report_volume(@From, @To, @Zone, @TeamIds)",
            new { From = range.FromUtc, To = range.ToUtc, Zone = time.LocalTimeZone.Id, TeamIds = teamIds }, cancellationToken: ct));
        return rows.ToList();
    }
}

internal sealed record BreachedRow(long Id, string Subject, string TeamName, string CategoryName, string Priority, string Status,
    DateTime CreatedUtc, DateTime ResponseDueUtc, bool ResponseBreached, DateTime ResolveDueUtc, bool ResolveBreached);

internal sealed class BreachedReportHandler(IDbConnectionFactory connections, ReportScope scope, TimeProvider time)
{
    public async Task<IReadOnlyList<BreachedRow>> HandleAsync(ReportQuery q, CancellationToken ct)
    {
        var range = scope.RangeOf(q);
        var teamIds = await scope.TeamIdsAsync(ct);

        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<BreachedRow>(new CommandDefinition(
            "SELECT * FROM tickets.report_breached(@From, @To, @TeamIds, @Now)",
            new { From = range.FromUtc, To = range.ToUtc, TeamIds = teamIds, Now = time.GetUtcNow().UtcDateTime }, cancellationToken: ct));
        return rows.ToList();
    }
}
