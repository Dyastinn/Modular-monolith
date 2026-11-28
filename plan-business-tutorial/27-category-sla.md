# Lesson 27 — A Different SLA for a Category

Good day, developer! Until now a priority has one promise, whatever the ticket is about: High is 4 hours to respond and 24 to resolve. But a server outage and a request for a new keyboard are both "High" to someone, and they do not deserve the same clock. Today a category can have its own numbers for a priority. A ticket of that category and priority uses them; everything else keeps the installation's. It takes about two hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Category policies** | Rows with a category, a priority and two numbers, that win over the installation's policy |
| **Two things Tickets tells Sla** | The category a ticket was filed in, and when a team lead changes it |
| **One question Sla asks Tickets** | "Is there a category with this number?" |
| **Three endpoints** | Read the category policies, set one, remove one |
| **A section on the SLA policies screen** | A table of them, a form to add one, and an inline confirmation to remove one |

## Why we build it this way

### The pain: one table, one promise

The easy answer is a column on the category: "respond within X". It works for one priority, and a category needs a different answer for each (an outage is Critical in one hour, and a Low request in a day). So the override is per category *and* priority. And it must follow the ticket: if a team lead moves a ticket to another category, the ticket's deadlines must follow it.

### The fix: an override table, and a clock that knows its category

A new table holds the exceptions: one row per category and priority that has its own numbers. The clock remembers the ticket's category. Whenever it needs the numbers, one method asks "does this category have its own policy for this priority? If so use it, otherwise use the installation's." The same method serves a new ticket, a priority change, a category change, and a recalculation.

Sla keeps the category's number and nothing else: no foreign key into Tickets' tables, and no copy of its name. The screen gets names from Tickets' own endpoint. That is the island rule from lesson 13 at work.

### Now, let's be honest about the cost here

Clocks that exist before this lesson do not know their ticket's category, because nobody told Sla. They keep using the installation's numbers until their ticket changes category. A real installation would send a one-off event for every open ticket; we leave it out to keep the lesson about the feature. And an override applies to a category as it is: it cannot say "only for tickets filed by this team".

## 1. Tickets tells Sla about categories

`TicketCreated` gains the category the ticket was filed in, as an optional number, so existing code that builds one keeps working. And there is a new event, for a team lead moving a ticket to another category (or removing its category):


```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/TicketEvents.cs (added)
// CategoryId is the ticket's category when it was filed, or null when the requester wasn't sure. Sla may have its own SLA for a category.
public sealed record TicketCreated(long TicketId, TicketPriority Priority, DateTime CreatedUtc, long? CategoryId = null) : IIntegrationEvent;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/TicketEvents.cs (added)
// A team lead changed the ticket's category (null: no category). Sla may have a different SLA for the new one.
public sealed record TicketCategoryChanged(long TicketId, long? CategoryId, DateTime ChangedUtc) : IIntegrationEvent;
```

The domain events follow, and `Ticket` raises the new one only when the category really differs, so routing a ticket to the team it is already in tells nobody:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketEvents.cs (added)
internal sealed record TicketCategoryChangedEvent(TicketId TicketId, long? CategoryId, DateTime ChangedUtc) : IDomainEvent;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
        var categoryDiffers = CategoryId != category?.Id;
        CategoryId = category?.Id;
        CategoryName = category?.Name;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added)
        if (categoryDiffers) Raise(new TicketCategoryChangedEvent(Id, CategoryId?.Value, nowUtc));
```

The publisher is a small class like the others, and so is the one change to the one for creation:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Events/PublishTicketEvents.cs (added)
internal sealed class PublishTicketCreated(IIntegrationEventPublisher publisher) : IDomainEventHandler<TicketCreatedEvent>
{
    public async Task HandleAsync(TicketCreatedEvent domainEvent, CancellationToken ct)
    {
        var priority = PublishedPriority.From(domainEvent.Priority);
        await publisher.PublishAsync(new TicketCreated(domainEvent.TicketId.Value, priority, domainEvent.CreatedUtc, domainEvent.CategoryId), ct);
    }
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Events/PublishTicketEvents.cs (added)
internal sealed class PublishTicketCategoryChanged(IIntegrationEventPublisher publisher) : IDomainEventHandler<TicketCategoryChangedEvent>
{
    public async Task HandleAsync(TicketCategoryChangedEvent domainEvent, CancellationToken ct)
    {
        await publisher.PublishAsync(new TicketCategoryChanged(domainEvent.TicketId.Value, domainEvent.CategoryId, domainEvent.ChangedUtc), ct);
    }
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, with the other publishers)
        services.AddScoped<IDomainEventHandler<TicketCategoryChangedEvent>, PublishTicketCategoryChanged>();
```

Sla also needs to ask Tickets one question: does this category exist? Another module's data comes through its Contracts project, so Tickets publishes a small interface, and implements it with the SQL function that already reads one category:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets.Contracts/ICategoryDirectory.cs
namespace Yasda.Modules.Tickets.Contracts;

