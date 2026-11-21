# Lesson 26 — Automatic Rules: Closing, Reminding and Cancelling

Good day, developer! Agents close tickets and chase answers by hand, and some of that work is the same every time: a ticket resolved a week ago nobody reopened, a requester who never answered a question. Today we let an Admin hand that routine to the system, one rule at a time, with a screen to switch each rule on and choose its days. One rule needs care, because a ticket nobody answers is not a ticket that was solved, and we will make sure nobody is confused about which it is. It takes about two hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Three rules** | Close a ticket resolved for N days. Remind a requester who has not answered for N days. Cancel a ticket nobody answered for M days |
| **Off by default** | A rule with no number does nothing. An installation starts with all three off |
| **A runner and a service** | One pass applies the rules that are on; a background service runs it every hour |
| **The Automatic rules screen** | A checkbox and a number of days for each rule, for Admins |
| **Two mails** | The requester is reminded, and is told when their ticket was cancelled |

## Why we build it this way

### The pain: automatic things that surprise people

The obvious version is a nightly job with the numbers written into it: close after 7 days, remind after 7, close after 14. It runs from the first day. The first morning, a hundred old tickets close, requesters get mail about tickets they forgot, and nobody can say why or turn it off without a deployment.

### The fix: nothing is automatic until a person says so

Every rule is a number an Admin chooses on a screen, stored in a row, and **a rule with no number is off**. The screen suggests the usual days (7, 7 and 14) when you switch a rule on, but it never switches one on for you. Each rule only touches tickets that are in the state it names, and each ticket is saved by itself, so one that someone is editing at that moment is skipped and picked up at the next pass.

### Cancelled is not closed

The third rule needs a decision, and we made it for you. A ticket the requester never answered cannot be moved to "Resolved" and then "Closed", because nobody resolved it. Counting it as resolved would flatter every report we build later. So the rule **cancels** it. The ticket's status says Cancelled, its reason says "Cancelled automatically: no answer from the requester for 14 days", and the requester gets a mail that says it was cancelled and **not solved**. The screen says the same thing in its heading, so an Admin can't think they are switching on "close".

### Now, let's be honest about the cost here

A rule that runs once an hour is up to an hour late. And a cancelled ticket can't be reopened: the requester files a new one, which is why the mail says so. If your organization would rather keep such tickets open, leave the rule off.

## 1. The settings

The rules are one row: three nullable numbers, and who changed them last. It is an aggregate, like the calendar, with one rule of its own. If the reminder and the cancel are both on, the cancel must come after the reminder, or the reminder would be pointless:


```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/AutomationSettings.cs
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Domain;

// The automatic rules an Admin can switch on. Nothing is automatic until it is switched on: a rule with no number is off.
//   - Close a ticket that has been Resolved for this many days.
//   - Remind the requester of a ticket that has waited on them this many days with no answer.
//   - Cancel a ticket that has waited on the requester this many days (they never answered).
internal sealed class AutomationSettings : AggregateRoot<AutomationSettingsId>
{
    // What the screen suggests when a rule is switched on: the reopen window, a week of silence, then two weeks.
    public const int SuggestedCloseResolvedDays = 7;
    public const int SuggestedRemindPendingDays = 7;
    public const int SuggestedClosePendingDays = 14;

    private AutomationSettings() { }

    public int? CloseResolvedAfterDays { get; private set; }
    public int? RemindPendingAfterDays { get; private set; }
    public int? ClosePendingAfterDays { get; private set; }

    public DateTime UpdatedUtc { get; private set; }
    public UserId UpdatedById { get; private set; }
    public string UpdatedByName { get; private set; } = "";

    // The real row is seeded by the migration, everything off; Create is how the domain makes one (and how the tests do).
    public static AutomationSettings Create(UserId by, string byName, DateTime nowUtc)
    {
        var settings = new AutomationSettings { Id = new AutomationSettingsId(1) };
        settings.UpdatedUtc = nowUtc;
        settings.UpdatedById = by;
        settings.UpdatedByName = byName;
        return settings;
    }

    // The numbers are days, and the range of a number is checked where the request comes in. The rule here is the one that needs the
    // other numbers: asking again and cancelling the ticket in the same breath would make the reminder pointless.
    public void Change(int? closeResolvedAfterDays, int? remindPendingAfterDays, int? closePendingAfterDays, UserId by, string byName, DateTime nowUtc)
    {
        var bothPendingRulesOn = remindPendingAfterDays is not null && closePendingAfterDays is not null;
        if (bothPendingRulesOn && closePendingAfterDays <= remindPendingAfterDays)
            throw new DomainException(TicketsErrors.CloseBeforeReminder);

        CloseResolvedAfterDays = closeResolvedAfterDays;
        RemindPendingAfterDays = remindPendingAfterDays;
        ClosePendingAfterDays = closePendingAfterDays;
        UpdatedUtc = nowUtc;
        UpdatedById = by;
        UpdatedByName = byName;
    }
}
```

