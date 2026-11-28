using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Yasda.Modules.Tickets.Features;

internal sealed record AutomationResult(int Closed, int Reminded, int Cancelled, int Deleted);

// One pass of the automatic rules: each rule an Admin has switched on is applied to the tickets it covers. Rules with no
// number are off and do nothing. Each ticket is changed and saved by itself, so one that someone else is editing at that moment is skipped
// and found again at the next pass, and one bad ticket never holds up the rest.
internal sealed class TicketAutomationRunner(TicketsDbContext db, IAttachmentStore files, TimeProvider time)
{
    private const int BatchSize = 100;

    public async Task<AutomationResult> RunAsync(CancellationToken ct)
    {
        var settings = await db.AutomationSettings.AsNoTracking().SingleAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;

        var cancelled = 0;
        if (settings.ClosePendingAfterDays is not null) cancelled = await CancelSilentTicketsAsync(settings.ClosePendingAfterDays.Value, now, ct);

        var reminded = 0;
        if (settings.RemindPendingAfterDays is not null) reminded = await RemindSilentRequestersAsync(settings.RemindPendingAfterDays.Value, now, ct);

        var closed = 0;
        if (settings.CloseResolvedAfterDays is not null) closed = await CloseResolvedTicketsAsync(settings.CloseResolvedAfterDays.Value, now, ct);

        var deleted = 0;
        if (settings.DeleteClosedAfterDays is not null) deleted = await DeleteOldTicketsAsync(settings.DeleteClosedAfterDays.Value, now, ct);

        return new AutomationResult(closed, reminded, cancelled, deleted);
    }

    // The retention rule: a ticket that has been over (closed or cancelled) for the chosen number of days is deleted for good, with
    // its messages and files, because nobody needs to keep a stranger's problem forever. Only the number of tickets and files is logged,
    // never what was in them. The files go after the rows: a failure in between leaves a file nobody points to, which does no harm.
    private async Task<int> DeleteOldTicketsAsync(int days, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-days);
        var tickets = await db.Tickets
            .Where(t => (t.Status == TicketStatus.Closed && t.ClosedUtc <= cutoff) || (t.Status == TicketStatus.Cancelled && t.UpdatedUtc <= cutoff))
            .OrderBy(t => t.Id).Take(BatchSize).ToListAsync(ct);

        var done = 0;
        foreach (var ticket in tickets)
        {
            var fileNames = new List<Guid>();
            foreach (var attachment in ticket.Attachments)
                fileNames.Add(attachment.StoredName);

            ticket.MarkDeleted(now);
            db.Tickets.Remove(ticket);
            var copy = await db.TicketSlas.SingleOrDefaultAsync(s => s.TicketId == ticket.Id, ct);
            if (copy is not null) db.TicketSlas.Remove(copy);

            if (!await TrySaveAsync(ct)) continue;
            foreach (var fileName in fileNames)
                files.Delete(fileName);
            done++;
        }
        return done;
    }

    private async Task<int> CloseResolvedTicketsAsync(int days, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-days);
        var tickets = await db.Tickets.Where(t => t.Status == TicketStatus.Resolved && t.ResolvedUtc <= cutoff).OrderBy(t => t.Id).Take(BatchSize).ToListAsync(ct);

        var done = 0;
        foreach (var ticket in tickets)
        {
            ticket.Close(now);
            if (await TrySaveAsync(ct)) done++;
        }
        return done;
    }

    private async Task<int> RemindSilentRequestersAsync(int days, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-days);
        var tickets = await db.Tickets
            .Where(t => t.Status == TicketStatus.Pending && t.PendingSinceUtc <= cutoff && t.ReminderSentUtc == null)
            .OrderBy(t => t.Id).Take(BatchSize).ToListAsync(ct);

        var done = 0;
        foreach (var ticket in tickets)
        {
            ticket.RemindRequester(now);
            if (await TrySaveAsync(ct)) done++;
        }
        return done;
    }

    // A ticket the requester never answered is CANCELLED, not closed or resolved: nobody fixed it, so it must not count as a resolution. The reason
    // on the ticket says it was automatic.
    private async Task<int> CancelSilentTicketsAsync(int days, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-days);
        var tickets = await db.Tickets.Where(t => t.Status == TicketStatus.Pending && t.PendingSinceUtc <= cutoff).OrderBy(t => t.Id).Take(BatchSize).ToListAsync(ct);

        var done = 0;
        foreach (var ticket in tickets)
        {
            ticket.CancelForSilence(days, now);
            if (await TrySaveAsync(ct)) done++;
        }
        return done;
    }

    // false when someone else changed the ticket first: it is left as they made it, and the next pass looks at it again.
    private async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}

// Wakes up every Tickets:AutomationMinutes (60 unless the installation says otherwise) and runs the rules. A pass that fails is logged and
// tried again at the next wake-up.
internal sealed class TicketAutomationService(IServiceScopeFactory scopes, TimeProvider time, IConfiguration config, ILogger<TicketAutomationService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(config.GetValue("Tickets:AutomationMinutes", 60));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<TicketAutomationRunner>();
                var result = await runner.RunAsync(stoppingToken);
                if (result.Closed + result.Reminded + result.Cancelled + result.Deleted > 0)
                    log.LogInformation("Automatic rules: {Closed} closed, {Reminded} reminded, {Cancelled} cancelled, {Deleted} deleted",
                        result.Closed, result.Reminded, result.Cancelled, result.Deleted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "The automatic rules could not finish a pass; they will run again in {Minutes} minutes", interval.TotalMinutes);
            }
        }
    }
}