// What other modules may ask about categories. Categories belong to Tickets; Sla keeps only a category's number.
public interface ICategoryDirectory
{
    // Is there a category with this number? (Switched-off categories still exist.)
    Task<bool> ExistsAsync(long categoryId, CancellationToken ct);
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/CategoryDirectory.cs
using Dapper;
using Yasda.Modules.Tickets.Contracts;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Infrastructure;

internal sealed class CategoryDirectory(IDbConnectionFactory connections) : ICategoryDirectory
{
    public async Task<bool> ExistsAsync(long categoryId, CancellationToken ct)
    {
        await using var conn = connections.Create();
        var id = await conn.QuerySingleOrDefaultAsync<long?>(new CommandDefinition(
            "SELECT id FROM tickets.get_category(@categoryId)", new { categoryId }, cancellationToken: ct));
        return id is not null;
    }
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, in AddTicketsModule)
        services.AddScoped<Contracts.ICategoryDirectory, CategoryDirectory>();
```

The module sits in the namespace `Yasda.Modules.Tickets`, so `Contracts.` reaches its own Contracts project without a `using` that would make the two `TicketPriority` types ambiguous.

## 2. The override

A category policy is a small domain class with two keys and the same two numbers as a policy. The rule about the numbers (a response target above zero, a resolve target no shorter than the response) is the same rule, so we move it into one place and both classes use it:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/CategoryPolicy.cs
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Sla.Domain;

// The one rule about a policy's two numbers, shared by the installation's policies and a category's.
internal static class PolicyTargets
{
    public static void Check(TimeSpan respondWithin, TimeSpan resolveWithin)
    {
        if (respondWithin <= TimeSpan.Zero)
            throw new DomainException(SlaErrors.RespondTargetNotPositive);
        if (resolveWithin < respondWithin)
            throw new DomainException(SlaErrors.ResolveBeforeRespond);
    }
}

// A different SLA for one priority of one category: tickets of that category and priority use these numbers instead of the
// installation's. A row an admin or team lead edits on a screen. Removing it sends the category back to the installation's policy.
internal sealed class CategoryPolicy
{
    private CategoryPolicy() { }

    public CategoryId CategoryId { get; private set; }
    public Priority Priority { get; private set; }
    public TimeSpan RespondWithin { get; private set; }
    public TimeSpan ResolveWithin { get; private set; }
    public DateTime UpdatedUtc { get; private set; }
    public UserId UpdatedById { get; private set; }
    public string UpdatedByName { get; private set; } = "";

    public static CategoryPolicy Create(CategoryId categoryId, Priority priority, TimeSpan respondWithin, TimeSpan resolveWithin,
        UserId by, string byName, DateTime nowUtc)
    {
        var policy = new CategoryPolicy { CategoryId = categoryId, Priority = priority };
        policy.Change(respondWithin, resolveWithin, by, byName, nowUtc);
        return policy;
    }

    public void Change(TimeSpan respondWithin, TimeSpan resolveWithin, UserId by, string byName, DateTime nowUtc)
    {
        PolicyTargets.Check(respondWithin, resolveWithin);

        RespondWithin = respondWithin;
        ResolveWithin = resolveWithin;
        UpdatedUtc = nowUtc;
        UpdatedById = by;
        UpdatedByName = byName;
    }
}
```

`SlaPolicy.Change` now calls `PolicyTargets.Check` instead of repeating the two `if`s:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaPolicy.cs (added)
    public void Change(TimeSpan respondWithin, TimeSpan resolveWithin, UserId by, string byName, DateTime nowUtc)
    {
        PolicyTargets.Check(respondWithin, resolveWithin);
```

The category's number gets its own strongly typed id, as every id does:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/Ids.cs (added)
// Tickets' category, referenced by number only.
internal readonly record struct CategoryId(long Value);
```

## 3. The clock knows its category

The clock gains the category and the time of the last category change, and a method that does for a category what `ChangeTargets` does for a priority. An older change that arrives late is ignored, as it was for priorities:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (added)
    // The ticket's category, when it has one: a category may have its own policy. Kept so a changed policy can find the right clocks.
    public CategoryId? CategoryId { get; private set; }
    public DateTime? CategoryChangedUtc { get; private set; }
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (added)
    public static SlaClock Start(TicketId ticketId, Priority priority, CategoryId? categoryId, DateTime createdUtc, TimeSpan respondWithin,
        TimeSpan resolveWithin, BusinessCalendar calendar)
    {
        createdUtc = WholeMicroseconds(createdUtc);
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (added)
    // The ticket's category changed: the running targets use the new category's policy (or the installation's), from the start. A target
    // that is already finished keeps its due time. An older change that arrives late is ignored.
    public void ChangeCategory(CategoryId? categoryId, DateTime atUtc, TimeSpan respondWithin, TimeSpan resolveWithin, BusinessCalendar calendar)
    {
        atUtc = WholeMicroseconds(atUtc);
        if (Cancelled) return;
        if (CategoryChangedUtc is not null && atUtc <= CategoryChangedUtc) return;

        CategoryChangedUtc = atUtc;
        var before = Snapshot();
        var categoryBefore = CategoryId;

        CategoryId = categoryId;
        if (RespondedUtc is null) SetResponseTarget(respondWithin, calendar);
        if (ResolvedUtc is null) SetResolveTarget(resolveWithin, calendar);

        if (before == Snapshot() && categoryBefore == categoryId) return;

        Changed();
    }
```

The one method that decides which numbers apply lives on the `DbContext`, next to `GetClockAsync`. The category's own policy wins; otherwise the installation's:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/SlaDbContext.cs (added)
    // The numbers a ticket's clock uses: its category's own policy for that priority if there is one, otherwise the installation's.
    public async Task<(TimeSpan Respond, TimeSpan Resolve)> TargetsForAsync(Priority priority, CategoryId? categoryId, CancellationToken ct)
    {
        if (categoryId is not null)
        {
            var id = categoryId.Value;
            var own = await CategoryPolicies.SingleOrDefaultAsync(p => p.CategoryId == id && p.Priority == priority, ct);
            if (own is not null) return (own.RespondWithin, own.ResolveWithin);
        }

        var policy = await Policies.SingleAsync(p => p.Priority == priority, ct);
        return (policy.RespondWithin, policy.ResolveWithin);
    }
```

Map the table and the id:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/SlaDbContext.cs (added)
        b.Entity<CategoryPolicy>(e =>
        {
            e.ToTable("category_policy", t =>
            {
                t.HasCheckConstraint("ck_category_policy_priority", "priority IN ('Low', 'Normal', 'High', 'Critical')");
                t.HasCheckConstraint("ck_category_policy_targets", "respond_minutes > 0 AND resolve_minutes >= respond_minutes");
            });
            // No foreign key to the category: it belongs to Tickets.
            e.HasKey(x => new { x.CategoryId, x.Priority });
            e.Property(x => x.RespondWithin).HasColumnName("respond_minutes");
            e.Property(x => x.ResolveWithin).HasColumnName("resolve_minutes");
            e.Property(x => x.UpdatedByName).HasMaxLength(100);
        });
```

```bash
dotnet ef migrations add AddCategoryPolicies --project src/Modules/Sla/Yasda.Modules.Sla --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/Migrations/<timestamp>_AddCategoryPolicies.cs (the file EF Core made; replace its content)
﻿using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Yasda.Modules.Sla.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCategoryPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "category_changed_utc",
                schema: "sla",
                table: "sla_clock",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "category_id",
                schema: "sla",
                table: "sla_clock",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "category_policy",
                schema: "sla",
                columns: table => new
                {
                    category_id = table.Column<long>(type: "bigint", nullable: false),
                    priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    respond_minutes = table.Column<int>(type: "integer", nullable: false),
                    resolve_minutes = table.Column<int>(type: "integer", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by_id = table.Column<long>(type: "bigint", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_category_policy", x => new { x.category_id, x.priority });
                    table.CheckConstraint("ck_category_policy_priority", "priority IN ('Low', 'Normal', 'High', 'Critical')");
                    table.CheckConstraint("ck_category_policy_targets", "respond_minutes > 0 AND resolve_minutes >= respond_minutes");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "category_policy",
                schema: "sla");

            migrationBuilder.DropColumn(
                name: "category_changed_utc",
                schema: "sla",
                table: "sla_clock");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "sla",
                table: "sla_clock");
        }
    }
}
```

Its read is a SQL function and a migration, as always:

```sql
-- src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/Sql/Functions/sla.get_category_policies.v1.sql
-- The category policies: for each category and priority that has its own numbers, in category order, most urgent first. Targets are whole minutes.
CREATE OR REPLACE FUNCTION sla.get_category_policies()
RETURNS TABLE (category_id bigint, priority text, respond_minutes integer, resolve_minutes integer, updated_utc timestamptz,
               updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT p.category_id, p.priority::text, p.respond_minutes, p.resolve_minutes, p.updated_utc, p.updated_by_id, p.updated_by_name::text
    FROM sla.category_policy p
    ORDER BY p.category_id,
             CASE p.priority WHEN 'Critical' THEN 0 WHEN 'High' THEN 1 WHEN 'Normal' THEN 2 ELSE 3 END;
$$;
```

```bash
dotnet ef migrations add AddCategoryPolicyFunction --project src/Modules/Sla/Yasda.Modules.Sla --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Infrastructure/Migrations/<timestamp>_AddCategoryPolicyFunction.cs (the file EF Core made; replace its content)
﻿using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Sla.Infrastructure.Migrations
{
    // The category policies' read-side SQL function ships with the table it reads.
    public partial class AddCategoryPolicyFunction : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddCategoryPolicyFunction).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("sla.get_category_policies.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sla.get_category_policies();");
        }
    }
}
```

## 4. The handlers use it

Three handlers ask `TargetsForAsync` now: the one that starts a clock, the one for a priority change, and a new one for a category change:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Features/Events/ClockEventHandlers.cs
using Yasda.Modules.Sla.Domain;
using Yasda.Modules.Sla.Infrastructure;
using Yasda.Modules.Tickets.Contracts;
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Yasda.Modules.Sla.Features;

// What Sla does when Tickets says something happened. The outbox delivers each message at least once, so each class
// must give the right answer when it hears the same thing twice, and the clock itself guards against a message that
// arrives after a later one (see SlaClock). These run in the outbox delivery, which is why none of them sends mail.

internal sealed class StartClockOnTicketCreated(SlaDbContext db) : IIntegrationEventHandler<TicketCreated>
{
    public async Task HandleAsync(TicketCreated integrationEvent, CancellationToken ct)
    {
        var ticketId = new TicketId(integrationEvent.TicketId);
        var alreadyStarted = await db.Clocks.AnyAsync(c => c.Id == ticketId, ct);
        if (alreadyStarted) return;

        var priority = PriorityMapping.From(integrationEvent.Priority);
        CategoryId? categoryId = null;
        if (integrationEvent.CategoryId is not null) categoryId = new CategoryId(integrationEvent.CategoryId.Value);
        var targets = await db.TargetsForAsync(priority, categoryId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);

        // The due times come from the ticket's own time, never from now: a delivery that comes hours late must not move them.
        var clock = SlaClock.Start(ticketId, priority, categoryId, integrationEvent.CreatedUtc, targets.Respond, targets.Resolve, calendar);
        db.Clocks.Add(clock);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two deliveries of the same message raced, and the other one started the clock first. That is the answer we wanted.
        }
    }
}

internal sealed class StopResponseOnFirstReply(SlaDbContext db) : IIntegrationEventHandler<FirstAgentReply>
{
    public async Task HandleAsync(FirstAgentReply integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);
        clock.RecordResponse(integrationEvent.RepliedUtc, calendar);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class StopResolveOnTicketResolved(SlaDbContext db) : IIntegrationEventHandler<TicketResolved>
{
    public async Task HandleAsync(TicketResolved integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);
        clock.RecordResolution(integrationEvent.ResolvedUtc, calendar);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class RestartResolveOnTicketReopened(SlaDbContext db) : IIntegrationEventHandler<TicketReopened>
{
    public async Task HandleAsync(TicketReopened integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        clock.Reopen(integrationEvent.ReopenedUtc);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class PauseClockOnTicketPending(SlaDbContext db) : IIntegrationEventHandler<TicketPending>
{
    public async Task HandleAsync(TicketPending integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        clock.Pause(integrationEvent.PendingUtc);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class ResumeClockOnTicketResumed(SlaDbContext db) : IIntegrationEventHandler<TicketResumed>
{
    public async Task HandleAsync(TicketResumed integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);
        clock.Resume(integrationEvent.ResumedUtc, calendar);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class StopClockOnTicketCancelled(SlaDbContext db) : IIntegrationEventHandler<TicketCancelled>
{
    public async Task HandleAsync(TicketCancelled integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        clock.Cancel();
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class ChangeTargetsOnCategoryChanged(SlaDbContext db) : IIntegrationEventHandler<TicketCategoryChanged>
{
    public async Task HandleAsync(TicketCategoryChanged integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        CategoryId? categoryId = null;
        if (integrationEvent.CategoryId is not null) categoryId = new CategoryId(integrationEvent.CategoryId.Value);

        var targets = await db.TargetsForAsync(clock.Priority, categoryId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);
        clock.ChangeCategory(categoryId, integrationEvent.ChangedUtc, targets.Respond, targets.Resolve, calendar);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class ChangeTargetsOnPriorityChanged(SlaDbContext db) : IIntegrationEventHandler<TicketPriorityChanged>
{
    public async Task HandleAsync(TicketPriorityChanged integrationEvent, CancellationToken ct)
    {
        var clock = await db.GetClockAsync(integrationEvent.TicketId, ct);
        var priority = PriorityMapping.From(integrationEvent.Priority);

        // A priority change uses the policy as it is now: the ticket's category's own policy if it has one, or the installation's.
        var targets = await db.TargetsForAsync(priority, clock.CategoryId, ct);
        var calendar = await db.GetBusinessCalendarAsync(ct);
        clock.ChangeTargets(priority, integrationEvent.ChangedUtc, targets.Respond, targets.Resolve, calendar);
        await db.SaveChangesAsync(ct);
    }
}
```