The range of a number (1 to 365 days) is a shape, so it is checked where the request comes in, in a validator. This rule needs the other numbers, so it belongs to the domain, with an error code:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketsErrors.cs (added)
    public static readonly ErrorCode CloseBeforeReminder = new("TICKETS-0018", "A ticket can't be cancelled before its reminder",
        "Let the requester be reminded first: set the days before the ticket is cancelled higher than the days before the reminder, or switch one of the two rules off.");
```

A strongly typed id again, for the one row:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ids.cs (added)
// There is one set of automatic rules for the whole installation, so its id is always 1.
internal readonly record struct AutomationSettingsId(int Value);
```

## 2. What the ticket learns

Two rules need facts the ticket did not keep. The reminder needs to know since when the ticket has been waiting, and whether it has been reminded for this wait. The ticket records both when it is set to Pending:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
    // While the ticket waits on the requester: since when, and whether the automatic reminder has been sent for this wait.
    public DateTime? PendingSinceUtc { get; private set; }
    public DateTime? ReminderSentUtc { get; private set; }
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
    // Waiting on the requester: an agent asked something and can't go on without the answer.
    public void MarkPending(DateTime nowUtc)
    {
        EnsureIn("wait on the requester", TicketStatus.Open);
        Move(TicketStatus.Pending, nowUtc);
        PendingSinceUtc = nowUtc;
        ReminderSentUtc = null;
        Raise(new TicketPendingEvent(Id, nowUtc));
    }

    // The automatic reminder: once for each wait, the requester is asked again. A ticket that is no longer waiting, or
    // that has been reminded, changes nothing.
    public void RemindRequester(DateTime nowUtc)
    {
        if (Status != TicketStatus.Pending) return;
        if (ReminderSentUtc is not null) return;

        ReminderSentUtc = nowUtc;
        Raise(new PendingReminderEvent(Guid.NewGuid(), Id, Subject, RequesterId));
    }
```

The reminder is the method you just saw, `RemindRequester`: it happens once for each wait, because a second wait is a new one. The cancel is the existing `Cancel` with an automatic reason, plus an event so the requester can be told:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
    // The automatic rule for a requester who never answered. The ticket is CANCELLED, not closed or resolved, and the
    // requester is told so by mail.
    public void CancelForSilence(int days, DateTime nowUtc)
    {
        Cancel($"Cancelled automatically: no answer from the requester for {days} days.", nowUtc);
        Raise(new TicketCancelledForSilenceEvent(Guid.NewGuid(), Id, Subject, RequesterId, days));
    }
```

The two events, in Tickets' own words:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketEvents.cs (added)
// The ticket has waited on the requester for the days the Admin chose: ask them again. EventId keys the mail.
internal sealed record PendingReminderEvent(Guid EventId, TicketId TicketId, string Subject, UserId RequesterId) : IDomainEvent;

// The ticket was cancelled because the requester did not answer for the days the Admin chose. EventId keys the mail.
internal sealed record TicketCancelledForSilenceEvent(Guid EventId, TicketId TicketId, string Subject, UserId RequesterId, int Days) : IDomainEvent;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketEvents.cs (added)
// The ticket was cancelled because the requester did not answer for the days the Admin chose. EventId keys the mail.
internal sealed record TicketCancelledForSilenceEvent(Guid EventId, TicketId TicketId, string Subject, UserId RequesterId, int Days) : IDomainEvent;
```

## 3. The mail

Both mails go to the requester. Like all mail in this course they only queue, keyed by the event, so a redelivery queues nothing new. The second one is the one that keeps people from being confused:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Events/EmailOnTicketEvents.cs (added)
// The automatic reminder: the requester is asked again to answer a ticket that has waited on them.
internal sealed class EmailOnPendingReminder(IMailQueue mail, IConfiguration config) : IDomainEventHandler<PendingReminderEvent>
{
    public async Task HandleAsync(PendingReminderEvent domainEvent, CancellationToken ct)
    {
        var requester = domainEvent.RequesterId.Value;
        var subject = $"We are still waiting for your answer on ticket #{domainEvent.TicketId.Value}: {domainEvent.Subject}";
        var body = $"We asked you something and can't go on without your answer.\n\n{domainEvent.Subject}\n\nOpen the ticket and reply: {TicketMail.LinkTo(config, domainEvent.TicketId)}";
        await mail.QueueAsync($"pending-reminder:{domainEvent.EventId}:{requester}", requester, subject, body, ct);
    }
}

// The requester is told their ticket was cancelled, and that it was automatic: not closed, not solved.
internal sealed class EmailOnCancelledForSilence(IMailQueue mail, IConfiguration config) : IDomainEventHandler<TicketCancelledForSilenceEvent>
{
    public async Task HandleAsync(TicketCancelledForSilenceEvent domainEvent, CancellationToken ct)
    {
        var requester = domainEvent.RequesterId.Value;
        var subject = $"Your ticket #{domainEvent.TicketId.Value} was cancelled: {domainEvent.Subject}";
        var body = $"We asked you something and did not hear back for {domainEvent.Days} days, so the ticket was cancelled automatically. " +
                   $"It was not solved.\n\nIf you still need help, open a new ticket: {TicketMail.LinkTo(config, domainEvent.TicketId)}";
        await mail.QueueAsync($"cancelled-for-silence:{domainEvent.EventId}:{requester}", requester, subject, body, ct);
    }
}
```