The recalculator from lesson 24 must respect overrides too, so a changed calendar does not undo them. It looks for the clock's own policy first:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Features/Calendar/ClockRecalculator.cs
using Yasda.Modules.Sla.Domain;
using Yasda.Modules.Sla.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Sla.Features;

// When the calendar or a policy changes, every clock that is still running is worked out again under the new rules (decision
// F10). The caller has changed the calendar or the policy but not saved yet, so the new rules and the new due times are
// saved together, or not at all.
//
// Now, let's be honest about the cost here: this loads every running clock into memory. For a help desk with a few thousand open
// tickets that is fine and keeps the code plain; with hundreds of thousands it would have to move into SQL.
internal sealed class ClockRecalculator(SlaDbContext db)
{
    // The clock's category policy for its priority, or null when its category has none.
    private static CategoryPolicy? FindOwnPolicy(List<CategoryPolicy> categoryPolicies, SlaClock clock)
    {
        if (clock.CategoryId is null) return null;
        foreach (var policy in categoryPolicies)
        {
            if (policy.CategoryId == clock.CategoryId && policy.Priority == clock.Priority) return policy;
        }
        return null;
    }

    public async Task RecalculateAsync(BusinessCalendar calendar, CancellationToken ct)
    {
        var policies = await db.Policies.ToListAsync(ct);
        var categoryPolicies = await db.CategoryPolicies.ToListAsync(ct);
        var running = await db.Clocks
            .Where(c => !c.Cancelled && (c.RespondedUtc == null || c.ResolvedUtc == null))
            .ToListAsync(ct);

        foreach (var clock in running)
        {
            var respond = TimeSpan.Zero;
            var resolve = TimeSpan.Zero;
            var own = FindOwnPolicy(categoryPolicies, clock);
            if (own is not null)
            {
                respond = own.RespondWithin;
                resolve = own.ResolveWithin;
            }
            else
            {
                var policy = policies.Single(p => p.Priority == clock.Priority);
                respond = policy.RespondWithin;
                resolve = policy.ResolveWithin;
            }
            clock.Recalculate(respond, resolve, calendar);
        }
    }
}
```

Register the new handler in `AddSlaModule`:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/SlaModule.cs (added, in AddSlaModule)
        services.AddScoped<GetCategoryPoliciesHandler>();
        services.AddScoped<ChangeCategoryPolicyHandler>();
        services.AddScoped<RemoveCategoryPolicyHandler>();
        services.AddScoped<IIntegrationEventHandler<TicketCategoryChanged>, ChangeTargetsOnCategoryChanged>();
```