## 4. Store and read the rules

Map the new aggregate in `TicketsDbContext`. Every installation starts with every rule off, which we seed in the model, so the first migration creates the row:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added)
        builder.Entity<AutomationSettings>(e =>
        {
            e.ToTable("automation_settings", t =>
            {
                t.HasCheckConstraint("ck_automation_settings_days", "(close_resolved_after_days IS NULL OR close_resolved_after_days > 0) " +
                    "AND (remind_pending_after_days IS NULL OR remind_pending_after_days > 0) AND (close_pending_after_days IS NULL OR close_pending_after_days > 0)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.UpdatedByName).HasMaxLength(100);
            e.Property<uint>("RowVersion").IsRowVersion().HasColumnName("xmin");
            e.Ignore(x => x.DomainEvents);
            // Every installation starts with every rule off: nothing is automatic until an Admin says so.
            e.HasData(new
            {
                Id = new AutomationSettingsId(1),
                UpdatedUtc = new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc),
                UpdatedById = new UserId(0),
                UpdatedByName = "Installation default",
            });
        });
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added)
    public DbSet<AutomationSettings> AutomationSettings => Set<AutomationSettings>();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added)
        configuration.Properties<AutomationSettingsId>().HaveConversion<AutomationSettingsIdConverter>();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added)
internal sealed class AutomationSettingsIdConverter() : ValueConverter<AutomationSettingsId, int>(v => v.Value, v => new AutomationSettingsId(v));
```

```bash
dotnet ef migrations add AddAutomation --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

The ticket gained two columns, and the rules count from "waiting since". A ticket that is waiting today has none, so no waiting ticket that exists today would ever be reminded. The migration says what they get: their last change, the closest thing we know:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddAutomation.cs (the file EF Core made; replace its content)
﻿using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "pending_since_utc",
                schema: "tickets",
                table: "ticket",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reminder_sent_utc",
                schema: "tickets",
                table: "ticket",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "automation_settings",
                schema: "tickets",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    close_resolved_after_days = table.Column<int>(type: "integer", nullable: true),
                    remind_pending_after_days = table.Column<int>(type: "integer", nullable: true),
                    close_pending_after_days = table.Column<int>(type: "integer", nullable: true),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by_id = table.Column<long>(type: "bigint", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_automation_settings", x => x.id);
                    table.CheckConstraint("ck_automation_settings_days", "(close_resolved_after_days IS NULL OR close_resolved_after_days > 0) AND (remind_pending_after_days IS NULL OR remind_pending_after_days > 0) AND (close_pending_after_days IS NULL OR close_pending_after_days > 0)");
                });

            migrationBuilder.InsertData(
                schema: "tickets",
                table: "automation_settings",
                columns: new[] { "id", "close_pending_after_days", "close_resolved_after_days", "remind_pending_after_days", "updated_by_id", "updated_by_name", "updated_utc" },
                values: new object[] { 1, null, null, null, 0L, "Installation default", new DateTime(2026, 11, 21, 0, 0, 0, 0, DateTimeKind.Utc) });

            // A ticket that is waiting on the requester right now has no "waiting since" yet. Its last change is the closest thing we
            // know, so the automatic rules can count from there. Without it, no waiting ticket that exists today would ever be reminded.
            migrationBuilder.Sql("UPDATE tickets.ticket SET pending_since_utc = updated_utc WHERE status = 'Pending';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "automation_settings",
                schema: "tickets");

            migrationBuilder.DropColumn(
                name: "pending_since_utc",
                schema: "tickets",
                table: "ticket");

            migrationBuilder.DropColumn(
                name: "reminder_sent_utc",
                schema: "tickets",
                table: "ticket");
        }
    }
}
```

Reading the rules is a SQL function and a migration, as always:

```sql
-- src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Sql/Functions/tickets.get_automation_settings.v1.sql
-- The automatic rules and who changed them last. A rule with no number is off. There is one row.
CREATE OR REPLACE FUNCTION tickets.get_automation_settings()
RETURNS TABLE (close_resolved_after_days integer, remind_pending_after_days integer, close_pending_after_days integer,
               updated_utc timestamptz, updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT s.close_resolved_after_days, s.remind_pending_after_days, s.close_pending_after_days,
           s.updated_utc, s.updated_by_id, s.updated_by_name::text
    FROM tickets.automation_settings s
    ORDER BY s.id
    LIMIT 1;
$$;
```

```bash
dotnet ef migrations add AddAutomationFunction --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddAutomationFunction.cs (the file EF Core made; replace its content)
﻿using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // The automatic rules' read-side SQL function ships with the table it reads.
    public partial class AddAutomationFunction : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddAutomationFunction).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("tickets.get_automation_settings.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_automation_settings();");
        }
    }
}
```

## 5. The endpoints

Read and change the rules, Admin only. One file holds both handlers, the request with its shape check, and the two endpoints:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/AutomationSettingsFeatures.cs
using Dapper;
using FluentValidation;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Tickets.Features;

internal sealed record AutomationSettingsDto(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays,
    DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

internal sealed class GetAutomationSettingsHandler(IDbConnectionFactory connections)
{
    public async Task<AutomationSettingsDto> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        return await conn.QuerySingleAsync<AutomationSettingsDto>(new CommandDefinition("SELECT * FROM tickets.get_automation_settings()", cancellationToken: ct));
    }
}

internal sealed record ChangeAutomationSettingsCommand(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays);

internal sealed class ChangeAutomationSettingsHandler(TicketsDbContext db, ICurrentUser currentUser, IUserDirectory users, TimeProvider time)
{
    public async Task HandleAsync(ChangeAutomationSettingsCommand cmd, CancellationToken ct)
    {
        var settings = await db.AutomationSettings.SingleAsync(ct);

        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        settings.Change(cmd.CloseResolvedAfterDays, cmd.RemindPendingAfterDays, cmd.ClosePendingAfterDays,
            new UserId(currentUser.UserId), myName, time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed record ChangeAutomationSettingsRequest(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays);

// Only the shape is checked here: a rule is off (no number) or a number of days from 1 to a year. Whether the numbers fit together
// is the settings' rule (TICKETS-0018).
internal sealed class ChangeAutomationSettingsRequestValidator : AbstractValidator<ChangeAutomationSettingsRequest>
{
    private const int MostDays = 365;

    public ChangeAutomationSettingsRequestValidator()
    {
        RuleFor(x => x.CloseResolvedAfterDays).InclusiveBetween(1, MostDays).When(x => x.CloseResolvedAfterDays is not null);
        RuleFor(x => x.RemindPendingAfterDays).InclusiveBetween(1, MostDays).When(x => x.RemindPendingAfterDays is not null);
        RuleFor(x => x.ClosePendingAfterDays).InclusiveBetween(1, MostDays).When(x => x.ClosePendingAfterDays is not null);
    }
}

internal static class AutomationSettingsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/automation", async Task<Ok<AutomationSettingsDto>> (GetAutomationSettingsHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));

        app.MapPut("/automation", async Task<NoContent> (ChangeAutomationSettingsRequest body, ChangeAutomationSettingsHandler handler, CancellationToken ct) =>
        {
            await handler.HandleAsync(new ChangeAutomationSettingsCommand(body.CloseResolvedAfterDays, body.RemindPendingAfterDays, body.ClosePendingAfterDays), ct);
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));
    }
}
```

## 6. The runner and the service

One pass of the rules is a class with one method. It reads the settings, and for each rule that is on, it finds the tickets that rule covers and changes each one. Each ticket is saved by itself, and a ticket that someone else changed first is skipped:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Automation/TicketAutomation.cs
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Yasda.Modules.Tickets.Features;

internal sealed record AutomationResult(int Closed, int Reminded, int Cancelled);

// One pass of the automatic rules: each rule an Admin has switched on is applied to the tickets it covers. Rules with no
// number are off and do nothing. Each ticket is changed and saved by itself, so one that someone else is editing at that moment is skipped
// and found again at the next pass, and one bad ticket never holds up the rest.
internal sealed class TicketAutomationRunner(TicketsDbContext db, TimeProvider time)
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

        return new AutomationResult(closed, reminded, cancelled);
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
                if (result.Closed + result.Reminded + result.Cancelled > 0)
                    log.LogInformation("Automatic rules: {Closed} closed, {Reminded} reminded, {Cancelled} cancelled", result.Closed, result.Reminded, result.Cancelled);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "The automatic rules could not finish a pass; they will run again in {Minutes} minutes", interval.TotalMinutes);
            }
        }
    }
}
```

Things to notice. The order is deliberate: tickets past the cancel limit are cancelled first, so they are not also reminded. Each rule takes at most 100 tickets per pass, so the next pass takes the rest, and nothing runs for minutes. `TrySaveAsync` catches only the concurrency error, the one case where "someone else got there first" is an answer and not a problem. And the service reads `Tickets:AutomationMinutes` (60 by default) and uses the `TimeProvider` for its delay, as the scheduler did in lesson 25.

Register it all in `AddTicketsModule`:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added)
        services.AddScoped<GetAutomationSettingsHandler>();
        services.AddScoped<ChangeAutomationSettingsHandler>();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, in AddTicketsModule)
        services.AddScoped<TicketAutomationRunner>();
        services.AddHostedService<TicketAutomationService>();
        services.AddScoped<IDomainEventHandler<PendingReminderEvent>, EmailOnPendingReminder>();
        services.AddScoped<IDomainEventHandler<TicketCancelledForSilenceEvent>, EmailOnCancelledForSilence>();
```