and in `MapSlaEndpoints`:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/SlaModule.cs (added, in MapSlaEndpoints)
        CategoryPolicyEndpoints.Map(sla);
```

## 5. The endpoints

Read, set and remove, in one file. Staff read them; team leads and Admins change them, like policies. Setting one asks Tickets whether the category exists (an unknown category is a 404), and both changes save the new numbers and the recalculated deadlines in one step:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Features/CategoryPolicies/CategoryPolicyFeatures.cs
using Dapper;
using FluentValidation;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Sla.Domain;
using Yasda.Modules.Sla.Infrastructure;
using Yasda.Modules.Tickets.Contracts;
using Yasda.Shared.BuildingBlocks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Sla.Features;

internal sealed record CategoryPolicyDto(long CategoryId, string Priority, int RespondMinutes, int ResolveMinutes, DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

internal sealed class GetCategoryPoliciesHandler(IDbConnectionFactory connections)
{
    public async Task<List<CategoryPolicyDto>> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        var rows = await conn.QueryAsync<CategoryPolicyDto>(new CommandDefinition("SELECT * FROM sla.get_category_policies()", cancellationToken: ct));
        return rows.ToList();
    }
}

internal sealed record ChangeCategoryPolicyCommand(long CategoryId, Priority Priority, int RespondMinutes, int ResolveMinutes);

// Saving a category's own numbers moves the running tickets of that category and priority, in the same save.
internal sealed class ChangeCategoryPolicyHandler(SlaDbContext db, ICurrentUser currentUser, IUserDirectory users, ICategoryDirectory categories,
    TimeProvider time, ClockRecalculator recalculator)
{
    // false when there is no such category.
    public async Task<bool> HandleAsync(ChangeCategoryPolicyCommand cmd, CancellationToken ct)
    {
        if (!await categories.ExistsAsync(cmd.CategoryId, ct)) return false;

        var categoryId = new CategoryId(cmd.CategoryId);
        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        var by = new UserId(currentUser.UserId);
        var now = time.GetUtcNow().UtcDateTime;
        var respond = TimeSpan.FromMinutes(cmd.RespondMinutes);
        var resolve = TimeSpan.FromMinutes(cmd.ResolveMinutes);

        var own = await db.CategoryPolicies.SingleOrDefaultAsync(p => p.CategoryId == categoryId && p.Priority == cmd.Priority, ct);
        if (own is null) db.CategoryPolicies.Add(CategoryPolicy.Create(categoryId, cmd.Priority, respond, resolve, by, myName, now));
        else own.Change(respond, resolve, by, myName, now);

        await db.SaveChangesAsync(ct);
        await recalculator.RecalculateAsync(await db.GetBusinessCalendarAsync(ct), ct);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

internal sealed record RemoveCategoryPolicyCommand(long CategoryId, Priority Priority);

// Removing it sends that category and priority back to the installation's policy. Removing one that isn't there changes nothing.
internal sealed class RemoveCategoryPolicyHandler(SlaDbContext db, ClockRecalculator recalculator)
{
    public async Task HandleAsync(RemoveCategoryPolicyCommand cmd, CancellationToken ct)
    {
        var categoryId = new CategoryId(cmd.CategoryId);
        var own = await db.CategoryPolicies.SingleOrDefaultAsync(p => p.CategoryId == categoryId && p.Priority == cmd.Priority, ct);
        if (own is null) return;

        db.CategoryPolicies.Remove(own);
        await db.SaveChangesAsync(ct);
        await recalculator.RecalculateAsync(await db.GetBusinessCalendarAsync(ct), ct);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed record ChangeCategoryPolicyRequest(int RespondMinutes, int ResolveMinutes);

// Only the shape is checked here (no longer than a year), like a policy. Whether the numbers make sense is the policy's rule.
internal sealed class ChangeCategoryPolicyRequestValidator : AbstractValidator<ChangeCategoryPolicyRequest>
{
    private const int MinutesInAYear = 525_600;

    public ChangeCategoryPolicyRequestValidator()
    {
        RuleFor(x => x.RespondMinutes).LessThanOrEqualTo(MinutesInAYear);
        RuleFor(x => x.ResolveMinutes).LessThanOrEqualTo(MinutesInAYear);
    }
}

internal static class CategoryPolicyEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/sla/category-policies", async Task<Ok<List<CategoryPolicyDto>>> (GetCategoryPoliciesHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization(policy => policy.RequireRole(SlaRoles.Readers));

        // The category and priority are in the address: a priority that is none, or a category that doesn't exist, is a 404.
        app.MapPut("/sla/category-policies/{categoryId:long}/{priority}",
            async Task<Results<NoContent, NotFound>> (long categoryId, string priority, ChangeCategoryPolicyRequest body, ChangeCategoryPolicyHandler handler, CancellationToken ct) =>
        {
            var known = Enum.TryParse<Priority>(priority, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed);
            if (!known) return TypedResults.NotFound();

            var found = await handler.HandleAsync(new ChangeCategoryPolicyCommand(categoryId, parsed, body.RespondMinutes, body.ResolveMinutes), ct);
            if (!found) return TypedResults.NotFound();
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(SlaRoles.Editors));

        app.MapDelete("/sla/category-policies/{categoryId:long}/{priority}",
            async Task<Results<NoContent, NotFound>> (long categoryId, string priority, RemoveCategoryPolicyHandler handler, CancellationToken ct) =>
        {
            var known = Enum.TryParse<Priority>(priority, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed);
            if (!known) return TypedResults.NotFound();

            await handler.HandleAsync(new RemoveCategoryPolicyCommand(categoryId, parsed), ct);
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(SlaRoles.Editors));
    }
}
```

## 6. The screen

The SLA policies page gets a second part. Its shape first, then the new section of the page. The page now shows the categories' own numbers in a table (with names from Tickets' endpoint), a form to set one, and an inline "Remove these numbers?" before it removes one:

```csharp
// src/Yasda.Web/Models/Models.cs (added)
public sealed record CategorySlaPolicy(long CategoryId, string Priority, int RespondMinutes, int ResolveMinutes, DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);
```

```razor
@* src/Yasda.Web/Pages/Admin/SlaPolicies.razor *@
@page "/sla-policies"
@attribute [Authorize(Roles = Roles.TeamLead + "," + Roles.Admin)]
@inject ApiClient Api

<PageTitle>SLA policies · YASDA</PageTitle>

<PageHeader Title="SLA policies">
    <Description>
        How long a team has to answer a new ticket and to resolve it, for each priority, counting open hours only (see Business hours).
        A change applies to tickets still running as well: their deadlines are worked out again with the new numbers.
    </Description>
</PageHeader>

@if (_edits is null)
{
    <p role="status">Loading…</p>
}
else
{
    @foreach (var edit in _edits)
    {
        <EditForm Model="edit" OnSubmit="@(() => Save(edit))">
            <fieldset>
                <legend>@edit.Priority</legend>
                <div class="field">
                    <label for="@($"respond-{edit.Priority}")">Respond within, in minutes</label>
                    <InputNumber id="@($"respond-{edit.Priority}")" @bind-Value="edit.RespondMinutes" min="1" required />
                    <span class="hint">That is @Format.Span(TimeSpan.FromMinutes(edit.RespondMinutes)).</span>
                </div>
                <div class="field">
                    <label for="@($"resolve-{edit.Priority}")">Resolve within, in minutes</label>
                    <InputNumber id="@($"resolve-{edit.Priority}")" @bind-Value="edit.ResolveMinutes" min="1" required />
                    <span class="hint">That is @Format.Span(TimeSpan.FromMinutes(edit.ResolveMinutes)).</span>
                </div>
                <p class="muted">Last changed by @edit.UpdatedByName, <TimeAgo Utc="edit.UpdatedUtc" />.</p>
                <div class="actions">
                    <button type="submit" disabled="@Api.Busy">Save @edit.Priority</button>
                </div>
            </fieldset>
        </EditForm>
    }

    <h2>Different numbers for one category</h2>
    <p>
        A category can have its own numbers for a priority, for example a shorter answer time for "Outage". Tickets of that category and priority
        use them instead of the numbers above. Remove them and the category goes back to the numbers above. A change applies to tickets
        still running as well.
    </p>
    @if (_categoryPolicies.Count == 0)
    {
        <p>No category has its own numbers yet.</p>
    }
    else
    {
        <TableBox Label="Category policies">
            <table>
                <thead>
                    <tr>
                        <th scope="col">Category</th>
                        <th scope="col">Priority</th>
                        <th scope="col">Respond within</th>
                        <th scope="col">Resolve within</th>
                        <th scope="col">Last changed by</th>
                        <th scope="col">Remove</th>
                    </tr>
                </thead>
                <tbody>
                    @foreach (var own in _categoryPolicies)
                    {
                        var name = CategoryName(own.CategoryId);
                        <tr>
                            <td>@name</td>
                            <td>@own.Priority</td>
                            <td>@Format.Span(TimeSpan.FromMinutes(own.RespondMinutes))</td>
                            <td>@Format.Span(TimeSpan.FromMinutes(own.ResolveMinutes))</td>
                            <td>@own.UpdatedByName</td>
                            <td>
                                @if (_removing == (own.CategoryId, own.Priority))
                                {
                                    <button type="button" @onclick="() => RemoveOwn(own)" disabled="@Api.Busy" aria-label="@($"Yes, remove the {own.Priority} numbers of {name}")">Remove</button>
                                    <button type="button" @onclick="() => _removing = null">Not yet</button>
                                }
                                else
                                {
                                    <button type="button" @onclick="() => _removing = (own.CategoryId, own.Priority)" aria-label="@($"Remove the {own.Priority} numbers of {name}")">Remove…</button>
                                }
                            </td>
                        </tr>
                    }
                </tbody>
            </table>
        </TableBox>
        @if (_removing is not null)
        {
            <p role="alert">Remove these numbers? That category and priority go back to the numbers above.</p>
        }
    }

    @if (_categories.Count > 0)
    {
        <EditForm Model="this" OnSubmit="SaveOwn">
            <fieldset>
                <legend>Set a category's own numbers</legend>
                <div class="field">
                    <label for="own-category">Category</label>
                    <InputSelect id="own-category" @bind-Value="_ownCategoryId">
                        @foreach (var category in _categories)
                        {
                            <option value="@category.Id">@category.Name</option>
                        }
                    </InputSelect>
                </div>
                <div class="field">
                    <label for="own-priority">Priority</label>
                    <InputSelect id="own-priority" @bind-Value="_ownPriority">
                        @foreach (var priority in TicketChoices.Priorities)
                        {
                            <option value="@priority">@priority</option>
                        }
                    </InputSelect>
                </div>
                <div class="field">
                    <label for="own-respond">Respond within, in minutes</label>
                    <InputNumber id="own-respond" @bind-Value="_ownRespondMinutes" min="1" required />
                </div>
                <div class="field">
                    <label for="own-resolve">Resolve within, in minutes</label>
                    <InputNumber id="own-resolve" @bind-Value="_ownResolveMinutes" min="1" required />
                </div>
                <div class="actions">
                    <button type="submit" disabled="@Api.Busy">Save category numbers</button>
                </div>
            </fieldset>
        </EditForm>
    }
}

@code {
    // One per priority: the numbers as typed, until Save sends them.
    private sealed class PolicyEdit
    {
        public string Priority { get; init; } = "";
        public int RespondMinutes { get; set; }
        public int ResolveMinutes { get; set; }
        public string UpdatedByName { get; init; } = "";
        public DateTime UpdatedUtc { get; init; }
    }

    private List<PolicyEdit>? _edits;
    private List<CategorySlaPolicy> _categoryPolicies = [];
    private List<Category> _categories = [];
    private long _ownCategoryId;
    private string _ownPriority = "High";
    private int _ownRespondMinutes = 60;
    private int _ownResolveMinutes = 240;
    private (long CategoryId, string Priority)? _removing;

    protected override async Task OnInitializedAsync()
    {
        await Load();
    }

    private async Task Load()
    {
        var policies = await Api.Get<List<SlaPolicy>>("api/sla/policies");
        if (policies is null) return;

        var edits = new List<PolicyEdit>();
        foreach (var policy in policies)
        {
            edits.Add(new PolicyEdit
            {
                Priority = policy.Priority,
                RespondMinutes = policy.RespondMinutes,
                ResolveMinutes = policy.ResolveMinutes,
                UpdatedByName = policy.UpdatedByName,
                UpdatedUtc = policy.UpdatedUtc,
            });
        }
        _edits = edits;

        var own = await Api.Get<List<CategorySlaPolicy>>("api/sla/category-policies");
        if (own is not null) _categoryPolicies = own;
        _removing = null;

        var categories = await Api.Get<PagedResult<Category>>("api/categories?sort=name&pageSize=100");
        if (categories is not null)
        {
            _categories = categories.Items;
            if (_ownCategoryId == 0 && _categories.Count > 0) _ownCategoryId = _categories[0].Id;
        }
    }

    private string CategoryName(long categoryId)
    {
        foreach (var category in _categories)
        {
            if (category.Id == categoryId) return category.Name;
        }
        return $"Category #{categoryId}";
    }

    private async Task SaveOwn()
    {
        await Api.Put($"api/sla/category-policies/{_ownCategoryId}/{_ownPriority}",
            new { respondMinutes = _ownRespondMinutes, resolveMinutes = _ownResolveMinutes }, "Category numbers saved.");
        await Load();
    }

    private async Task RemoveOwn(CategorySlaPolicy own)
    {
        await Api.Delete($"api/sla/category-policies/{own.CategoryId}/{own.Priority}", "Category numbers removed.");
        await Load();
    }

    // Whether or not it worked, show the policies as they are now: a refused change should not look saved.
    private async Task Save(PolicyEdit edit)
    {
        await Api.Put($"api/sla/policies/{edit.Priority}", new { respondMinutes = edit.RespondMinutes, resolveMinutes = edit.ResolveMinutes },
            $"{edit.Priority} saved.");
        await Load();
    }
}
```