and in `MapTicketsEndpoints`:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, in MapTicketsEndpoints)
        AutomationSettingsEndpoints.Map(tickets);
```

## 7. The screen

The browser app needs the rules' shape, a link in the Admin block of the menu, and the page. A rule is a checkbox and a number. Switching it off keeps the number you typed, so switching it back on does not make you type it again:

```csharp
// src/Yasda.Web/Models/Models.cs (added)
// The automatic rules. A rule with no number is off.
public sealed record AutomationSettings(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, DateTime UpdatedUtc, string UpdatedByName);
```

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (added) *@
        <AuthorizeView Roles="@Roles.Admin">
            <li><NavItem Href="users">Users</NavItem></li>
            <li><NavItem Href="teams">Teams</NavItem></li>
            <li><NavItem Href="business-hours">Business hours</NavItem></li>
            <li><NavItem Href="automation">Automatic rules</NavItem></li>
            <li><NavItem Href="sign-in-log">Sign-in log</NavItem></li>
        </AuthorizeView>
```

```razor
@* src/Yasda.Web/Pages/Admin/Automation.razor *@
@page "/automation"
@attribute [Authorize(Roles = Roles.Admin)]
@inject ApiClient Api

<PageTitle>Automatic rules · YASDA</PageTitle>

<PageHeader Title="Automatic rules">
    <Description>
        Nothing happens by itself until you switch a rule on. Agents close tickets and follow up on them themselves; these rules do it
        for them after the number of days you choose.
    </Description>
</PageHeader>

@if (_settings is null)
{
    <p role="status">Loading…</p>
}
else
{
    <EditForm Model="this" OnSubmit="Save">
        <fieldset>
            <legend>Close resolved tickets</legend>
            <div class="check">
                <InputCheckbox id="close-resolved-on" @bind-Value="_closeResolvedOn" />
                <label for="close-resolved-on">Close a ticket that has been resolved for a number of days</label>
            </div>
            @if (_closeResolvedOn)
            {
                <div class="field">
                    <label for="close-resolved-days">Days after it was resolved</label>
                    <InputNumber id="close-resolved-days" @bind-Value="_closeResolvedDays" min="1" max="365" aria-describedby="close-resolved-hint" />
                    <span id="close-resolved-hint" class="hint">Seven days is how long the requester can reopen it. A closed ticket can't be reopened.</span>
                </div>
            }
        </fieldset>

        <fieldset>
            <legend>Remind requesters who do not answer</legend>
            <div class="check">
                <InputCheckbox id="remind-on" @bind-Value="_remindOn" />
                <label for="remind-on">Email the requester when a ticket has waited for their answer</label>
            </div>
            @if (_remindOn)
            {
                <div class="field">
                    <label for="remind-days">Days waiting before the reminder</label>
                    <InputNumber id="remind-days" @bind-Value="_remindDays" min="1" max="365" aria-describedby="remind-hint" />
                    <span id="remind-hint" class="hint">One reminder for each time a ticket waits.</span>
                </div>
            }
        </fieldset>

        <fieldset>
            <legend>Cancel tickets nobody answers (not the same as closing)</legend>
            <div class="check">
                <InputCheckbox id="cancel-on" @bind-Value="_cancelOn" />
                <label for="cancel-on">Cancel a ticket that has waited a long time for the requester</label>
            </div>
            @if (_cancelOn)
            {
                <div class="field">
                    <label for="cancel-days">Days waiting before the ticket is cancelled</label>
                    <InputNumber id="cancel-days" @bind-Value="_cancelDays" min="1" max="365" aria-describedby="cancel-hint" />
                    <span id="cancel-hint" class="hint">This cancels the ticket: its status becomes Cancelled, not Closed or Resolved, and it says so on the ticket. A cancelled ticket is not counted as resolved. If the reminder is on, this must be more days than the reminder.</span>
                </div>
            }
        </fieldset>

        <p class="muted">Last changed by @_settings.UpdatedByName, <TimeAgo Utc="_settings.UpdatedUtc" />.</p>
        <div class="actions">
            <button type="submit" disabled="@Api.Busy">Save rules</button>
        </div>
    </EditForm>
}

@code {
    private AutomationSettings? _settings;

    // What is on screen until Save sends it. The numbers keep what was typed when a rule is switched off and on again.
    private bool _closeResolvedOn;
    private int _closeResolvedDays = 7;
    private bool _remindOn;
    private int _remindDays = 7;
    private bool _cancelOn;
    private int _cancelDays = 14;

    protected override async Task OnInitializedAsync()
    {
        await Load();
    }

    private async Task Load()
    {
        var settings = await Api.Get<AutomationSettings>("api/automation");
        if (settings is null) return;

        _settings = settings;
        _closeResolvedOn = settings.CloseResolvedAfterDays is not null;
        if (settings.CloseResolvedAfterDays is not null) _closeResolvedDays = settings.CloseResolvedAfterDays.Value;
        _remindOn = settings.RemindPendingAfterDays is not null;
        if (settings.RemindPendingAfterDays is not null) _remindDays = settings.RemindPendingAfterDays.Value;
        _cancelOn = settings.ClosePendingAfterDays is not null;
        if (settings.ClosePendingAfterDays is not null) _cancelDays = settings.ClosePendingAfterDays.Value;
    }

    // Whether or not it worked, show the rules as they are now: a refused change should not look saved.
    private async Task Save()
    {
        int? closeResolved = null;
        if (_closeResolvedOn) closeResolved = _closeResolvedDays;
        int? remind = null;
        if (_remindOn) remind = _remindDays;
        int? cancel = null;
        if (_cancelOn) cancel = _cancelDays;

        await Api.Put("api/automation", new { closeResolvedAfterDays = closeResolved, remindPendingAfterDays = remind, closePendingAfterDays = cancel },
            "Rules saved.");
        await Load();
    }
}
```