## 7. Prove it: category policies

First the domain, with no database. The override follows the same rule as the policy, and the clock follows its category:

```csharp
// tests/Yasda.Modules.Sla.UnitTests/CategoryPolicyTests.cs (the top of the new file; the tests below go inside the class)
using AwesomeAssertions;
using Yasda.Modules.Sla.Domain;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Sla.UnitTests;

public class CategoryPolicyTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc);
    private static readonly UserId Lead = new(2);

    private static ErrorCode CodeOf(Action act)
    {
        return act.Should().Throw<DomainException>().Which.Error;
    }
    // ... the tests that follow
```

| Test | Why it matters |
|---|---|
| `A_category_policy_keeps_its_numbers_and_who_set_them` | The row remembers who |
| `It_follows_the_same_rule_as_the_installations_policy` | SLA-0001 and SLA-0002, from the shared rule |
| `A_refused_change_leaves_the_numbers_as_they_were` | A refusal changes nothing |

```csharp
// tests/Yasda.Modules.Sla.UnitTests/SlaClockTests.cs (added)
    [Fact]
    public void A_clock_remembers_its_category_and_a_changed_category_recomputes_the_running_targets()
    {
        var clock = SlaClock.Start(Ticket, Priority.High, new CategoryId(9), ManilaTime(11, 23, 9), TimeSpan.FromHours(4), TimeSpan.FromHours(24), OfficeWeek());
        clock.ClearEvents();

        // The new category promises an answer in one hour instead of four.
        clock.ChangeCategory(new CategoryId(10), ManilaTime(11, 23, 9, 30), TimeSpan.FromHours(1), TimeSpan.FromHours(8), OfficeWeek());

        clock.CategoryId.Should().Be(new CategoryId(10));
        clock.ResponseDueUtc.Should().Be(ManilaTime(11, 23, 10));
        clock.ResolveDueUtc.Should().Be(ManilaTime(11, 23, 17));
        OnlyEventOf(clock).Version.Should().Be(2);
    }
```

| Test | Why it matters |
|---|---|
| `A_category_change_leaves_a_finished_target_alone` | A met target never moves |
| `Two_category_changes_in_reverse_order_keep_the_newer_and_the_same_category_again_changes_nothing` | At-least-once delivery, in any order |
| `A_cancelled_clock_ignores_a_category_change` | Nothing is measured any more |

Tickets raises the category events only when something changes:

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/TicketEventTests.cs (added)
    // Sla may have a different SLA for a category, so a change of category is news to it.
    [Fact]
    public void Routing_a_ticket_to_a_category_raises_a_category_changed_event_and_routing_to_the_same_one_again_raises_none()
    {
        var ticket = OpenTicket();
        var category = Category.Create("Hardware", nameTaken: false, team: null, Now);

        ticket.Route(category, null, Now.AddMinutes(1), assigneeIsMember: true);
        ticket.Route(category, null, Now.AddMinutes(2), assigneeIsMember: true);
        ticket.Route(null, null, Now.AddMinutes(3), assigneeIsMember: true);

        var changes = ticket.DomainEvents.OfType<TicketCategoryChangedEvent>().ToList();
        changes.Should().HaveCount(2);
        changes[0].CategoryId.Should().Be(category.Id.Value);
        changes[1].CategoryId.Should().BeNull("the category was taken off");
    }
```

| Test | Why it matters |
|---|---|
| `A_ticket_filed_with_a_category_says_which_in_its_created_event` | Sla learns the category when the clock starts |

And through the real API and database, where each rule is a ticket whose deadlines we read:

```csharp
// tests/Yasda.Integration.Tests/SlaCategoryPolicyTests.cs (the top of the new file; the tests below go inside the class)
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Yasda.Modules.Sla.Domain;

namespace Yasda.Integration.Tests;

// A category may have its own SLA for a priority. The tests make their own category (all tests share one database), and remove the
// category's policy again at the end.
[Collection("Integration")]
public class SlaCategoryPolicyTests(CustomWebAppFactory factory)
{
    private const string Requester = "requester@yasda.local", Agent = "agent@yasda.local", Lead = "lead@yasda.local";

    private sealed record Created(long Id);
    private sealed record Deadlines(DateTime ResponseDueUtc, DateTime ResolveDueUtc);
    private sealed record TicketView(DateTime CreatedUtc, Deadlines? Sla);
    private sealed record CategoryPolicy(long CategoryId, string Priority, int RespondMinutes, int ResolveMinutes, string UpdatedByName);

    // Where a deadline lands under the installation's calendar (Monday to Friday, 08:00 to 17:00, Manila): see SlaTests.
    private static readonly BusinessCalendar OfficeHours = new(
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"),
        new Dictionary<DayOfWeek, OpenHours>
        {
            [DayOfWeek.Monday] = new(new TimeOnly(8, 0), new TimeOnly(17, 0)),
            [DayOfWeek.Tuesday] = new(new TimeOnly(8, 0), new TimeOnly(17, 0)),
            [DayOfWeek.Wednesday] = new(new TimeOnly(8, 0), new TimeOnly(17, 0)),
            [DayOfWeek.Thursday] = new(new TimeOnly(8, 0), new TimeOnly(17, 0)),
            [DayOfWeek.Friday] = new(new TimeOnly(8, 0), new TimeOnly(17, 0)),
        },
        []);

    private static DateTime DueAfter(DateTime createdUtc, TimeSpan openTime)
    {
        var whole = new DateTime(createdUtc.Ticks - createdUtc.Ticks % 10, DateTimeKind.Utc);
        return OfficeHours.Add(whole, openTime);
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("code").GetString();
    }