Notice what the headings say. The third rule is titled "Cancel tickets nobody answers (not the same as closing)", and its hint says the status becomes Cancelled, not Closed or Resolved. A screen is where an Admin decides, so it must say what will happen.

## 8. Prove it: the rules

The settings and the ticket's new methods are domain code and need no database:

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/AutomationTests.cs (the top of the new file; the tests below go inside the class)
using AwesomeAssertions;
using Yasda.Modules.Tickets.Domain;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.UnitTests;

// The automatic rules: the settings, and the ticket methods the rules call.
public class AutomationTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc);
    private static readonly UserId Admin = new(1), Requester = new(5), Agent = new(3);

    private static AutomationSettings NewSettings()
    {
        return AutomationSettings.Create(Admin, "Dyst", Now);
    }

    private static Ticket PendingTicket()
    {
        var ticket = Ticket.Create(new TicketId(42), "Printer won't print", "It says paper jam.", TicketPriority.High, Requester, "Rita Cruz", Now);
        ticket.Take(Agent, "Alan Reyes", Now);
        ticket.MarkPending(Now.AddHours(1));
        ticket.ClearEvents();
        return ticket;
    }
    // ... the tests that follow
```

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/AutomationTests.cs (added)
    [Fact]
    public void Cancelling_must_come_after_the_reminder_when_both_rules_are_on()
    {
        var settings = NewSettings();

        foreach (var (remind, close) in new[] { (7, 7), (7, 3) })
        {
            var act = () => settings.Change(null, remind, close, Admin, "Dyst", Now);
            act.Should().Throw<DomainException>().Which.Error.Should().Be(TicketsErrors.CloseBeforeReminder);
        }

        settings.RemindPendingAfterDays.Should().BeNull("a refused change changes nothing");
    }
```

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/AutomationTests.cs (added)
    [Fact]
    public void A_ticket_nobody_answered_is_cancelled_with_an_automatic_reason_and_the_requester_is_told()
    {
        var ticket = PendingTicket();

        ticket.CancelForSilence(14, Now.AddDays(15));

        ticket.Status.Should().Be(TicketStatus.Cancelled);
        ticket.CancelReason.Should().Be("Cancelled automatically: no answer from the requester for 14 days.");
        ticket.DomainEvents.OfType<TicketCancelledEvent>().Should().ContainSingle("the SLA clock stops like for any cancelled ticket");
        var told = ticket.DomainEvents.OfType<TicketCancelledForSilenceEvent>().Should().ContainSingle().Which;
        told.RequesterId.Should().Be(Requester);
        told.Days.Should().Be(14);
    }
```

| Test | Why it matters |
|---|---|
| `A_new_installation_has_every_rule_off` | Nothing is automatic until a person says so |
| `Rules_are_switched_on_with_a_number_of_days_and_the_change_is_remembered` | Who changed it, and when |
| `Either_pending_rule_may_be_on_alone_whatever_its_number` | The ordering rule applies only when both are on |
| `Waiting_on_the_requester_remembers_since_when` | What the reminder counts from |
| `The_reminder_is_raised_once_for_a_wait` | One reminder per wait |
| `A_new_wait_can_be_reminded_again` | A second wait is a new wait |
| `A_ticket_that_is_not_waiting_is_never_reminded` | Answered in time |

Now the runner against the real database. Time cannot be moved forward, so each test files a real ticket and moves its dates into the past, runs the rules itself, and switches every rule off again at the end, because all tests share one database:

```csharp
// tests/Yasda.Integration.Tests/AutomationTests.cs (the top of the new file; the tests below go inside the class)
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Yasda.Modules.Tickets.Features;

namespace Yasda.Integration.Tests;

// The automatic rules: nothing is automatic until an Admin switches a rule on. The tests move a ticket's dates into the past in
// the database (time can't be moved forward), run the rules themselves, and always switch every rule off again, because all tests share
// one database.
[Collection("Integration")]
public class AutomationTests(CustomWebAppFactory factory)
{
    private const string Admin = "admin@yasda.local", Lead = "lead@yasda.local", Agent = "agent@yasda.local", Requester = "requester@yasda.local";

    private sealed record Created(long Id);
    private sealed record Settings(int? CloseResolvedAfterDays, int? RemindPendingAfterDays, int? ClosePendingAfterDays, string UpdatedByName);
    private sealed record Ticket(string Status, string? CancelReason);

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("code").GetString();
    }

    private async Task SetRules(int? closeResolved, int? remind, int? closePending)
    {
        var admin = await factory.ClientFor(Admin);
        var response = await admin.PutAsJsonAsync("/api/automation", new { closeResolvedAfterDays = closeResolved, remindPendingAfterDays = remind, closePendingAfterDays = closePending });
        response.EnsureSuccessStatusCode();
    }

    private async Task<AutomationResult> RunRules()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TicketAutomationRunner>().RunAsync(CancellationToken.None);
    }

    private async Task<long> FileTicket(string subjectStart)
    {
        var requester = await factory.ClientFor(Requester);
        var response = await requester.PostAsJsonAsync("/api/tickets", new { subject = $"{subjectStart} {Guid.NewGuid():N}", message = "Please help.", priority = "Low" });
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private async Task<Ticket> Read(long id)
    {
        var agent = await factory.ClientFor(Agent);
        return (await agent.GetFromJsonAsync<Ticket>($"/api/tickets/{id}"))!;
    }

    private async Task BackdateAsync(long id, string column, int days)
    {
        await using var conn = factory.OpenDatabase();
        await conn.ExecuteAsync($"UPDATE tickets.ticket SET {column} = now() - make_interval(days => @days) WHERE id = @id", new { id, days });
    }

    private async Task<long> ResolvedTicket(int resolvedDaysAgo)
    {
        var agent = await factory.ClientFor(Agent);
        var id = await FileTicket("Auto close");
        (await agent.PostAsync($"/api/tickets/{id}/take", null)).EnsureSuccessStatusCode();
        (await agent.PostAsync($"/api/tickets/{id}/resolve", null)).EnsureSuccessStatusCode();
        await BackdateAsync(id, "resolved_utc", resolvedDaysAgo);
        return id;
    }

    private async Task<long> PendingTicket(int pendingDaysAgo)
    {
        var agent = await factory.ClientFor(Agent);
        var id = await FileTicket("Auto remind");
        (await agent.PostAsync($"/api/tickets/{id}/take", null)).EnsureSuccessStatusCode();
        (await agent.PostAsync($"/api/tickets/{id}/pending", null)).EnsureSuccessStatusCode();
        await BackdateAsync(id, "pending_since_utc", pendingDaysAgo);
        return id;
    }

    private async Task<int> RemindersAbout(long ticketId)
    {
        await using var conn = factory.OpenDatabase();
        await Waiting.OutboxesAreDrainedAsync(conn);
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM identity.outgoing_mail WHERE subject LIKE @pattern", new { pattern = $"We are still waiting for your answer on ticket #{ticketId}:%" });
    }
    // ... the tests that follow
```

```csharp
// tests/Yasda.Integration.Tests/AutomationTests.cs (added)
    [Fact]
    public async Task A_silent_requester_is_reminded_once_and_then_the_ticket_is_cancelled()
    {
        var silent = await PendingTicket(pendingDaysAgo: 8);
        var fresh = await PendingTicket(pendingDaysAgo: 1);
        try
        {
            await SetRules(null, 7, 14);

            await RunRules();
            await RunRules();

            (await RemindersAbout(silent)).Should().Be(1, "one reminder for one wait, however often the rules run");
            (await RemindersAbout(fresh)).Should().Be(0);
            (await Read(silent)).Status.Should().Be("Pending");

            await BackdateAsync(silent, "pending_since_utc", 15);
            await RunRules();

            var cancelled = await Read(silent);
            cancelled.Status.Should().Be("Cancelled");
            cancelled.CancelReason.Should().Contain("no answer from the requester for 14 days");
            await using var conn = factory.OpenDatabase();
            await Waiting.OutboxesAreDrainedAsync(conn);
            var told = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM identity.outgoing_mail WHERE subject LIKE @pattern", new { pattern = $"Your ticket #{silent} was cancelled:%" });
            told.Should().Be(1, "the requester is told it was cancelled, not solved");
            (await Read(fresh)).Status.Should().Be("Pending");
        }
        finally
        {
            await SetRules(null, null, null);
        }
    }
```

| Test | Why it matters |
|---|---|
| `Every_rule_starts_off_and_only_an_admin_sees_or_changes_them` | 403 for everyone else |
| `An_admin_switches_rules_on_and_off_and_nonsense_is_refused` | 400 for 0 and 400 days, 422 `TICKETS-0018` for a backwards pair, and nothing saved |
| `With_every_rule_off_nothing_happens` | The default really is nothing |
| `A_resolved_ticket_is_closed_after_the_chosen_days_and_a_newer_one_is_left_alone` | The cutoff, in both directions |
| `A_requester_who_answers_in_time_is_not_reminded` | The answer ends the wait |

The test host's service wakes only rarely, as the scheduler's did, so it never interferes. One more test-factory setting:

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (added, with the other settings)
        builder.UseSetting("Tickets:AutomationMinutes", "60000");
```

And the screen, in the browser:

```csharp
// tests/Yasda.Web.UiTests/AutomationUiTests.cs (the top of the new file; the tests below go inside the class)
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class AutomationUiTests : UiTest
{
    // ... the tests that follow
```

```csharp
// tests/Yasda.Web.UiTests/AutomationUiTests.cs (added)
    [UiFact]
    public async Task Cancelling_before_the_reminder_is_refused_with_its_code_and_nothing_is_saved()
    {
        var page = await SignIn("admin@yasda.local");
        await page.GotoAsync("/automation");

        await page.GetByLabel("Email the requester when a ticket has waited for their answer").CheckAsync();
        await page.GetByLabel("Days waiting before the reminder").FillAsync("10");
        await page.GetByLabel("Cancel a ticket that has waited a long time for the requester").CheckAsync();
        await page.GetByLabel("Days waiting before the ticket is cancelled").FillAsync("5");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save rules" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("A ticket can't be cancelled before its reminder");
        await Expect(page.GetByLabel("Email the requester when a ticket has waited for their answer")).Not.ToBeCheckedAsync();
    }
```

| Test | Why it matters |
|---|---|
| `An_admin_switches_a_rule_on_changes_its_days_and_switches_it_off_again` | The checkbox shows and hides the number |
| `Someone_who_is_not_an_admin_neither_sees_nor_opens_the_automatic_rules` | No link, and the page says so if you type the address |

The outbox test that round-trips every event needs the two new ones in its list, as in lesson 24.

### Make each one fail once

In `TicketAutomationRunner.CancelSilentTicketsAsync`, change `CancelForSilence(days, now)` to `Cancel("test", now)`. `A_ticket_nobody_answered_is_cancelled_with_an_automatic_reason_and_the_requester_is_told` is a domain test and would not notice, but `A_silent_requester_is_reminded_once_and_then_the_ticket_is_cancelled` does: the requester is no longer told. Put it back. Then in `AutomationSettings.Change`, change `<=` to `<`: `Cancelling_must_come_after_the_reminder_when_both_rules_are_on` fails on the pair (7, 7). Put it back.

## How a request flows

Seven days pass with no answer, and the hourly pass runs:

```mermaid
sequenceDiagram
  participant S as TicketAutomationService
  participant R as TicketAutomationRunner
  participant T as Ticket
  participant O as Outbox
  participant M as Mail queue
  S->>R: RunAsync (every hour)
  R->>R: settings: remind after 7, cancel after 14
  R->>T: tickets Pending since 7 days ago, not reminded yet
  T->>T: RemindRequester (once for this wait)
  R->>R: SaveChanges (ticket + outbox message)
  O->>M: reminder mail for the requester
  Note over S,M: seven days later, still silent
  R->>T: CancelForSilence(14)
  O->>M: "was cancelled, not solved" for the requester
```

## Mistakes to avoid

- Switching a rule on for people. A rule with no number must do nothing.
- Counting a ticket nobody answered as resolved. It would flatter every report built on resolutions.
- Calling the cancel rule "close" on the screen, in the mail or in the reason. Say Cancelled everywhere.
- Letting one ticket's concurrency error stop the pass. Skip it; the next pass finds it again.
- Applying a rule to every ticket in one go. Take a batch, and let the next pass take the rest.
- Forgetting what old rows get when a new column is added.

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `admin@yasda.local` and open "Automatic rules". All three are off. Tick the reminder (7 days) and the cancel (14 days) and save: "Rules saved." Now try to make the cancel 5 days: the page refuses with "A ticket can't be cancelled before its reminder", and shows the rules as they are. Switch everything off again.

## Let's check!

1. Why is a rule with no number off, and why is that safer than a default?
2. Why does the third rule cancel the ticket instead of closing it?
3. Where does the range of a number get checked, and where does the "cancel after the reminder" rule, and why?
4. Why are tickets past the cancel limit handled before the reminder?
5. Why is each ticket saved by itself?
6. What does the migration do for tickets that are waiting today, and why?
7. What does the requester receive when a ticket is cancelled automatically?
8. Why does the runner take at most 100 tickets per rule per pass?

And that's where this lesson ends. The routine work can be handed to the system, one rule at a time, and nobody has to wonder what "closed" meant. Next time, we let one category promise something different from the rest: a shorter answer time for an outage, a longer one for a request for a new keyboard. Good luck, developer!

---

← [Lesson 25 — Breaches: the scheduler that warns and escalates](25-breaches.md) · Next: [Lesson 27 — A different SLA for a category](27-category-sla.md) →