    private async Task<long> NewCategory()
    {
        var lead = await factory.ClientFor(Lead);
        var response = await lead.PostAsJsonAsync("/api/categories", new { name = $"Category {Guid.NewGuid():N}" });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private async Task<long> FileTicket(long? categoryId, string priority = "High")
    {
        var requester = await factory.ClientFor(Requester);
        var response = await requester.PostAsJsonAsync("/api/tickets",
            new { subject = $"Category SLA {Guid.NewGuid():N}", message = "Please help.", priority, categoryId });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private async Task<TicketView> ReadUntil(long id, Func<TicketView, bool> arrived)
    {
        var agent = await factory.ClientFor(Agent);
        return (await Waiting.Eventually(() => agent.GetFromJsonAsync<TicketView>($"/api/tickets/{id}")!, t => t is not null && arrived(t)))!;
    }

    private async Task SetOwnPolicy(long categoryId, int respondMinutes, int resolveMinutes)
    {
        var lead = await factory.ClientFor(Lead);
        (await lead.PutAsJsonAsync($"/api/sla/category-policies/{categoryId}/High", new { respondMinutes, resolveMinutes })).EnsureSuccessStatusCode();
    }
    // ... the tests that follow
```

```csharp
// tests/Yasda.Integration.Tests/SlaCategoryPolicyTests.cs (added)
    [Fact]
    public async Task Moving_a_ticket_to_another_category_changes_its_deadlines_and_removing_the_policy_changes_them_back()
    {
        var lead = await factory.ClientFor(Lead);
        var category = await NewCategory();
        var ticketId = await FileTicket(null);
        var original = await ReadUntil(ticketId, t => t.Sla is not null);
        await SetOwnPolicy(category, 60, 120);
        try
        {
            (await lead.PostAsJsonAsync($"/api/tickets/{ticketId}/route", new { categoryId = category })).EnsureSuccessStatusCode();
            var moved = await ReadUntil(ticketId, t => t.Sla!.ResponseDueUtc != original.Sla!.ResponseDueUtc);
            moved.Sla!.ResponseDueUtc.Should().Be(DueAfter(moved.CreatedUtc, TimeSpan.FromMinutes(60)));

            (await lead.DeleteAsync($"/api/sla/category-policies/{category}/High")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            var back = await ReadUntil(ticketId, t => t.Sla!.ResponseDueUtc == original.Sla!.ResponseDueUtc);
            back.Sla!.ResolveDueUtc.Should().Be(original.Sla!.ResolveDueUtc);
        }
        finally
        {
            await lead.DeleteAsync($"/api/sla/category-policies/{category}/High");
        }
    }
```

| Test | Why it matters |
|---|---|
| `A_ticket_of_a_category_with_its_own_policy_uses_those_numbers_and_other_tickets_do_not` | The override is for its category and priority only |
| `Changing_a_category_policy_moves_the_tickets_already_running_in_it` | The same recalculation as for a policy |
| `The_category_policies_are_listed_for_staff_and_only_team_leads_and_admins_change_them` | 403 for agents and requesters on the changes |
| `CategoryPolicyUiTests.A_team_lead_gives_a_category_its_own_numbers_and_takes_them_away_again` | The screen, end to end: create, give numbers, see them listed, take them away |
| `A_category_policy_that_makes_no_sense_or_names_nothing_that_exists_is_refused` | 422 with the code, 400 for a year-long target, 404 for no such category |

And the browser. The page must show the form and the table, and a removal must ask first:

```csharp
// tests/Yasda.Web.UiTests/CategoryPolicyUiTests.cs (the top of the new file; the tests below go inside the class)
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class CategoryPolicyUiTests : UiTest
{
    // ... the tests that follow
```

The outbox round-trip test needs the new event (`TicketCategoryChangedEvent`, once with a category and once with none) in its list.

### Make each one fail once

In `SlaDbContext.TargetsForAsync`, delete the `if (categoryId is not null)` block. `A_ticket_of_a_category_with_its_own_policy_uses_those_numbers_and_other_tickets_do_not` fails: the category's ticket gets the installation's numbers. Put it back. Then in `ClockRecalculator`, make it always use the installation's policy: the integration test `Changing_a_category_policy_moves_the_tickets_already_running_in_it` fails, because saving the override recalculates with the wrong numbers. Put it back.

## How a request flows

A team lead moves a ticket to the Outage category, which has its own Critical numbers:

```mermaid
sequenceDiagram
  participant L as Team lead
  participant T as Tickets
  participant O as Outbox
  participant S as Sla
  L->>T: POST /api/tickets/42/route { categoryId }
  T->>T: Route: the category differs, raises TicketCategoryChangedEvent
  T->>O: saved with the ticket
  O->>S: TicketCategoryChanged (after commit)
  S->>S: TargetsForAsync(priority, category): the category's own numbers
  S->>S: clock.ChangeCategory: running targets worked out again
  S->>O: DeadlinesChanged (new due times)
```

## Mistakes to avoid

- Putting the category's numbers on the category row. A category needs a different answer for each priority.
- Giving Sla a foreign key into Tickets' tables, or a copy of category names.
- Forgetting the recalculator. A calendar change would then undo every override.
- Raising a category event when the category did not change.
- Repeating the policy rule in a second class. Two copies drift apart.

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `lead@yasda.local`. Open "Categories" and create one called "Outage". Open "SLA policies", scroll to "Different numbers for one category", pick Outage and Critical, set 15 and 60 minutes, and save. File a Critical ticket as `requester@yasda.local` in the Outage category: its response deadline is 15 open minutes after it was filed, not the 60 the installation promises. Remove the numbers again and the deadline moves back.

## Let's check!

1. Why is an override per category and priority, and not one pair of numbers per category?
2. Why does Sla keep only the category's number, with no foreign key and no name?
3. How does Sla know whether a category exists?
4. What does a ticket that changes category do to its clock?
5. Why does the recalculator have to know about category policies?
6. Why does `Ticket.Route` raise the category event only when the category differs?
7. Why was the policy's rule moved into `PolicyTargets`?
8. What does a clock that existed before this lesson use, and why?

And that's where this lesson ends. A category can promise something different, and a ticket's deadlines follow it wherever it goes. Next time, we let people attach files to tickets: images, documents and logs, stored safely and downloaded safely. Good luck, developer!

---

← [Lesson 26 — Automatic rules: closing, reminding and cancelling](26-rules.md) · Next: [Lesson 28 — Attachments: files on tickets, stored and served safely](28-attachments.md) →
