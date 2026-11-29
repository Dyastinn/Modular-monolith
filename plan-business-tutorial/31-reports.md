# Lesson 31 — Reports: Are We Keeping Our Promises?

Good day, developer! For thirty lessons we have been storing facts: when a ticket was filed, when it was answered, which deadline it had, whether it met it, which team it belongs to, which article helped. Today we ask those facts questions. A team lead wants to know: *did we keep our SLA this month? how long does an answer really take? how many tickets came in each week, and how many are still waiting? which ones were late?* A KbEditor wants to know which articles help and which ones people answer "no" to. We build five reports, each one a SQL function, each one with a screen and a CSV download. And on the way we meet three small problems that every report meets: the days a person picks are in *their* time zone, the data is in UTC, and a spreadsheet will gladly run a ticket's subject as a program. It takes about four hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **Elapsed minutes** | Sla remembers how long a target really took, in open minutes with the paused time taken out, and tells Tickets |
| **`ReportRange`** | Turns "1 to 30 November" in the company's time zone into the two UTC moments the SQL compares with |
| **`Csv`** | Builds a CSV file, quotes what needs quoting, and makes anything a spreadsheet would run as a formula plain text |
| **Four ticket reports** | SLA compliance, time to answer and resolve (median and 90th percentile), tickets per week, tickets that missed a target |
| **One article report** | Helpful votes and review dates, for KbEditors and Admins |
| **Two screens** | "Reports" (team leads and admins) and "Article quality" (KbEditors and admins), each with a download link |
| **One Settings page** | Every setting in one place, each with what is set now, so the menu stays short; and a theme (reader, light or dark) for everyone |
| **Popups** | Every button that changes data asks first, and the answer comes back as a popup headed Success, Warning or Error; Enter answers, Enter closes |

## Why we build it this way

### The pain: the facts are not quite the answers

**"How long did it take?" is not stored anywhere.** Tickets knows when a ticket was filed and when it was resolved. But what we promised was *open* time (lesson 22), and the time the ticket waited on its requester does not count (lesson 24). Subtracting two dates gives the wrong number: a ticket filed on Friday at 16:00 and answered on Monday at 10:00 took three open hours, not sixty-six. Only Sla has the calendar and the pause. And Tickets may not look into Sla's tables: modules are islands, with no SQL across schemas (lesson 13).

**The days are in the wrong zone.** A team lead picks "1 to 30 November". They mean 1 November from midnight in *Manila* to the end of 30 November in *Manila*. The database keeps UTC, where that is 16:00 on 31 October to 16:00 on 30 November. Get it wrong by eight hours and tickets filed on the first morning are missing from the report, and nobody notices.

**A CSV file is a program waiting to run.** A ticket's subject is typed by a requester. If it is `=HYPERLINK("http://evil","click")` and a team lead opens the downloaded CSV in a spreadsheet, the spreadsheet *runs* it. This is **CSV injection**, and the person who types the subject is not the person who opens the file.

### The fix

- **Sla remembers the time, and says so in the event it already sends.** When a target stops (the first reply, the resolution), the clock works out the open minutes it took, with the pause taken out, and stores them. `DeadlinesChanged`, the event Sla already publishes to Tickets (lesson 14), gains two optional numbers. Tickets keeps them in its own copy of the deadlines, and reports read that copy. No module looks into another's tables, and no SQL crosses a schema.
- **One small function converts the days.** `ReportRange.Of(firstDay, lastDay, zone)` returns the two UTC moments. The end is exclusive (midnight after the last day), so a ticket filed at 23:59 is in and one filed at midnight is out.
- **One small class writes CSV.** It quotes, it writes dates and numbers the same way on every computer, and a text cell that starts with `=`, `+`, `-` or `@` gets an apostrophe in front, which makes a spreadsheet treat it as plain text.

### Now, let's be honest about the cost here

- **Tickets that finished before this lesson have no elapsed time.** Nobody told Tickets how long they took, and Tickets cannot work it out. They are counted as answered and resolved, but they have no time in the "how long" report. A real installation would send a one-off event for each; we leave it out, as we did for categories in lesson 27.
- **Every report is worked out on each request.** No caching, no nightly summary table. For a few thousand tickets in a year, PostgreSQL does it in a blink. For millions, you would add summary tables and pay for keeping them right.
- **The numbers are as fresh as the outbox.** A ticket answered a moment ago may take a moment to show up, because the event travels through the outbox. That is the same trade lesson 13 made.
- **The weekly volume is one of the longest pieces of SQL in the course.** It is worth reading slowly, once.

## 1. Sla remembers how long it took

Three pieces: the clock stores the minutes, the event carries them, and Tickets keeps them.

### The clock

When the first reply arrives, or the ticket is resolved, the clock works out the open time from the start to that moment, minus the time the ticket was paused, in whole minutes. In `SlaClock.cs`:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (added: two properties, next to ResponseDueUtc and ResolveDueUtc)
    // How much open time it took, with the paused time taken out, in whole minutes. Set when the target stops, for the reports.
    public int? ResponseElapsedMinutes { get; private set; }
    public int? ResolveElapsedMinutes { get; private set; }
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (added: the one method that works it out)
    // The open time from the start until a target stopped, less the time the ticket waited on the requester. Never below zero.
    private int WorkedMinutes(DateTime atUtc, TimeSpan pausedTotal, BusinessCalendar calendar)
    {
        var worked = calendar.Between(StartedUtc, atUtc) - pausedTotal;
        if (worked < TimeSpan.Zero) return 0;
        return (int)Math.Round(worked.TotalMinutes);
    }
```

`calendar.Between(a, b)` is the open time between two moments, from lesson 22. Subtracting the pause leaves the time somebody could have been working. The `if (worked < TimeSpan.Zero)` guard is for odd orders of events: a negative number of minutes in a report would be a lie.

Now `RecordResponse` and `RecordResolution` call it. `RecordResponse` already worked out how much pause an answer *during* a pause includes; we give that total a name so we can use it twice:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (changed, in RecordResponse)
// Before:
//     if (PausedSinceUtc is not null && atUtc > PausedSinceUtc)
//     {
//         var pausedSoFar = PausedFor + calendar.Between(PausedSinceUtc.Value, atUtc);
//         ResponseDueUtc = WholeMicroseconds(calendar.Add(StartedUtc, RespondWithin + pausedSoFar));
//     }
//     RespondedUtc = atUtc;
//     Changed();
// After:
        var pausedTotal = PausedFor;
        if (PausedSinceUtc is not null && atUtc > PausedSinceUtc)
        {
            pausedTotal = PausedFor + calendar.Between(PausedSinceUtc.Value, atUtc);
            ResponseDueUtc = WholeMicroseconds(calendar.Add(StartedUtc, RespondWithin + pausedTotal));
        }

        RespondedUtc = atUtc;
        ResponseElapsedMinutes = WorkedMinutes(atUtc, pausedTotal, calendar);
        Changed();
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (changed, in RecordResolution, after the pause has ended)
        if (IsPaused) EndPause(atUtc, calendar);
        ResolvedUtc = atUtc;
        ResolveElapsedMinutes = WorkedMinutes(atUtc, PausedFor, calendar);
        Changed();
```

And a reopened ticket is being resolved again, so its old time is forgotten:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (changed, in Reopen)
        ResolvedUtc = null;
        ResolveElapsedMinutes = null;
        Changed();
```

The last change in the clock: `Changed()` raises the event, which now says the numbers:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaClock.cs (changed, in Changed)
// Before: NextDueUtc, AtRiskFromUtc, IsPaused));
// After:
            NextDueUtc, AtRiskFromUtc, IsPaused, ResponseElapsedMinutes, ResolveElapsedMinutes));
```

### The event, inside Sla and across to Tickets

Two events carry the same facts: the domain event inside Sla, and the integration event on Sla's service window (the Contracts project). Each gets two new members, and they are **optional** (`= null`):

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Domain/SlaEvents.cs (changed)
// Before: DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool Paused) : IDomainEvent;
// After:
    DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool Paused,
    int? ResponseElapsedMinutes = null, int? ResolveElapsedMinutes = null) : IDomainEvent;
```

```csharp
// src/Modules/Sla/Yasda.Modules.Sla.Contracts/DeadlinesChanged.cs (changed)
// Add to the comment above the record:
// The elapsed minutes are the open time the ticket really took to be answered, and to be resolved, with the paused time taken out;
// null while that target is still running. The reports use them.
// Before: DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool Paused) : IIntegrationEvent;
// After:
    DateTime? NextDueUtc, DateTime? AtRiskFromUtc, bool Paused,
    int? ResponseElapsedMinutes = null, int? ResolveElapsedMinutes = null) : IIntegrationEvent;
```

Why optional? Because of the outbox. A message already sitting in the outbox, written yesterday as JSON *without* these two fields, must still be readable today. When the JSON has no value for a member that has a default, the default is used. A change to an event that only *adds* optional members is safe to deploy while messages are in flight. A change that removes or renames a member is not.

The handler that publishes the integration event copies the two numbers across:

```csharp
// src/Modules/Sla/Yasda.Modules.Sla/Features/Events/PublishDeadlinesChanged.cs (changed)
// Before: domainEvent.NextDueUtc, domainEvent.AtRiskFromUtc, domainEvent.Paused);
// After:
            domainEvent.NextDueUtc, domainEvent.AtRiskFromUtc, domainEvent.Paused,
            domainEvent.ResponseElapsedMinutes, domainEvent.ResolveElapsedMinutes);
```

### Tickets keeps its own copy

`TicketSla` is Tickets' copy of what Sla said (lesson 14). It gains the two numbers:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketSla.cs (changed)
// New properties:
    // The open time (paused time taken out) it took to answer and to resolve, in minutes; null while that target is running.
    public int? ResponseElapsedMinutes { get; private set; }
    public int? ResolveElapsedMinutes { get; private set; }
// The Update method's last parameters, before: ... DateTime? atRiskFromUtc, bool paused)
// after:
        DateTime? nextDueUtc, DateTime? atRiskFromUtc, bool paused, int? responseElapsedMinutes, int? resolveElapsedMinutes)
// and in its body:
        ResponseElapsedMinutes = responseElapsedMinutes;
        ResolveElapsedMinutes = resolveElapsedMinutes;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Events/StoreDeadlines.cs (changed, in the call that updates the copy)
// Before: ... integrationEvent.NextDueUtc, integrationEvent.AtRiskFromUtc, integrationEvent.Paused);
// After:
            integrationEvent.NextDueUtc, integrationEvent.AtRiskFromUtc, integrationEvent.Paused,
            integrationEvent.ResponseElapsedMinutes, integrationEvent.ResolveElapsedMinutes);
```

Two modules store a column each, so each makes a migration. EF Core writes both; open them and you will see one `AddColumn<int>` per number, nullable:

```bash
dotnet ef migrations add AddElapsedMinutes --project src/Modules/Sla/Yasda.Modules.Sla --output-dir Infrastructure/Migrations
dotnet ef migrations add AddElapsedMinutes --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

Sla's gets `response_elapsed_minutes` and `resolve_elapsed_minutes` on `sla_clock`. Tickets' gets the same two on `ticket_sla`. Neither needs a hand edit.

One more thing keeps the outbox honest. Lesson 13's `OutboxTests` has a test that builds one sample of every event, writes it to the outbox and reads it back. Give its two `DeadlinesChangedEvent` samples the new numbers (for example `95, null` and `95, 610`), so that test proves the new members survive the round trip.

## 2. The days a person picks

Here is the whole function. Read the two comments, because they hold the two decisions:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Reports/ReportRange.cs (new)
namespace Yasda.Modules.Tickets.Features;

// The days a report covers, as the two UTC moments the SQL compares with. A person picks calendar days in the company's time zone
// ("1 to 30 November"); the database stores UTC, so the first day's midnight and the midnight after the last day are converted here.
// The end is exclusive: a ticket filed at 23:59 on the last day is in, one filed at midnight after it is out.
internal readonly record struct ReportRange(DateTime FromUtc, DateTime ToUtc)
{
    public static ReportRange Of(DateOnly firstDay, DateOnly lastDay, TimeZoneInfo zone)
    {
        var from = StartOfDay(firstDay, zone);
        var to = StartOfDay(lastDay.AddDays(1), zone);
        return new ReportRange(from, to);
    }

    // Midnight in the zone, as UTC. In a few zones daylight saving starts at midnight, so that midnight doesn't exist that day: the
    // day then starts at the first moment that does, an hour later.
    private static DateTime StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(midnight)) midnight = midnight.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(midnight, zone);
    }
}
```

Let's take them one at a time.

- **The end is exclusive.** The range is "from midnight at the start of the first day, up to but not including midnight after the last day". So "1 to 1 November" is exactly one day, and the SQL says `created_utc >= from AND created_utc < to`. No second is counted twice, none dropped.
- **The conversion is `TimeZoneInfo.ConvertTimeToUtc`.** It knows Manila is eight hours ahead. In a zone with daylight saving, a day can be 23 or 25 hours long, and it knows that too: the tests check New York's spring and autumn days.
- **A midnight that does not exist.** In a few zones the clock jumps *at* midnight: 23:59 goes straight to 01:00. `IsInvalidTime` tells us, and the day then starts at the first moment that exists. Without this line, those zones would throw an exception on one day of the year. You may never meet such a zone, but it costs one line.

## 3. A CSV file that is safe to open

```csharp
// src/Shared/Yasda.Shared.BuildingBlocks/Abstractions/Csv.cs (new)
using System.Globalization;
using System.Text;

namespace Yasda.Shared.BuildingBlocks;

// Builds a CSV file (what a report downloads): a header line, then one line per row, each cell quoted when it needs to be.
public static class Csv
{
    public static string Build(string[] headers, IEnumerable<object?[]> rows)
    {
        var csv = new StringBuilder();
        AddLine(csv, headers);
        foreach (var row in rows)
            AddLine(csv, row);
        return csv.ToString();
    }

    private static void AddLine(StringBuilder csv, IEnumerable<object?> cells)
    {
        var texts = new List<string>();
        foreach (var cell in cells)
            texts.Add(Quote(TextOf(cell)));
        csv.Append(string.Join(",", texts)).Append("\r\n");
    }

    private static string TextOf(object? cell)
    {
        if (cell is null) return "";
        if (cell is DateTime time) return time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        if (cell is DateOnly day) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cell is bool yesNo) return yesNo ? "yes" : "no";
        if (cell is IFormattable number) return number.ToString(null, CultureInfo.InvariantCulture);

        // A person typed this text (a subject, a name). A spreadsheet treats a cell that starts with = + - or @ as a formula, which
        // could run something when the file is opened; a leading apostrophe makes it plain text.
        var text = cell.ToString() ?? "";
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) return "'" + text;
        return text;
    }

    // A cell with a comma, a quote or a line break is wrapped in quotes, and quotes inside it are doubled.
    private static string Quote(string text)
    {
        if (!text.Contains(',') && !text.Contains('"') && !text.Contains('\n') && !text.Contains('\r')) return text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
```

`Csv.Build(headers, rows)` takes the header line and the rows as arrays of values, so a report passes its own rows and does not need to know about quotes.

- **Dates and numbers are written the same way on every computer.** `CultureInfo.InvariantCulture` is "no country's habits": a decimal point is always a point, a date is always `2026-11-01T08:30:00Z`. On a machine set to a locale where `12.5` is written `12,5`, a CSV full of commas would be broken.
- **`Quote`** wraps a cell in quotes when it contains a comma, a quote or a line break, and doubles any quote inside. This is the CSV format's own rule.
- **The formula guard** is the heart of it. Any *text* cell that begins with `=`, `+`, `-`, `@`, a tab or a carriage return gets a single apostrophe in front. Spreadsheets read a leading apostrophe as "this is text, not a formula", and show the cell without it. Numbers are not text, so `-5` is still a number and is written as `-5`: the guard looks only at text a person typed.
- **Lines end in `\r\n`**, as the CSV standard asks.

## 4. The four ticket reports, in SQL

Each report is one SQL function, like every read in this course. A report is only a read with a `GROUP BY`. Every function takes `p_from` and `p_to` (the UTC range) and `p_team_ids`, the teams the reader may see (`NULL` means all), and every one leaves out cancelled tickets, because nobody was meant to answer them.

```sql
-- src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Sql/Functions/tickets.reports.v1.sql
-- The reports. Each covers the tickets filed from p_from up to (not including) p_to, which the handler converted from the company's
-- days to UTC (ReportRange). p_team_ids limits it to those teams (a team lead's own); null means every team. The numbers are counts
-- and times; percentages are worked out by the caller. Cancelled tickets are left out: nobody was meant to answer them.

-- How many tickets met their response and resolution targets, by team, category and priority. "Measured" counts the tickets whose
-- target has finished; "met" those among them that finished in time.
CREATE OR REPLACE FUNCTION tickets.report_sla_compliance(p_from timestamptz, p_to timestamptz, p_team_ids bigint[])
RETURNS TABLE (team_name text, category_name text, priority text, tickets bigint,
               response_measured bigint, response_met bigint, resolution_measured bigint, resolution_met bigint)
LANGUAGE sql STABLE
AS $$
    SELECT coalesce(t.team_name, 'No team')::text, coalesce(t.category_name, 'Not sure')::text, t.priority::text,
           COUNT(*), COUNT(s.response_met), COUNT(*) FILTER (WHERE s.response_met),
           COUNT(s.resolution_met), COUNT(*) FILTER (WHERE s.resolution_met)
    FROM tickets.ticket t
    JOIN tickets.ticket_sla s ON s.ticket_id = t.id
    WHERE t.created_utc >= p_from AND t.created_utc < p_to AND t.status <> 'Cancelled'
      AND (p_team_ids IS NULL OR t.team_id = ANY(p_team_ids))
    GROUP BY 1, 2, 3
    ORDER BY 1, 2, tickets.priority_rank(t.priority);
$$;

-- How long it took to answer and to resolve, in open minutes with the waiting-on-the-requester time taken out: the median (half were
-- faster) and the 90th percentile (nine in ten were faster), by team and priority.
CREATE OR REPLACE FUNCTION tickets.report_times(p_from timestamptz, p_to timestamptz, p_team_ids bigint[])
RETURNS TABLE (team_name text, priority text, answered bigint, response_median double precision, response_p90 double precision,
               resolved bigint, resolve_median double precision, resolve_p90 double precision)
LANGUAGE sql STABLE
AS $$
    SELECT coalesce(t.team_name, 'No team')::text, t.priority::text,
           COUNT(s.response_elapsed_minutes),
           percentile_cont(0.5) WITHIN GROUP (ORDER BY s.response_elapsed_minutes),
           percentile_cont(0.9) WITHIN GROUP (ORDER BY s.response_elapsed_minutes),
           COUNT(s.resolve_elapsed_minutes),
           percentile_cont(0.5) WITHIN GROUP (ORDER BY s.resolve_elapsed_minutes),
           percentile_cont(0.9) WITHIN GROUP (ORDER BY s.resolve_elapsed_minutes)
    FROM tickets.ticket t
    JOIN tickets.ticket_sla s ON s.ticket_id = t.id
    WHERE t.created_utc >= p_from AND t.created_utc < p_to AND t.status <> 'Cancelled'
      AND (p_team_ids IS NULL OR t.team_id = ANY(p_team_ids))
    GROUP BY 1, 2
    ORDER BY 1, tickets.priority_rank(t.priority);
$$;

-- Per week (Monday to Sunday in p_zone), by team and category: tickets filed, tickets resolved, and tickets still open at the end of the
-- week (the backlog). A week with nothing in any of the three is left out. Every week the range touches is listed whole.
CREATE OR REPLACE FUNCTION tickets.report_volume(p_from timestamptz, p_to timestamptz, p_zone text, p_team_ids bigint[])
RETURNS TABLE (week_start date, team_name text, category_name text, created bigint, resolved bigint, backlog bigint)
LANGUAGE sql STABLE
AS $$
    WITH weeks AS (
        SELECT w::date AS week_start,
               (w AT TIME ZONE p_zone) AS starts_utc,
               ((w + interval '7 days') AT TIME ZONE p_zone) AS ends_utc
        FROM generate_series(date_trunc('week', p_from AT TIME ZONE p_zone),
                             date_trunc('week', (p_to - interval '1 second') AT TIME ZONE p_zone), interval '7 days') AS w
    ),
    scoped AS (
        SELECT t.* FROM tickets.ticket t WHERE p_team_ids IS NULL OR t.team_id = ANY(p_team_ids)
    ),
    groups AS (
        SELECT DISTINCT s.team_id, s.team_name, s.category_id, s.category_name FROM scoped s
    ),
    counted AS (
        SELECT w.week_start, g.team_name, g.category_name,
               (SELECT COUNT(*) FROM scoped t
                WHERE t.team_id IS NOT DISTINCT FROM g.team_id AND t.category_id IS NOT DISTINCT FROM g.category_id
                  AND t.created_utc >= w.starts_utc AND t.created_utc < w.ends_utc) AS created,
               (SELECT COUNT(*) FROM scoped t
                WHERE t.team_id IS NOT DISTINCT FROM g.team_id AND t.category_id IS NOT DISTINCT FROM g.category_id
                  AND t.resolved_utc >= w.starts_utc AND t.resolved_utc < w.ends_utc) AS resolved,
               (SELECT COUNT(*) FROM scoped t
                WHERE t.team_id IS NOT DISTINCT FROM g.team_id AND t.category_id IS NOT DISTINCT FROM g.category_id
                  AND t.created_utc < w.ends_utc
                  AND (t.resolved_utc IS NULL OR t.resolved_utc >= w.ends_utc)
                  AND NOT (t.status = 'Cancelled' AND t.updated_utc < w.ends_utc)) AS backlog
        FROM weeks w CROSS JOIN groups g
    )
    SELECT c.week_start, coalesce(c.team_name, 'No team')::text, coalesce(c.category_name, 'Not sure')::text, c.created, c.resolved, c.backlog
    FROM counted c
    WHERE c.created > 0 OR c.resolved > 0 OR c.backlog > 0
    ORDER BY c.week_start, 2, 3;
$$;

-- The tickets that missed a target: answered or resolved late, or still waiting past the due time (and not paused). The newest first.
CREATE OR REPLACE FUNCTION tickets.report_breached(p_from timestamptz, p_to timestamptz, p_team_ids bigint[], p_now timestamptz)
RETURNS TABLE (id bigint, subject text, team_name text, category_name text, priority text, status text, created_utc timestamptz,
               response_due_utc timestamptz, response_breached boolean, resolve_due_utc timestamptz, resolve_breached boolean)
LANGUAGE sql STABLE
AS $$
    SELECT t.id, t.subject::text, coalesce(t.team_name, 'No team')::text, coalesce(t.category_name, 'Not sure')::text,
           t.priority::text, t.status::text, t.created_utc, s.response_due_utc, b.response_breached, s.resolve_due_utc, b.resolve_breached
    FROM tickets.ticket t
    JOIN tickets.ticket_sla s ON s.ticket_id = t.id
    CROSS JOIN LATERAL (
        SELECT (s.response_met = false OR (s.response_met IS NULL AND NOT s.paused AND s.response_due_utc < p_now)) AS response_breached,
               (s.resolution_met = false OR (s.resolution_met IS NULL AND NOT s.paused AND s.resolve_due_utc < p_now)) AS resolve_breached
    ) b
    WHERE t.created_utc >= p_from AND t.created_utc < p_to AND t.status <> 'Cancelled'
      AND (p_team_ids IS NULL OR t.team_id = ANY(p_team_ids))
      AND (b.response_breached OR b.resolve_breached)
    ORDER BY t.created_utc DESC, t.id DESC
    LIMIT 1000;
$$;
```

The four, in the order they appear:

- **`report_sla_compliance`.** One row per team, category and priority. `COUNT(*)` is the tickets. `COUNT(s.response_met)` counts only the rows where `response_met` is *not null*: the tickets whose response target has finished. That is "measured". `COUNT(*) FILTER (WHERE s.response_met)` counts those among all that are true: "met". The percentage is worked out later, in C#, from the two counts, because a percentage of nothing is a dash, not zero. A ticket nobody has answered yet is counted in `tickets` but not in `measured`, so a young ticket cannot drag the percentage down before its deadline has had a chance to pass.
- **`report_times`.** `percentile_cont(0.5) WITHIN GROUP (ORDER BY ...)` is the **median**: half the tickets were faster. `percentile_cont(0.9)` is the **90th percentile**: nine in ten were faster. We show both, because an average hides the slow ones and the median hides the slowest tenth. This is the first function to use `s.response_elapsed_minutes`, the number we added in step 1.
- **`report_volume`.** Per week, per team and category: tickets filed, tickets resolved, and tickets still open at the end of the week (the backlog). It builds a list of weeks with `generate_series`, a list of team-and-category groups with `DISTINCT`, and counts three things for each pair. `AT TIME ZONE p_zone` puts the week boundaries on the company's calendar and converts back to UTC for the comparison. `IS NOT DISTINCT FROM` is "equal, where two nulls count as equal": a ticket with no team still belongs in the "No team" group. A week with nothing in it at all is left out, and a week the range only touches is listed whole.
- **`report_breached`.** A ticket missed a target if it was answered late (`response_met = false`), *or* it has no answer yet and the due time has passed and the ticket is not paused. The `CROSS JOIN LATERAL` computes the two booleans once, so the `WHERE` and the `SELECT` can both use them. A ticket that is paused is not late: its clock is stopped. The newest first, at most 1000 rows.

The names `coalesce(t.team_name, 'No team')` and `'Not sure'` match what the screens say for a ticket nobody has routed (lesson 18).

Then the migration, one hand-written file, in the pattern of every lesson since 14:

```bash
dotnet ef migrations add AddReports --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddReports.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // The ticket reports are read-side SQL functions. The model did not change, so this migration is all hand-written SQL.
    public partial class AddReports : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddReports).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("tickets.reports.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_breached(timestamptz, timestamptz, bigint[], timestamptz);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_volume(timestamptz, timestamptz, text, bigint[]);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_times(timestamptz, timestamptz, bigint[]);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_sla_compliance(timestamptz, timestamptz, bigint[]);");
        }
    }
}
```

## 5. The handlers and the endpoints

Four handlers share three things, so they share them: which days (`ReportQuery`), which teams (`ReportScope`), and the shape of a row. Here is the file:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Reports/ReportQueries.cs (new)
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
```

The pieces worth stopping at:

- **`ReportQuery`** is the request: the first day, the last day, and `format=csv` for a file. All three are optional. Without days, `ReportScope.RangeOf` gives the last thirty days, today included, in the company's zone (`time.LocalTimeZone` is the `CompanyZone` of lesson 22). `time.Today()` is the small extension from lesson 21.
- **The validator** checks the three things a person could get wrong: the format, the order of the days, and a year at most. The year limit is a cheap guard against a request that asks the database to count ten years of weeks.
- **`ReportScope.TeamIdsAsync` is the rule about whose tickets.** An Admin gets `NULL`, every team. A team lead gets the list of teams they belong to, and the SQL's `t.team_id = ANY(p_team_ids)` does the filtering. A lead who belongs to no team gets an empty list, which matches nothing: an empty report, not everyone's. The rule is in one class, so the four reports cannot disagree about it.
- **`BigintArrayParameter`** is the array parameter from lesson 18, the one that passes a list to a function as a real `bigint[]`.
- **`ComplianceRow` works out the percentages.** The SQL gives the two counts; the row turns them into `ResponseMetPercent`. A property that reads from other properties, with no state of its own, is the right size for this. `Percent` returns `null` when nothing was measured, and the screen shows a dash.

Now the endpoints. All four have the same shape, and each hands back JSON or a file:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/Reports/ReportsEndpoints.cs (new)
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
```

This is repetitive, and on purpose. Each endpoint spells out its own column headers, in the order a reader of the spreadsheet expects, and its own file name. Abstracting that away would need a list of column definitions for each row type, which is a longer and harder-to-read file than four short lambdas. Four copies of five lines are easier to change than one clever function.

Look at what the two returns say. `Results<Ok<...>, FileContentHttpResult>` is "either JSON or a file", and the compiler checks both exist. `RequireRole(TicketRoles.Leads)` is the whole authorization: only team leads and admins; an agent, a requester and a KbEditor get 403. In `CsvFile`, `Encoding.UTF8.GetPreamble()` is the three bytes `EF BB BF`, the **byte order mark**. Excel opens a UTF-8 file with accents correctly only when it sees them, so "Peña" is not shown as "PeÃ±a".

Register the handlers and the endpoints in `TicketsModule.cs`:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added)
        services.AddScoped<ReportScope>();
        services.AddScoped<SlaComplianceReportHandler>();
        services.AddScoped<TimesReportHandler>();
        services.AddScoped<VolumeReportHandler>();
        services.AddScoped<BreachedReportHandler>();
        // ...
        ReportsEndpoints.Map(tickets);
```

## 6. The article report

The same shape in the Knowledge module, for the people who keep the articles in shape. One function and one feature file, with one difference: it uses the votes and review dates from lesson 30, so it is the only report that reads Knowledge's tables, and it does so from inside Knowledge.

```sql
-- src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Sql/Functions/knowledge.report_quality.v1.sql
-- How well each published article is doing: what readers said to "Was this helpful?", and whether it is due for another look at
-- p_now. The articles with the most "no" answers first. Archived articles and ones never published are left out.
CREATE OR REPLACE FUNCTION knowledge.report_quality(p_now timestamptz)
RETURNS TABLE (id bigint, title text, visibility text, helpful_votes bigint, unhelpful_votes bigint, reviewed_utc timestamptz, review_due boolean)
LANGUAGE sql STABLE
AS $$
    SELECT a.id, v.title::text, v.visibility::text,
           (SELECT COUNT(*) FROM knowledge.article_vote x WHERE x.article_id = a.id AND x.helpful),
           (SELECT COUNT(*) FROM knowledge.article_vote x WHERE x.article_id = a.id AND NOT x.helpful),
           a.reviewed_utc, knowledge.review_due(a.reviewed_utc, p_now)
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    WHERE a.status <> 'Archived' AND a.current_version > 0
    ORDER BY 5 DESC, 4 ASC, v.title, a.id;
$$;
```

The articles with the most "no" answers come first (`ORDER BY 5 DESC` is the fifth column, `unhelpful_votes`). The report leaves out archived articles and ones never published: nobody can vote on them.

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Features/QualityReport/QualityReportFeature.cs (new)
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
```

`HelpfulPercent` works out the same way as the SLA percentages: a property of the row, `null` when no one has voted. This report has no days and no teams, so it has no `ReportQuery`, only the format. The roles are `KnowledgeRoles.Editors`: KbEditors and Admins.

Its migration and registration:

```bash
dotnet ef migrations add AddQualityReport --project src/Modules/Knowledge/Yasda.Modules.Knowledge --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/Infrastructure/Migrations/<timestamp>_AddQualityReport.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Knowledge.Infrastructure.Migrations
{
    // The article quality report is a read-side SQL function. The model did not change, so this migration is all hand-written SQL.
    public partial class AddQualityReport : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddQualityReport).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("knowledge.report_quality.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS knowledge.report_quality(timestamptz);");
        }
    }
}
```

```csharp
// src/Modules/Knowledge/Yasda.Modules.Knowledge/KnowledgeModule.cs (added)
        services.AddScoped<QualityReportHandler>();
        // ...
        QualityReportEndpoint.Map(knowledge);
```

Run the build now. If anything in your tests builds a `TicketSla` or a `DeadlinesChanged` by position, the compiler will say which, and each is a one-argument fix.

## 7. The screens

First the browser app's side: the rows as the API sends them, and two small formatters, because a report is mostly numbers and the numbers have to read well.

```csharp
// src/Yasda.Web/Models/Models.cs (added)
// The reports' rows, as the API sends them.
public sealed record ComplianceRow(string TeamName, string CategoryName, string Priority, long Tickets, long ResponseMeasured, long ResponseMet,
    long ResolutionMeasured, long ResolutionMet, double? ResponseMetPercent, double? ResolutionMetPercent);

public sealed record TimesRow(string TeamName, string Priority, long Answered, double? ResponseMedian, double? ResponseP90,
    long Resolved, double? ResolveMedian, double? ResolveP90);

public sealed record VolumeRow(DateOnly WeekStart, string TeamName, string CategoryName, long Created, long Resolved, long Backlog);

public sealed record BreachedRow(long Id, string Subject, string TeamName, string CategoryName, string Priority, string Status,
    DateTime CreatedUtc, DateTime ResponseDueUtc, bool ResponseBreached, DateTime ResolveDueUtc, bool ResolveBreached);

public sealed record QualityRow(long Id, string Title, string Visibility, long HelpfulVotes, long UnhelpfulVotes, double? HelpfulPercent,
    DateTime? ReviewedUtc, bool ReviewDue);
```

```csharp
// src/Yasda.Web/Shared/Format.cs (added)
    // A percentage the way a report shows it: 87.5%, or a dash when nothing was measured.
    public static string Percent(double? percent)
    {
        if (percent is null) return "–";
        return percent.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    // A time in minutes the way a report shows it (1h 30m), or a dash when nothing was measured.
    public static string Minutes(double? minutes)
    {
        if (minutes is null) return "–";
        return Span(TimeSpan.FromMinutes(Math.Round(minutes.Value)));
    }
```

`Span` is lesson 14's "1h 10m" formatter. A dash, and not `0%`, for "nothing measured": zero would say "we kept none of our promises".

The Reports page. The days live in the address (`?from=2026-11-01&to=2026-11-30`), as every list's state has since lesson 08, so a bookmark or a link pasted to a colleague shows the same report:

```razor
@* src/Yasda.Web/Pages/Admin/Reports.razor (new) *@
@page "/reports"
@attribute [Authorize(Roles = Roles.TeamLead + "," + Roles.Admin)]
@inject ApiClient Api
@inject NavigationManager Nav
@inject TimeProvider Time
@inject CookieAuthenticationStateProvider Auth

<PageTitle>Reports · YASDA</PageTitle>

<PageHeader Title="Reports">
    <Description>
        How the service desk is doing, for the tickets filed on the days you choose. Times count open hours only, with the time a ticket
        waited on its requester taken out. @(IsAdmin ? "You see every team." : "You see your own teams.")
    </Description>
</PageHeader>

@* The days live in the address, so a bookmark or a pasted link shows the same report. *@
<EditForm Model="this" OnSubmit="Show" class="search" role="search">
    <div class="field">
        <label for="from">First day</label>
        <input id="from" type="date" @bind="_from" required />
    </div>
    <div class="field">
        <label for="to">Last day</label>
        <input id="to" type="date" @bind="_to" required />
    </div>
    <button type="submit">Show</button>
</EditForm>

<h2 id="compliance">SLA compliance</h2>
<p><a href="@CsvAddress("sla-compliance")" download>Download as CSV</a></p>
@if (_compliance is null)
{
    <p role="status">Loading…</p>
}
else if (_compliance.Count == 0)
{
    <p>No tickets were filed on these days.</p>
}
else
{
    <TableBox Label="SLA compliance">
        <table>
            <thead>
                <tr>
                    <th scope="col">Team</th>
                    <th scope="col">Category</th>
                    <th scope="col">Priority</th>
                    <th scope="col" class="num">Tickets</th>
                    <th scope="col" class="num">Answered in time</th>
                    <th scope="col" class="num">Resolved in time</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var row in _compliance)
                {
                    <tr>
                        <td>@row.TeamName</td>
                        <td>@row.CategoryName</td>
                        <td>@row.Priority</td>
                        <td class="num">@row.Tickets</td>
                        <td class="num">@Format.Percent(row.ResponseMetPercent) (@row.ResponseMet of @row.ResponseMeasured)</td>
                        <td class="num">@Format.Percent(row.ResolutionMetPercent) (@row.ResolutionMet of @row.ResolutionMeasured)</td>
                    </tr>
                }
            </tbody>
        </table>
    </TableBox>
}

<h2 id="times">Time to answer and to resolve</h2>
<p><a href="@CsvAddress("times")" download>Download as CSV</a></p>
@if (_times is not null && _times.Count > 0)
{
    <TableBox Label="Times">
        <table>
            <thead>
                <tr>
                    <th scope="col">Team</th>
                    <th scope="col">Priority</th>
                    <th scope="col" class="num">Answered</th>
                    <th scope="col" class="num">Answer: median</th>
                    <th scope="col" class="num">Answer: 90th percentile</th>
                    <th scope="col" class="num">Resolved</th>
                    <th scope="col" class="num">Resolve: median</th>
                    <th scope="col" class="num">Resolve: 90th percentile</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var row in _times)
                {
                    <tr>
                        <td>@row.TeamName</td>
                        <td>@row.Priority</td>
                        <td class="num">@row.Answered</td>
                        <td class="num">@Format.Minutes(row.ResponseMedian)</td>
                        <td class="num">@Format.Minutes(row.ResponseP90)</td>
                        <td class="num">@row.Resolved</td>
                        <td class="num">@Format.Minutes(row.ResolveMedian)</td>
                        <td class="num">@Format.Minutes(row.ResolveP90)</td>
                    </tr>
                }
            </tbody>
        </table>
    </TableBox>
    <p class="hint">The median: half were faster. The 90th percentile: nine in ten were faster.</p>
}
else if (_times is not null)
{
    <p>No tickets were filed on these days.</p>
}

<h2 id="volume">Tickets per week</h2>
<p><a href="@CsvAddress("volume")" download>Download as CSV</a></p>
@if (_volume is not null && _volume.Count > 0)
{
    <TableBox Label="Tickets per week">
        <table>
            <thead>
                <tr>
                    <th scope="col">Week starting</th>
                    <th scope="col">Team</th>
                    <th scope="col">Category</th>
                    <th scope="col" class="num">Filed</th>
                    <th scope="col" class="num">Resolved</th>
                    <th scope="col" class="num">Open at the end of the week</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var row in _volume)
                {
                    <tr>
                        <td>@row.WeekStart.ToString("MMM d, yyyy")</td>
                        <td>@row.TeamName</td>
                        <td>@row.CategoryName</td>
                        <td class="num">@row.Created</td>
                        <td class="num">@row.Resolved</td>
                        <td class="num">@row.Backlog</td>
                    </tr>
                }
            </tbody>
        </table>
    </TableBox>
}
else if (_volume is not null)
{
    <p>Nothing was filed, resolved or open in these weeks.</p>
}

<h2 id="breached">Tickets that missed a target</h2>
<p><a href="@CsvAddress("breached")" download>Download as CSV</a></p>
@if (_breached is not null && _breached.Count > 0)
{
    <TableBox Label="Tickets that missed a target">
        <table>
            <thead>
                <tr>
                    <th scope="col" class="num">Ticket</th>
                    <th scope="col">Subject</th>
                    <th scope="col">Team</th>
                    <th scope="col">Priority</th>
                    <th scope="col">Status</th>
                    <th scope="col">Missed</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var row in _breached)
                {
                    <tr>
                        <td class="num"><a href="@($"tickets/{row.Id}")">#@row.Id</a></td>
                        <td class="truncate"><a href="@($"tickets/{row.Id}")">@row.Subject</a></td>
                        <td>@row.TeamName</td>
                        <td>@row.Priority</td>
                        <td>@row.Status</td>
                        <td>@MissedText(row)</td>
                    </tr>
                }
            </tbody>
        </table>
    </TableBox>
}
else if (_breached is not null)
{
    <p>No ticket missed a target on these days.</p>
}

@code {
    [SupplyParameterFromQuery] public string? From { get; set; }
    [SupplyParameterFromQuery] public string? To { get; set; }

    private DateOnly _from, _to;
    private List<ComplianceRow>? _compliance;
    private List<TimesRow>? _times;
    private List<VolumeRow>? _volume;
    private List<BreachedRow>? _breached;

    private bool IsAdmin => Auth.User?.Role == Roles.Admin;

    protected override async Task OnParametersSetAsync()
    {
        await Auth.GetAuthenticationStateAsync();

        // Without days in the address: the last 30 days, today included.
        var today = DateOnly.FromDateTime(Time.GetLocalNow().DateTime);
        _to = ParsedOr(To, today);
        _from = ParsedOr(From, _to.AddDays(-29));

        _compliance = await Api.Get<List<ComplianceRow>>(Address("sla-compliance"));
        _times = await Api.Get<List<TimesRow>>(Address("times"));
        _volume = await Api.Get<List<VolumeRow>>(Address("volume"));
        _breached = await Api.Get<List<BreachedRow>>(Address("breached"));
    }

    private static DateOnly ParsedOr(string? text, DateOnly fallback)
    {
        if (DateOnly.TryParse(text, out var day)) return day;
        return fallback;
    }

    private string Address(string report)
    {
        return $"api/reports/{report}?from={_from:yyyy-MM-dd}&to={_to:yyyy-MM-dd}";
    }

    private string CsvAddress(string report)
    {
        return Address(report) + "&format=csv";
    }

    private static string MissedText(BreachedRow row)
    {
        if (row.ResponseBreached && row.ResolveBreached) return "Answer and resolution";
        if (row.ResponseBreached) return "Answer";
        return "Resolution";
    }

    private void Show()
    {
        Nav.NavigateTo($"reports?from={_from:yyyy-MM-dd}&to={_to:yyyy-MM-dd}");
    }
}
```

Four sections, each with the same pattern: a heading with an id, a CSV link built by `CsvAddress(report)` (the same address as the JSON, plus `&format=csv`, with a `download` attribute), then a table, or one sentence when there is nothing. Look at three details:

- **`<input type="date" @bind="_from">`** is the browser's own date picker. A `DateOnly` binds directly, and the field needs no library.
- **The tables each use `TableBox`** (lesson 07) with a label, so a screen reader names the region, and a phone scrolls the table instead of the page.
- **`MissedText`** turns two booleans into one word: "Answer", "Resolution", or "Answer and resolution". The report's person wants to know *which*, not two columns of yes.

The article page is the same idea, shorter:

```razor
@* src/Yasda.Web/Pages/Knowledge/ArticleQuality.razor (new) *@
@page "/kb/quality"
@attribute [Authorize(Roles = Roles.KbEditor + "," + Roles.Admin)]
@inject ApiClient Api

<PageTitle>Article quality · YASDA</PageTitle>

<PageHeader Title="Article quality">
    <Description>
        What readers said to "Was this helpful?" for each published article, the ones with the most "no" answers first, and whether an
        article is due for another look (see Article reviews).
    </Description>
</PageHeader>

<p><a href="api/kb/reports/quality?format=csv" download>Download as CSV</a></p>

@if (_rows is null)
{
    <p role="status">Loading…</p>
}
else if (_rows.Count == 0)
{
    <p>No article has been published yet.</p>
}
else
{
    <TableBox Label="Article quality">
        <table>
            <thead>
                <tr>
                    <th scope="col">Article</th>
                    <th scope="col" class="num">Helpful</th>
                    <th scope="col" class="num">Not helpful</th>
                    <th scope="col" class="num">Helpful %</th>
                    <th scope="col">Last reviewed</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var row in _rows)
                {
                    <tr>
                        <td class="truncate"><a href="@($"kb/manage/{row.Id}")">@row.Title</a></td>
                        <td class="num">@row.HelpfulVotes</td>
                        <td class="num">@row.UnhelpfulVotes</td>
                        <td class="num">@Format.Percent(row.HelpfulPercent)</td>
                        <td>
                            @if (row.ReviewDue)
                            {
                                <strong>Review due</strong><text>, </text>
                            }
                            @if (row.ReviewedUtc is null)
                            {
                                <text>Never</text>
                            }
                            else
                            {
                                <TimeAgo Utc="row.ReviewedUtc.Value" />
                            }
                        </td>
                    </tr>
                }
            </tbody>
        </table>
    </TableBox>
}

@code {
    private List<QualityRow>? _rows;

    protected override async Task OnInitializedAsync()
    {
        _rows = await Api.Get<List<QualityRow>>("api/kb/reports/quality");
    }
}
```

And two links, each for the people who may see the page:

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (added, with the other role-specific links) *@
        <AuthorizeView Roles="@($"{Roles.KbEditor},{Roles.Admin}")">
            <li><NavItem Href="kb/quality">Article quality</NavItem></li>
        </AuthorizeView>
```

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (added, in the part for team leads and admins) *@
            <li><NavItem Href="reports">Reports</NavItem></li>
```

### One place for the settings

By now the menu has grown, and an Admin's has seventeen links. Most of them are things you set up once and rarely touch again: users, teams, categories, SLA policies, business hours, automatic rules, attachments, article reviews. They crowd out the links you use every day. So we gather them on **one page**, Settings, and the menu keeps a single link to it. This is a change to the screens only. Each setting is still owned by its own module and saved through its own endpoint, because the module that owns a rule is the one that should own its numbers (lesson 04's rule). The page only asks each of them, one after another, what is set now.

Settings is for **everyone who signs in**, because the last section of this lesson puts something on it that every person can choose: how the app looks. What else a person sees on it depends on their role. A team lead sees Categories and SLA policies. An Admin sees all of them. An agent or a requester sees only the look.

Three small changes, and a new page. First, `NavItem` learns that some pages belong under an entry. While you are on `users` or `users/5`, the **Settings** entry stays a link (it is not where you are) but turns bold, and gets `aria-current="true"`, which is how a screen reader hears "the part you are in":

```razor
@* src/Yasda.Web/Layout/NavItem.razor (the whole file) *@
@implements IDisposable
@inject NavigationManager Nav

@* One navigation entry. The page you're on is bold text, not a link: a link to where you already are does nothing. *@
@if (IsCurrent)
{
    <strong aria-current="page">@ChildContent</strong>
}
else if (InSection)
{
    <a href="@Href" aria-current="true"><strong>@ChildContent</strong></a>
}
else
{
    <a href="@Href">@ChildContent</a>
}

@code {
    [Parameter, EditorRequired] public string Href { get; set; } = "";
    [Parameter] public RenderFragment? ChildContent { get; set; }

    // Pages that belong under this entry, such as users and users/5 under Settings: the entry stays a link, in bold.
    [Parameter] public string[] Section { get; set; } = [];

    // The path without its query: tickets?assigned=me is the Tickets page; users/5 is not the Users page.
    private bool InSection
    {
        get
        {
            var path = Nav.ToBaseRelativePath(Nav.Uri).Split('?')[0];
            foreach (var page in Section)
            {
                if (path == page || path.StartsWith(page + "/")) return true;
            }
            return false;
        }
    }

    private bool IsCurrent => Nav.ToBaseRelativePath(Nav.Uri).Split('?')[0] == Href;

    protected override void OnInitialized() => Nav.LocationChanged += Refresh;

    private void Refresh(object? sender, LocationChangedEventArgs e) => InvokeAsync(StateHasChanged);

    public void Dispose() => Nav.LocationChanged -= Refresh;
}
```

Second, the menu. These links go: Categories, SLA policies, Users, Teams, Business hours, Automatic rules, Attachments, Article reviews. **Reports** (team leads and admins), **Settings** (everyone) and **Sign-in log** (admins) stay. The whole file, so you can see the final order:

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (the whole file) *@
@inject CookieAuthenticationStateProvider Auth
@inject NavigationManager Nav

@* Each person sees the parts of the system their role uses, in the same order on every page. The API enforces the
   same rules; hiding a link is only a convenience. *@
<nav aria-label="Main">
    <ul class="links">
        <li><NavItem Href="">Home</NavItem></li>
        <li><NavItem Href="tickets">@(TicketChoices.IsStaff(Auth.User?.Role) ? "Tickets" : "My tickets")</NavItem></li>
        <li><NavItem Href="tickets/new">New ticket</NavItem></li>
        <li><NavItem Href="kb">Knowledge base</NavItem></li>
        <AuthorizeView Roles="@($"{Roles.Agent},{Roles.TeamLead},{Roles.KbEditor},{Roles.Admin}")">
            <li><NavItem Href="kb/manage">Manage articles</NavItem></li>
        </AuthorizeView>
        <AuthorizeView Roles="@($"{Roles.KbEditor},{Roles.Admin}")">
            <li><NavItem Href="kb/quality">Article quality</NavItem></li>
        </AuthorizeView>
        <AuthorizeView Roles="@($"{Roles.TeamLead},{Roles.Admin}")">
            <li><NavItem Href="reports">Reports</NavItem></li>
        </AuthorizeView>
        <li><NavItem Href="settings" Section="@SettingsPages">Settings</NavItem></li>
        <AuthorizeView Roles="@Roles.Admin">
            <li><NavItem Href="sign-in-log">Sign-in log</NavItem></li>
        </AuthorizeView>
        <li><NavItem Href="errors">Error codes</NavItem></li>
        <li><NavItem Href="change-password">Change password</NavItem></li>
        <li><button type="button" class="link" @onclick="SignOut">Sign out</button></li>
    </ul>
</nav>

@code {
    // Every page that is set up from Settings: while you are on one, Settings is marked as the part of the menu you are in.
    private static readonly string[] SettingsPages =
        ["users", "teams", "categories", "sla-policies", "business-hours", "automation", "attachments", "kb/settings"];

    private async Task SignOut()
    {
        await Auth.SignOutAsync(false);
        Nav.NavigateTo("login");
    }
}
```

Third, every settings page gets a trail back to the hub. The pages that list things (Users, Teams, Categories) and the single pages (SLA policies, Business hours, Automatic rules, Attachments, Article reviews) each change their `PageHeader` line in the same way, here for Business hours:

```razor
@* src/Yasda.Web/Pages/Admin/BusinessHours.razor (the PageHeader line, changed) *@
<PageHeader Title="Business hours" Trail="@([("Settings", "settings")])">
```

And the page itself. It asks the endpoints the settings pages already use: how many users, teams and categories there are, the Normal SLA policy, the calendar, the rules, the attachment limits and the review period. It asks only for what the person may change (the API checks the roles on every call anyway; hiding what you may not change is a convenience). The `<ThemePicker />` line is the component the next part builds; leave it out until then, or the page will not compile:

```razor
@* src/Yasda.Web/Pages/Admin/Settings.razor *@
@page "/settings"
@inject ApiClient Api
@inject CookieAuthenticationStateProvider Auth

<PageTitle>Settings · YASDA</PageTitle>

<PageHeader Title="Settings">
    <Description>
        Everything that can be set up, in one place. Under each name is what is set now. Appearance is for everyone; the rest is for
        team leads and administrators.
    </Description>
</PageHeader>

@if (_loading)
{
    <p role="status">Loading…</p>
}
else
{
    <h2>Appearance</h2>
    <ThemePicker />

    @if (_isAdmin)
    {
        <h2>People</h2>
        <ul class="settings-list">
            <li><a href="users">Users</a><span class="hint">@_users</span></li>
            <li><a href="teams">Teams</a><span class="hint">@_teams</span></li>
        </ul>
    }

    @if (_isLead)
    {
        <h2>Tickets</h2>
        <ul class="settings-list">
            <li><a href="categories">Categories</a><span class="hint">@_categories</span></li>
            <li><a href="sla-policies">SLA policies</a><span class="hint">@_sla</span></li>
            @if (_isAdmin)
            {
                <li><a href="business-hours">Business hours</a><span class="hint">@_hours</span></li>
                <li><a href="automation">Automatic rules</a><span class="hint">@_rules</span></li>
                <li><a href="attachments">Attachments</a><span class="hint">@_attachments</span></li>
            }
        </ul>
    }

    @if (_isAdmin)
    {
        <h2>Knowledge base</h2>
        <ul class="settings-list">
            <li><a href="kb/settings">Article reviews</a><span class="hint">@_reviews</span></li>
        </ul>
    }
}

@code {
    private bool _loading = true;
    private bool _isAdmin;
    private bool _isLead;
    private string _users = "", _teams = "", _categories = "", _sla = "", _hours = "", _rules = "", _attachments = "", _reviews = "";

    // Everyone can choose how the app looks. Each line below it asks the page's own endpoint what is set now, one after another,
    // and a person sees only what they may change.
    protected override async Task OnInitializedAsync()
    {
        await Auth.GetAuthenticationStateAsync();
        _isAdmin = Auth.User?.Role == Roles.Admin;
        _isLead = _isAdmin || Auth.User?.Role == Roles.TeamLead;

        if (_isLead)
        {
            var categories = await Api.Get<PagedResult<Category>>("api/categories?pageSize=1");
            if (categories is not null) _categories = Count(categories.TotalCount, "category", "categories");

            var policies = await Api.Get<List<SlaPolicy>>("api/sla/policies");
            if (policies is not null) _sla = PolicyText(policies);
        }

        if (_isAdmin)
        {
            var users = await Api.Get<PagedResult<User>>("api/users?pageSize=1");
            if (users is not null) _users = Count(users.TotalCount, "account", "accounts");

            var teams = await Api.Get<PagedResult<TeamSummary>>("api/teams?pageSize=1");
            if (teams is not null) _teams = Count(teams.TotalCount, "team", "teams");

            var calendar = await Api.Get<BusinessCalendar>("api/sla/calendar");
            if (calendar is not null) _hours = HoursText(calendar);

            var automation = await Api.Get<AutomationSettings>("api/automation");
            if (automation is not null) _rules = RulesText(automation);

            var attachments = await Api.Get<AttachmentSettings>("api/attachment-settings");
            if (attachments is not null) _attachments = AttachmentsText(attachments);

            var knowledge = await Api.Get<KnowledgeSettings>("api/kb/settings");
            if (knowledge is not null) _reviews = ReviewsText(knowledge);
        }
        _loading = false;
    }

    private static string Count(int number, string one, string many)
    {
        return number == 1 ? "1 " + one : number + " " + many;
    }

    // "Normal tickets: answer in 8h, resolve in 3d."
    private static string PolicyText(List<SlaPolicy> policies)
    {
        var normal = policies.FirstOrDefault(p => p.Priority == "Normal");
        if (normal is null) return "";
        var respond = Format.Span(TimeSpan.FromMinutes(normal.RespondMinutes));
        var resolve = Format.Span(TimeSpan.FromMinutes(normal.ResolveMinutes));
        return $"Normal tickets: answer in {respond}, resolve in {resolve}.";
    }

    // "Open 5 days a week, 08:00 to 17:00. Time zone Asia/Manila. 36 holidays."
    private static string HoursText(BusinessCalendar calendar)
    {
        var open = calendar.Days.Where(d => d.Opens is not null && d.Closes is not null).ToList();
        var text = open.Count == 1 ? "Open 1 day a week" : $"Open {open.Count} days a week";
        if (open.Count > 0 && open.All(d => d.Opens == open[0].Opens && d.Closes == open[0].Closes))
            text += $", {open[0].Opens:HH\\:mm} to {open[0].Closes:HH\\:mm}";
        return $"{text}. Time zone {calendar.TimeZoneId}. {Count(calendar.Holidays.Count, "holiday", "holidays")}.";
    }

    private static string RulesText(AutomationSettings rules)
    {
        var on = 0;
        if (rules.CloseResolvedAfterDays is not null) on++;
        if (rules.RemindPendingAfterDays is not null) on++;
        if (rules.ClosePendingAfterDays is not null) on++;
        if (rules.DeleteClosedAfterDays is not null) on++;
        return $"{on} of 4 rules are on.";
    }

    private static string AttachmentsText(AttachmentSettings settings)
    {
        var kinds = 0;
        if (settings.AllowImages) kinds++;
        if (settings.AllowPdf) kinds++;
        if (settings.AllowOffice) kinds++;
        if (settings.AllowText) kinds++;
        return $"Files up to {settings.MaxSizeMb} MB. {kinds} of 4 kinds of file are accepted.";
    }

    private static string ReviewsText(KnowledgeSettings settings)
    {
        if (settings.ReviewAfterMonths is null) return "Reviews are off.";
        return $"An article is due for review after {settings.ReviewAfterMonths} months.";
    }
}
```

A few lines of CSS give each setting its link with the current value under it:

```css
/* src/Yasda.Web/wwwroot/css/app.css (add before .hint) */
/* The settings page: each setting is a link with what is set now beneath it. */
.settings-list {
    list-style: none;
    margin: 0 0 var(--gap-m);
    padding: 0;
}

.settings-list li {
    padding: var(--gap-s) 0;
}

.settings-list a {
    font-weight: bold;
}
```

The cost: opening Settings makes up to eight requests, one after another, so it loads a little slower than a page with a single query. Each is small, and a person opens this page rarely. If it ever hurt, one endpoint that gathers the numbers would be the fix, and it would have to live in the host and ask each module through its contract. Not now.

### Appearance: three looks

The Appearance line on that page is a **theme** picker, and it is a small change because of a choice you made in lesson 01: every color in `app.css` is a **token**. A theme is only a second set of values for the same tokens. Nothing else in the stylesheet changes, and no page knows which theme is on. The look you have built so far is called **Reader** (warm paper) and stays the default. We add **Light** (white) and **Dark**. What this is not: a new design. The layout, the serif font and the rules stay as DESIGN.md has them. Only the colors move.

The tokens are set on `:root` for Reader. A theme is a block that matches when `<html>` has `data-theme="light"` or `data-theme="dark"`, and so wins over `:root`. Add these two blocks right before the `html {` rule, and put `--logo-filter: none;` in the Reader block (the logo is black line art, so Dark turns it white with a filter):

```css
/* src/Yasda.Web/wwwroot/css/app.css (added, before html { ) */
/* Light: white paper, near-black text. Every pair of colors passes WCAG AA (DESIGN.md has the numbers). */
:root[data-theme="light"] {
    --bg: #FFFFFF;
    --surface-input: #FFFFFF;
    --text: #111111;
    --text-muted: #444444;
    --link: #0B5CAD;
    --visited: #551A8B;
    --error: #B00020;
    --risk: #7A4A00;
    --line: #4D4D4D;
    --row-hover: #F0F0F0;
}

/* Dark: the same tokens on a dark ground. The logo is black line art, so it is turned white. */
:root[data-theme="dark"] {
    color-scheme: dark;

    --bg: #16181D;
    --surface-input: #0D0F12;
    --text: #ECECEC;
    --text-muted: #B4B9C2;
    --link: #6CB2FF;
    --visited: #C3A2F5;
    --error: #FF8A91;
    --risk: #E8B05A;
    --line: #8A909B;
    --row-hover: #21252C;
    --logo-filter: invert(1);
}
```

```css
/* src/Yasda.Web/wwwroot/css/app.css (added, before the .brand rule) */
.brand img {
    filter: var(--logo-filter);
}
```

Why these colors? Each pair has to be readable by someone with poor sight, and "looks fine to me" is not a measure. WCAG's measure is a **contrast ratio**: 4.5 to 1 for text and 3 to 1 for lines. DESIGN.md lists the ratios of all three themes. You will turn them into a test in a moment, so a changed color cannot quietly break a theme.

The choice has to be remembered, and applied before the page is drawn, or a person who chose Dark would see a light flash on every page. The browser's `localStorage` keeps it, and a short script in the page head applies it. Inline scripts are not how we do things here (lesson 32 will forbid them outright), so it is a file of its own:

```javascript
// src/Yasda.Web/wwwroot/theme.js
// Three looks: reader (the default), light and dark. The choice is kept in this browser and applied before the page is
// drawn, so the wrong colors never flash. Blazor reads and sets it through window.yasdaTheme.
window.yasdaTheme = {
    get: function () {
        var theme = null;
        try { theme = localStorage.getItem("yasda-theme"); } catch (e) { }
        if (theme === "light" || theme === "dark") return theme;
        return "reader";
    },

    set: function (theme) {
        try { localStorage.setItem("yasda-theme", theme); } catch (e) { }
        window.yasdaTheme.apply(theme);
    },

    apply: function (theme) {
        if (theme === "light" || theme === "dark") {
            document.documentElement.setAttribute("data-theme", theme);
        } else {
            document.documentElement.removeAttribute("data-theme");
        }
    }
};

window.yasdaTheme.apply(window.yasdaTheme.get());
```

```razor
@* src/Yasda.Web/App.razor (added in <head>, after the stylesheet) *@
    <script src="@Assets["theme.js"]"></script>
```

The same file offers `get` and `set` to Blazor, through `IJSRuntime` (lesson 16 used it for the "leave this page?" question). The select that uses them is a component of its own, which the Settings page shows under Appearance:

```razor
@* src/Yasda.Web/Layout/ThemePicker.razor *@
@inject IJSRuntime Js

@* Three looks for the same pages. The choice lives in this browser (wwwroot/theme.js), not on the server. *@
<div class="field">
    <label for="theme">Theme</label>
    <select id="theme" value="@_theme" @onchange="Choose" aria-describedby="theme-hint">
        <option value="reader">Reader</option>
        <option value="light">Light</option>
        <option value="dark">Dark</option>
    </select>
    <span class="hint" id="theme-hint">Reader is warm paper, Light is white, Dark is dark. The choice is kept in this browser.</span>
</div>

@code {
    private string _theme = "reader";

    protected override async Task OnInitializedAsync()
    {
        _theme = await Js.InvokeAsync<string>("yasdaTheme.get");
    }

    private async Task Choose(ChangeEventArgs e)
    {
        _theme = e.Value?.ToString() ?? "reader";
        await Js.InvokeVoidAsync("yasdaTheme.set", _theme);
    }
}
```

Run the app, open **Settings** and choose **Dark**. The page changes at once, the choice survives a reload, and every page uses it, the sign-in page too (the choice is read before anyone signs in). Now the tests. The first reads `app.css` and checks every pair of colors of every theme. It finds the stylesheet by walking up from the test's folder, so it needs no path from you:

```csharp
// tests/Yasda.Web.UnitTests/ThemeContrastTests.cs (a new file)
using AwesomeAssertions;

namespace Yasda.Web.UnitTests;

// Every theme in app.css must stay readable: the text colors pass WCAG AA (4.5 to 1) on the page and on a hovered row,
// and the lines pass 3 to 1. The colors are read from the stylesheet itself, so a changed token is checked.
public class ThemeContrastTests
{
    private static string Css()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null)
        {
            var file = Path.Combine(folder.FullName, "src", "Yasda.Web", "wwwroot", "css", "app.css");
            if (File.Exists(file)) return File.ReadAllText(file);
            folder = folder.Parent;
        }
        throw new FileNotFoundException("app.css was not found above " + AppContext.BaseDirectory);
    }

    // The tokens of one block, such as ":root {" or ":root[data-theme=\"dark\"] {", as name -> "#RRGGBB".
    private static Dictionary<string, string> Tokens(string css, string selector)
    {
        var start = css.IndexOf(selector + " {", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the stylesheet has a block for " + selector);
        var end = css.IndexOf('}', start);
        var tokens = new Dictionary<string, string>();
        foreach (var line in css[start..end].Split('\n'))
        {
            var text = line.Trim();
            if (!text.StartsWith("--") || !text.Contains(": #")) continue;
            var parts = text.TrimEnd(';').Split(": ");
            tokens[parts[0]] = parts[1];
        }
        return tokens;
    }

    private static double Brightness(string hex)
    {
        var red = Channel(hex.Substring(1, 2));
        var green = Channel(hex.Substring(3, 2));
        var blue = Channel(hex.Substring(5, 2));
        return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
    }

    private static double Channel(string twoHexDigits)
    {
        var value = Convert.ToInt32(twoHexDigits, 16) / 255.0;
        if (value <= 0.03928) return value / 12.92;
        return Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static double Contrast(string first, string second)
    {
        var a = Brightness(first);
        var b = Brightness(second);
        var lighter = Math.Max(a, b);
        var darker = Math.Min(a, b);
        return (lighter + 0.05) / (darker + 0.05);
    }

    [Theory]
    [InlineData(":root")]
    [InlineData(":root[data-theme=\"light\"]")]
    [InlineData(":root[data-theme=\"dark\"]")]
    public void Every_text_color_passes_AA_on_the_page_and_on_a_hovered_row(string theme)
    {
        var tokens = Tokens(Css(), theme);

        foreach (var name in new[] { "--text", "--text-muted", "--link", "--visited", "--error", "--risk" })
        {
            Contrast(tokens[name], tokens["--bg"]).Should().BeGreaterThanOrEqualTo(4.5, $"{name} on the page in {theme}");
            Contrast(tokens[name], tokens["--row-hover"]).Should().BeGreaterThanOrEqualTo(4.5, $"{name} on a hovered row in {theme}");
        }
    }

    [Theory]
    [InlineData(":root")]
    [InlineData(":root[data-theme=\"light\"]")]
    [InlineData(":root[data-theme=\"dark\"]")]
    public void Lines_and_text_in_a_field_can_be_seen(string theme)
    {
        var tokens = Tokens(Css(), theme);

        Contrast(tokens["--line"], tokens["--bg"]).Should().BeGreaterThanOrEqualTo(3, "lines on the page in " + theme);
        Contrast(tokens["--line"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(3, "a field's border in " + theme);
        Contrast(tokens["--text"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(4.5, "text in a field in " + theme);
        Contrast(tokens["--link"], tokens["--surface-input"]).Should().BeGreaterThanOrEqualTo(4.5, "a link in a field's box in " + theme);
    }
}
```

The browser tests check what a person does: choose a theme, see it, reload, still see it, sign out, and still see it.

```csharp
// tests/Yasda.Web.UiTests/ThemeUiTests.cs (a new file)
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class ThemeUiTests : UiTest
{
    // The choice is made on the Settings page, applies at once, and is still there after a reload (it is kept in the browser).
    [UiFact]
    public async Task A_person_chooses_a_theme_and_it_stays_after_a_reload()
    {
        var page = await SignIn("requester@yasda.local");
        var html = page.Locator("html");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", new System.Text.RegularExpressions.Regex(".+"));

        await OpenSettings(page);
        await page.GetByLabel("Theme").SelectOptionAsync("dark");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(22, 24, 29)");

        await page.ReloadAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(page.GetByLabel("Theme")).ToHaveValueAsync("dark");

        await page.GetByLabel("Theme").SelectOptionAsync("light");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(255, 255, 255)");

        await page.GetByLabel("Theme").SelectOptionAsync("reader");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", new System.Text.RegularExpressions.Regex(".+"));
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(254, 241, 205)");
    }

    // The choice is kept before sign-in too, so the sign-in page already looks the way the person chose.
    [UiFact]
    public async Task The_sign_in_page_uses_the_chosen_theme()
    {
        var page = await SignIn("requester@yasda.local");
        await OpenSettings(page);
        await page.GetByLabel("Theme").SelectOptionAsync("dark");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
    }
}
```

| Test | Why it matters |
|---|---|
| `Every_text_color_passes_AA_on_the_page_and_on_a_hovered_row` (three themes) | Text, links, errors and risk can all be read |
| `Lines_and_text_in_a_field_can_be_seen` (three themes) | Borders reach 3 to 1, and text in a field reaches 4.5 to 1 |
| `A_person_chooses_a_theme_and_it_stays_after_a_reload` | The choice applies, is kept, and Reader removes the attribute again |
| `The_sign_in_page_uses_the_chosen_theme` | The choice is there before anyone signs in |

**Make it fail once.** In the Dark block, change `--link` to `#2B5A8C`: both Dark contrast tests fail, and the message names the token and the theme. Put it back. Then, in `theme.js`, delete the last line (`window.yasdaTheme.apply(...)`): the sign-in test fails, because the page starts in Reader and only switches when Blazor wakes up.

The cost: the choice lives in one browser, not in the person's account, so a second computer starts in Reader. A saved preference on the account would follow the person, but it would need a column, an endpoint and a flash of the wrong colors until the page asks the API. Not now.

### Ask first, tell after

Until now a change just happened, and a line of text beside the title said so ("User saved."). Two things are missing. A button that changes the database should **ask first**, because a mis-click on "Disable" or "Publish" reaches other people. And the answer should be hard to miss, and tell **three** things apart: it worked, it did not happen but nothing is broken, and it failed. Both are popups, like the ones from SweetAlert, and the browser has the element for them: `<dialog>`, which `showModal()` opens on top of the page, keeps the keyboard inside, and closes on Escape. No library.

The rules, in one place:

- **Every button that changes data asks first**: the handler starts with `if (!await Dialogs.Confirm(title, consequence, yesLabel)) return;`. The title names the record and the action, the second line says what follows, the main button is a verb ("Disable", never "Yes"). It has the focus, so **Enter** answers yes; Escape or **Cancel** answers no.
- **Not asked**: signing in and out, a form that is already a question with a reason field (sending an article back, cancelling a ticket), and anything not yet in the database: a tag added to the list is only a draft of the article until it is saved, which is why removing one asks nothing.
- **Every change reports back** in a second popup with one of three headings. **Success** has the message. **Warning** means it did not happen, or only partly, and the person can fix it ("Priority is already High. Choose another one first.", "Too many requests", "You don't have permission"). **Error** is the server's own words, with its code linked to the page that explains it. The OK button has the focus, so Enter closes it. It never closes by itself.

`Notices` gets a kind instead of a yes/no, and a `Warning` method:

```csharp
// src/Yasda.Web/Services/Notices.cs (changed)
public enum NoticeKind { Success, Warning, Error }

public sealed record Notice(string Text, NoticeKind Kind, string? Code);

// In the class:
    public void Success(string text) => Set(new Notice(text, NoticeKind.Success, null));
    public void Warning(string text) => Set(new Notice(text, NoticeKind.Warning, null));
    public void Error(string text, string? code = null) => Set(new Notice(text, NoticeKind.Error, code));
```

The question is a second small service. A page awaits it, and `DialogHost` (below) shows it and answers it:

```csharp
// src/Yasda.Web/Services/Dialogs.cs (a new file)
namespace Yasda.Web.Services;

public sealed record Question(string Title, string? Text, string YesLabel, TaskCompletionSource<bool> Answer);

// Asks before a change is made: await Dialogs.Confirm(...) is true when the person said yes. DialogHost draws the question
// as a popup; nothing else on the page can be used until it is answered.
public sealed class Dialogs
{
    public Question? Asking { get; private set; }
    public event Action? Changed;

    public Task<bool> Confirm(string title, string? text = null, string yesLabel = "Yes")
    {
        Asking?.Answer.TrySetResult(false);   // a second question replaces the first, which counts as a no
        Asking = new Question(title, text, yesLabel, new TaskCompletionSource<bool>());
        Changed?.Invoke();
        return Asking.Answer.Task;
    }

    public void Answer(bool yes)
    {
        var question = Asking;
        Asking = null;
        question?.Answer.TrySetResult(yes);
        Changed?.Invoke();
    }
}
```

`Confirm` returns a `Task<bool>` that stays unfinished until the person answers: that is a `TaskCompletionSource`, a promise the page awaits and the popup keeps. Register it beside `Notices` in `Program.cs` (`builder.Services.AddScoped<Dialogs>();`).

The component draws both popups, once, in the layout. `OnAfterRenderAsync` tells each `<dialog>` whether it should be open after every draw. Telling it the wish ("open", "closed") and not the event ("open it now") keeps it right when two changes arrive close together, such as a ticket sent and then its files:

```razor
@* src/Yasda.Web/Layout/DialogHost.razor (a new file) *@
@implements IDisposable
@inject Dialogs Dialogs
@inject Notices Notices
@inject IJSRuntime Js

@* The two popups of the app, drawn with the browser's own <dialog> element (wwwroot/dialog.js opens and closes it, which also keeps
   the keyboard inside it, and the browser closes it on Escape). The first asks before a change; the second tells what the change came to.
   The main button has the focus, so Enter answers. *@
<dialog class="popup" @ref="_ask" aria-labelledby="ask-title" aria-describedby="ask-text" @oncancel="AskCancelled">
    @if (Dialogs.Asking is not null)
    {
        <h2 id="ask-title">@Dialogs.Asking.Title</h2>
        <p id="ask-text">@Dialogs.Asking.Text</p>
        <div class="actions">
            <button type="button" autofocus @onclick="() => Dialogs.Answer(true)">@Dialogs.Asking.YesLabel</button>
            <button type="button" @onclick="() => Dialogs.Answer(false)">Cancel</button>
        </div>
    }
</dialog>

<dialog class="popup" role="alertdialog" @ref="_tell" aria-labelledby="tell-title" aria-describedby="tell-text" @oncancel="TellCancelled">
    @if (Notices.Current is not null)
    {
        <h2 id="tell-title" class="@(Notices.Current.Kind == NoticeKind.Error ? "error" : null)">@Notices.Current.Kind</h2>
        <p id="tell-text">
            @Notices.Current.Text
            @if (Notices.Current.Code is not null)
            {
                @(" ")<a href="@($"errors/{Notices.Current.Code}")">What does @Notices.Current.Code mean?</a>
            }
        </p>
        <div class="actions">
            <button type="button" autofocus @onclick="Notices.Clear">OK</button>
        </div>
    }
</dialog>

@code {
    private ElementReference _ask, _tell;

    protected override void OnInitialized()
    {
        Dialogs.Changed += Refresh;
        Notices.Changed += Refresh;
    }

    private void Refresh() => InvokeAsync(StateHasChanged);

    // After every draw, each popup is told whether it should be open: exactly when there is something to show in it. Telling it the
    // wish, not "open" or "close", keeps it right when two changes come close together.
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await Js.InvokeVoidAsync("yasdaDialog.show", _ask, Dialogs.Asking is not null);
        await Js.InvokeVoidAsync("yasdaDialog.show", _tell, Notices.Current is not null);
    }

    // Escape is the only way a popup closes without one of its buttons; the page's state has to follow.
    private void AskCancelled()
    {
        if (Dialogs.Asking is not null) Dialogs.Answer(false);
    }

    private void TellCancelled()
    {
        Notices.Clear();
    }

    public void Dispose()
    {
        Dialogs.Changed -= Refresh;
        Notices.Changed -= Refresh;
    }
}
```

```javascript
// src/Yasda.Web/wwwroot/dialog.js (a new file)
// Shows or hides a <dialog> element. showModal makes the rest of the page unusable and keeps Tab inside the popup; the browser
// closes it on Escape, and tells the page with a "cancel" event.
window.yasdaDialog = {
    show: function (popup, shouldBeOpen) {
        if (shouldBeOpen && !popup.open) popup.showModal();
        if (!shouldBeOpen && popup.open) popup.close();
    }
};
```

Blazor cannot call `showModal` by itself, so a four-line script does. It is loaded in the `<head>` of `App.razor`, after `theme.js`:

```razor
@* src/Yasda.Web/App.razor (added, after the theme.js line) *@
    <script src="@Assets["dialog.js"]"></script>
```

```razor
@* src/Yasda.Web/Layout/MainLayout.razor (added, after </div> of the page) *@
<DialogHost />
```

The status line is gone: delete `Shared/NoticeArea.razor`, delete the `<NoticeArea />` line from `PageHeader.razor`, and change its comment to "its title, a line of facts or a sentence on what the page is for, and what can be done here". The `.status-line` styles stay for the one place that still uses them (the "no access" page), and the popup gets its own:

```css
/* src/Yasda.Web/wwwroot/css/app.css (replace the .status-line block) */
/* A line of bold text, in the error color when it is one. Only the "no access" page uses it now. */
.status-line {
    margin: 0;
    font-weight: bold;
}

.status-line.error {
    color: var(--error);
}

/* The two popups (DialogHost): a question before a change, and what the change came to. The same flat look as the page: a plain
   border, no shadow, no rounded corners. The rest of the page is dimmed behind and cannot be used until the popup is closed. */
.popup {
    box-sizing: border-box;
    width: min(28rem, calc(100% - 2 * var(--gap-m)));
    padding: var(--gap-l);
    border: 2px solid var(--text);
    background: var(--bg);
    color: var(--text);
}

.popup::backdrop {
    background: rgba(0, 0, 0, 0.5);
}

.popup h2 {
    margin-top: 0;
}

.popup h2.error {
    color: var(--error);
}

.popup p {
    overflow-wrap: anywhere;
}
```

`ApiClient.Fail` sends two answers to the new heading. Nothing is broken when the server says "not allowed" (403) or "slow down" (429), so they are warnings:

```csharp
// src/Yasda.Web/Services/ApiClient.cs (changed, the last lines of Fail)
        // Not allowed and slow down are warnings: nothing is broken, and the person can do something about it. The popup links an
        // error's code to its catalog entry (see Pages/Errors.razor).
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) notices.Warning(message);
        else notices.Error(message, code);
        return default;
```

Now every page. Inject the service (`@inject Dialogs Dialogs`) and put one line at the top of each handler that changes data. The lines, by page (the third column is the main button):

| Page and handler | Title | Button |
|---|---|---|
| `ChangePassword` `Save` (after the "do they match" check) | Change your password? | Change |
| `UserEdit` `Save` | Create this user? / Save this user? | Save |
| `UserEdit` `ResetPassword` | Reset *name*'s password? | Reset |
| `UserEdit` `ToggleDisabled` | Disable *name*? / Enable *name*? | Disable / Enable |
| `TeamEdit` `SaveName`, `AddMember`, `RemoveMember`, `SaveNotify` | Create this team? / Save the team's name? / Add this person to the team? / Remove *name* from the team? / Save who is told about new tickets? | Save, Add, Remove, Save |
| `TeamEdit` `ToggleActive` | Deactivate *team*? / Activate *team*? | Deactivate / Activate |
| `CategoryEdit` `Save` | Save this category? | Save |
| `SlaPolicies` `Save`, `SaveOwn`, `RemoveOwn` | Save the *Priority* numbers? / Save these numbers for the category? / Remove the *Priority* numbers of *category*? | Save, Save, Remove |
| `BusinessHours` `SaveWeek`, `AddHoliday`, `RemoveHoliday`, `LoadPreset`, `ImportCsv` | Save the working week? / Add this holiday? / Remove *name*? / Add this country's holidays? / Add the holidays in this list? | Save, Add, Remove, Add, Add |
| `Automation`, `Attachments`, `KnowledgeReviews` `Save` | Save the automatic rules? / Save the attachment limits? / Save the article review setting? | Save |
| `NewTicket` `Send` | Send this ticket? | Send |
| `TicketPage` `RouteTicket`, `Take`, `WaitOnRequester`, `Resolve`, `Close`, `Reopen`, `Reply`, `ChangePriority`, `Assign` | Route this ticket? / Take this ticket? / Wait on the requester? / Mark this ticket resolved? / Close this ticket? / Reopen this ticket? / Send this reply? (Add this note?) / Change the priority to *P*? / Assign this ticket? | Route, Take, Wait, Resolve, Close, Reopen, Send, Change, Assign |
| `TicketAttachments` `Upload`, `Remove` | Add *file* to this ticket? / Remove *file*? | Add, Remove |
| `KbArticle` `Vote` | Tell us this helped? / Tell us this did not help? | Send |
| `ArticleEdit` `Save`, `MarkReviewed`, `Submit`, `Publish`, `Restore`, `Archive`, `AddEditor`, `RemoveEditor` | Save this draft? / Save your changes?; Mark this article as reviewed?; Submit this article for review?; Publish this article?; Restore this article as a draft?; Archive "*title*"?; Add this person to the edit list?; Remove *name* from the edit list? | Save, Mark, Submit, Publish, Restore, Archive, Add, Remove |

The second line, the consequence, is in the finished build next to each title; write one that tells what follows ("Readers can find it straight away." for Publish, "They can't sign in, and their open sessions end within a minute." for Disable). For example:

```csharp
// src/Yasda.Web/Pages/Admin/UserEdit.razor (changed, in @code)
    private async Task ToggleDisabled()
    {
        var user = _user!;
        var question = user.IsDisabled
            ? $"Enable {user.FullName}?"
            : $"Disable {user.FullName}?";
        var consequence = user.IsDisabled
            ? "They can sign in again with their current password."
            : "They can't sign in, and their open sessions end within a minute.";
        if (!await Dialogs.Confirm(question, consequence, user.IsDisabled ? "Enable" : "Disable")) return;

        if (await Api.Post($"api/users/{user.Id}/{(user.IsDisabled ? "enable" : "disable")}",
                success: user.IsDisabled ? "Enabled." : "Disabled. Their sessions end within a minute."))
            await Load(user.Id);
    }
```

The popup replaces the inline "Are you sure? / Not yet" blocks of earlier lessons, so **delete them**: the `_confirmingActive` field, `StartConfirming` and `StopConfirming` in `TeamEdit`, and the block in its Status section, which becomes a paragraph and one button that calls `ToggleActive`; the same for `_confirmingAccess` in `UserEdit`, `_removing` in `SlaPolicies`, `BusinessHours` and `TicketAttachments` (their **Remove** buttons call the handler directly and keep their accessible names, "Remove Founders' Day"), and `_archiving` with `StartArchiving`, `StopArchiving` and the archive block in `ArticleEdit`. The two forms that are already a question with a reason, **Send back** in `ArticleEdit` and **Cancel ticket** in `TicketPage`, keep their inline form and their "Not yet": a second popup on top would only be a second "Are you sure?".

Four messages that were really warnings change their method. In `TicketPage`, "Priority is already ..." and "It's already assigned to ..." become `Notices.Warning(...)`. In `NewTicket` (and `TicketAttachments`), the file-too-large and too-many-files messages, and "Your ticket was sent, but these files could not be attached", become `Notices.Warning(...)`: the ticket exists, and the person can retry the files from its page.

## How a request flows

```mermaid
sequenceDiagram
    participant L as Team lead
    participant S as Reports page
    participant A as /api/reports/times
    participant C as ReportScope
    participant DB as PostgreSQL
    L->>S: picks 1 to 30 November, presses Show
    S->>A: GET ?from=2026-11-01&to=2026-11-30
    A->>A: role must be TeamLead or Admin
    A->>C: RangeOf(query), TeamIdsAsync()
    C->>C: ReportRange: Manila midnight to UTC
    C->>C: team lead: their team ids. Admin: all
    A->>DB: report_times(from, to, team ids)
    DB-->>A: rows: median and 90th percentile per team and priority
    A-->>S: JSON (or a CSV file with format=csv)
    S-->>L: table, minutes shown as 1h 30m
```

## Mistakes to avoid

- Subtracting two dates to get "how long it took". The promise was open time, with the pause taken out. Only the clock knows.
- Reaching into Sla's tables from Tickets to get that time. Send it in the event, and keep a copy.
- Treating the days a person picks as UTC. Convert at the boundary, once, with the company's zone.
- Making the end of a range inclusive. "To the end of the last day" is a moment that is hard to write; "up to midnight after" is exact.
- Letting a CSV cell that starts with `=`, `+`, `-` or `@` through as it is.
- Writing numbers and dates with the current culture. A comma decimal breaks a comma-separated file.
- Averaging response times. The median and the 90th percentile say what an average hides.
- Counting a ticket that has not been answered yet as "missed", or as "measured". It is neither, until its deadline passes.
- Forgetting that a team lead with no team must see nothing, not everything.

## 8. Prove it: the days, the file and the numbers

### Settings in one place

The browser tests that used to click a link in the menu (Users, Teams, Categories, SLA policies, Business hours, Automatic rules, Attachments, Article reviews) now go through the Settings page. Two helpers go in the browser tests' base class:

```csharp
// tests/Yasda.Web.UiTests/UiTest.cs (add before MainNav)
    // Everything an admin or team lead can set up is on one page. Open it, then open one setting from it.
    protected static async Task OpenSettings(IPage page)
    {
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Settings" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Settings" })).ToBeVisibleAsync();
    }

    protected static async Task OpenSetting(IPage page, string name)
    {
        await OpenSettings(page);
        await page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
    }
```

Then each old `await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Users" }).ClickAsync();` becomes `await OpenSetting(page, "Users");`. A test that said "this person has no link to Users" now says it where the link would be: it opens Settings and finds no **Users** link there. And one new file tests the page itself:

```csharp
// tests/Yasda.Web.UiTests/SettingsUiTests.cs (a new file)
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class SettingsUiTests : UiTest
{
    // One page for everything that can be set up, each with what is set now, and a way back from each setting.
    [UiFact]
    public async Task An_admin_finds_every_setting_on_one_page_with_its_current_value()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        foreach (var setting in new[] { "Users", "Teams", "Categories", "SLA policies", "Business hours", "Automatic rules", "Attachments", "Article reviews" })
            await Expect(main.GetByRole(AriaRole.Link, new() { Name = setting, Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByText("Time zone Asia/Manila")).ToBeVisibleAsync();
        await Expect(main.GetByText("Files up to ")).ToBeVisibleAsync();

        await main.GetByRole(AriaRole.Link, new() { Name = "Business hours", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Business hours" })).ToBeVisibleAsync();
        await Expect(MainNav(page).GetByRole(AriaRole.Link, new() { Name = "Settings" })).ToHaveAttributeAsync("aria-current", "true");

        await page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" }).GetByRole(AriaRole.Link, new() { Name = "Settings" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Settings" })).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task A_team_lead_sees_only_the_settings_they_may_change()
    {
        var page = await SignIn("lead@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Categories", Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "SLA policies", Exact = true })).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Users", Exact = true })).ToHaveCountAsync(0);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Business hours", Exact = true })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task An_agent_has_the_page_but_only_the_appearance_setting()
    {
        var page = await SignIn("agent@yasda.local");
        await OpenSettings(page);

        var main = page.GetByRole(AriaRole.Main);
        await Expect(main.GetByLabel("Theme")).ToBeVisibleAsync();
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Categories", Exact = true })).ToHaveCountAsync(0);
        await Expect(main.GetByRole(AriaRole.Link, new() { Name = "Users", Exact = true })).ToHaveCountAsync(0);
    }
}
```

| Test | Why it matters |
|---|---|
| `An_admin_finds_every_setting_on_one_page_with_its_current_value` | The eight settings, two of their values, the bold Settings entry inside a setting, and the trail back |
| `A_team_lead_sees_only_the_settings_they_may_change` | Categories and SLA policies, and nothing else |
| `An_agent_has_the_page_but_only_the_appearance_setting` | The page is for everyone, and a person sees only what they may change |

**Make it fail once.** In `Settings.razor`, remove the `@if (_isAdmin)` around the People block: the team lead's test fails, because Users appears for a team lead. Put it back.

### The days

`ReportRange` is a pure function, so every edge is a unit test without a database. The most important one is the boundary:

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/ReportSupportTests.cs (new)
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    [Fact]
    public void A_ticket_filed_one_minute_before_midnight_is_in_and_one_filed_at_midnight_is_out()
    {
        var range = ReportRange.Of(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), Manila);
        var lastMinute = new DateTime(2026, 11, 1, 15, 59, 0, DateTimeKind.Utc);    // 23:59 in Manila
        var midnight = new DateTime(2026, 11, 1, 16, 0, 0, DateTimeKind.Utc);       // 00:00 the next day in Manila

        (lastMinute >= range.FromUtc && lastMinute < range.ToUtc).Should().BeTrue();
        (midnight >= range.FromUtc && midnight < range.ToUtc).Should().BeFalse();
    }
```

**Make it fail once.** In `ReportRange.Of`, change `StartOfDay(lastDay.AddDays(1), zone)` to `StartOfDay(lastDay, zone)`. The range is now empty for a one-day report, and this test fails on the first assertion. Put it back.

### The file

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/ReportSupportTests.cs
    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")", "'=HYPERLINK(\"\"http://evil\"\")")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    public void Text_that_a_spreadsheet_would_run_as_a_formula_is_made_plain(string subject, string written)
    {
        var line = Csv.Build(["Subject"], [new object?[] { subject }]).Split("\r\n")[1];

        line.Trim('"').Should().Be(written);
    }
```

The first row shows why the test trims the quotes: the HYPERLINK text contains quotes, so `Quote` wraps it and doubles them, after the apostrophe went on. **Make it fail once.** Delete the line `if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) return "'" + text;` in `Csv`. All four rows fail: the text is written exactly as a person typed it. Put it back.

### The clock remembers how long

The elapsed minutes are the one change to existing behavior, so they get unit tests in `SlaClockTests`. The two that teach something are the pause and the weekend. The first uses `AllDay`, a calendar open every hour, so minutes can be counted like a wall clock; the second uses `OfficeWeek()`, the real Monday to Friday 08:00 to 17:00 week:

```csharp
// tests/Yasda.Modules.Sla.UnitTests/SlaClockTests.cs (added)
    [Fact]
    public void Time_the_ticket_waited_on_the_requester_is_not_counted()
    {
        var clock = NewClock();
        clock.Pause(Now.AddHours(1));
        clock.Resume(Now.AddHours(3), AllDay);

        clock.RecordResolution(Now.AddHours(5), AllDay);

        clock.ResolveElapsedMinutes.Should().Be(180);
    }

    [Fact]
    public void Only_open_time_is_counted()
    {
        // 2026-11-27 is a Friday, 16:00 in Manila: one open hour left that day; the weekend is closed; Monday opens at 08:00.
        var clock = SlaClock.Start(Ticket, Priority.High, null, ManilaTime(11, 27, 16), Respond, Resolve, OfficeWeek());

        clock.RecordResponse(ManilaTime(11, 30, 10), OfficeWeek());

        clock.ResponseElapsedMinutes.Should().Be(180);   // one hour on Friday and two on Monday
    }
```

The first: five hours pass, two of them paused, so the ticket took three hours (180 minutes). The second is the Friday-to-Monday example from the beginning of the lesson: three open hours across a weekend. **Make it fail once.** In `WorkedMinutes`, replace `calendar.Between(StartedUtc, atUtc) - pausedTotal` with `(atUtc - StartedUtc) - pausedTotal`. The first test still passes (an all-day calendar makes the two the same), and the second fails: the wall clock says 66 hours, not 3. That difference is the reason the clock does the work.

### Through the real API

The integration tests make a team, a category routed to it, and a ticket in that category, so each test has its own row in the report and cannot be confused by another test's tickets. The one that proves the numbers:

```csharp
// tests/Yasda.Integration.Tests/ReportTests.cs (new, abridged: TicketInANewTeam and Report<T> are helpers in the reference build)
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
```

`Waiting.Eventually` (lesson 13) reads again until the condition is true: the clock's answer arrives through the outbox, a moment after the reply. **Make it fail once.** In `report_sla_compliance`, change `COUNT(s.response_met)` to `COUNT(*)`. `ResponseMeasured` becomes the number of tickets, so `A_ticket_nobody_answered_is_counted_but_not_measured`, in the table below, fails: its young ticket is now "measured". Put it back.

The rest, with the reasons:

| Test | Why it matters |
|---|---|
| `ReportSupportTests.A_range_runs_from_midnight_of_the_first_day_to_midnight_after_the_last_in_the_company_zone` | Manila midnight is 16:00 UTC the evening before |
| `A_one_day_range_is_that_whole_day` | 24 hours, not 0 or 48 |
| `A_day_that_changes_the_clock_is_23_or_25_hours_long` | New York spring forward and fall back |
| `When_the_clock_skips_midnight_the_day_starts_at_the_first_hour_that_exists` | São Paulo in 2018, where midnight did not exist |
| `A_csv_has_a_header_and_one_line_per_row_ending_in_crlf` | The format itself |
| `A_cell_with_a_comma_a_quote_or_a_line_break_is_quoted` | Quoting, and doubled quotes |
| `Numbers_dates_and_yes_or_no_are_written_the_same_on_every_computer` | Invariant culture, `yes` and `no`, null is empty |
| `SlaClockTests.The_time_to_respond_is_remembered_when_the_reply_comes` | The number, and that it travels in the event |
| `The_time_to_resolve_is_remembered_and_forgotten_on_reopen` | A reopened ticket is being resolved again |
| `A_reply_during_a_pause_counts_only_the_time_before_the_pause` | A reply while paused measures up to the pause |
| `ReportTests.Only_team_leads_and_admins_read_a_ticket_report` | Four reports and six kinds of caller: requester, agent, KbEditor 403; lead, admin 200; signed out 401 |
| `A_team_lead_sees_only_their_own_teams_and_an_admin_sees_every_team` | The scope rule |
| `A_ticket_nobody_answered_is_counted_but_not_measured` | A young ticket cannot drag the percentage down |
| `A_cancelled_ticket_is_not_counted` | Nobody was meant to answer it |
| `The_time_to_answer_is_reported_in_open_minutes_with_a_median` | The numbers from step 1 reach the report |
| `The_volume_report_counts_filed_resolved_and_still_open_by_week` | Filed, resolved and backlog |
| `A_ticket_that_is_still_open_is_in_the_backlog_of_its_week` | The backlog definition |
| `A_range_in_the_past_is_empty_and_a_range_of_today_holds_todays_ticket` | The range filters, both ways |
| `A_ticket_past_its_response_deadline_is_on_the_breached_list_and_one_in_time_is_not` | The breach definition |
| `A_bad_range_or_format_is_a_bad_request` | The validator |
| `A_report_can_be_downloaded_as_a_csv_file` | A file, with the byte order mark and the right type |
| `The_article_quality_report_lists_votes_and_is_for_editors_and_admins_only` | The article report and its roles |
| `ReportUiTests.A_team_lead_reads_the_reports_for_a_range_of_days_and_can_download_them` | The page, the date fields, the address, four download links |
| `An_agent_has_no_reports` | No link in the navigation and no access to the page |
| `A_kb_editor_reads_how_helpful_the_articles_are` | The article page |

### Ask first, tell after

Every browser test that changed something now meets two popups, so the test base learns them. `StatusSaying` finds the result (a popup is an `alertdialog`, a question is a `dialog`); `Said` reads it and closes it with Enter, because the page behind a modal cannot be used; `Confirm` answers a question with Enter, because the main button has the focus:

```csharp
// tests/Yasda.Web.UiTests/UiTest.cs (changed: replace StatusSaying, add the others)
    // The popup that says what a change came to (Success, Warning or Error), found by its message.
    protected static ILocator StatusSaying(IPage page, string text)
    {
        return page.GetByRole(AriaRole.Alertdialog).Filter(new() { HasText = text });
    }

    // Waits for the popup to say this, then closes it with Enter, as a person would. The page cannot be used while it is open.
    protected static async Task Said(IPage page, string text)
    {
        await Expect(StatusSaying(page, text)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }

    // Answers yes to the question a change asks first. The main button has the focus, so Enter is the answer.
    protected static async Task Confirm(IPage page)
    {
        await Expect(page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Enter");
    }

    // Answers yes, and closes the result that follows, when the test does not need to read it.
    protected static async Task ConfirmAndClose(IPage page)
    {
        await Confirm(page);
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }

    // The question a change asks first, found by its title.
    protected static ILocator Asking(IPage page, string title)
    {
        return page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = title });
    }
```

Add `ConfirmAndClose` for the places where the test needs the change but not its message:

```csharp
// tests/Yasda.Web.UiTests/UiTest.cs (added)
    // Answers yes, and closes the result that follows, when the test does not need to read it.
    protected static async Task ConfirmAndClose(IPage page)
    {
        await Confirm(page);
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }
```

Then every existing test changes the same way, and the tests are how you find the ones you missed:

- After a click that changes data, `await Confirm(page);` (or `ConfirmAndClose(page)` when the test goes on without reading the message).
- `await Expect(StatusSaying(page, "Saved.")).ToBeVisibleAsync();` becomes `await Said(page, "Saved.");`.
- An error read from `AriaRole.Alert` becomes `Said(page, "...")` too. The "no access" page keeps its `role="alert"`; it is not a popup.
- A test that clicked "Not yet" on an inline block now presses **Cancel** inside the question: `page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cancel" })`. One that read the question reads `Asking(page, "Remove Founders' Day?")`.

New tests prove the popups themselves:

```csharp
// tests/Yasda.Web.UiTests/DialogUiTests.cs (a new file)
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

// The two popups every change goes through: the question before it and the result after it.
public sealed class DialogUiTests : UiTest
{
    private static async Task OpenRita(IPage page)
    {
        await page.GotoAsync("/users?search=Rita");
        await page.GetByRole(AriaRole.Link, new() { Name = "Rita Cruz" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rita Cruz" })).ToBeVisibleAsync();
    }

    [UiFact]
    public async Task Escape_answers_no_and_nothing_changes()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenRita(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Expect(Asking(page, "Disable Rita Cruz?")).ToContainTextAsync("They can't sign in");
        await page.Keyboard.PressAsync("Escape");

        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(page.GetByText("This account can sign in.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task The_question_cannot_be_skipped_and_Enter_says_yes()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenRita(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Expect(Asking(page, "Disable Rita Cruz?")).ToBeVisibleAsync();
        await Expect(Asking(page, "Disable Rita Cruz?").GetByRole(AriaRole.Button, new() { Name = "Disable" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");

        await Said(page, "Disabled.");
        await Expect(page.GetByText("Status: Disabled")).ToBeVisibleAsync();

        // Put her back, so the next run finds the account as it was.
        await page.GetByRole(AriaRole.Button, new() { Name = "Enable" }).ClickAsync();
        await Confirm(page);
        await Said(page, "Enabled.");
    }

    [UiFact]
    public async Task A_result_says_Success_and_Enter_closes_it()
    {
        var page = await SignIn("admin@yasda.local");
        await OpenSetting(page, "Attachments");

        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Confirm(page);

        var result = page.GetByRole(AriaRole.Alertdialog);
        await Expect(result.GetByRole(AriaRole.Heading, new() { Name = "Success" })).ToBeVisibleAsync();
        await Expect(result.GetByRole(AriaRole.Button, new() { Name = "OK" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");

        await Expect(result).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task A_change_that_did_not_happen_is_a_Warning_and_a_refusal_is_an_Error()
    {
        var page = await SignIn("agent@yasda.local");
        await page.GotoAsync("/tickets?search=" + Uri.EscapeDataString("Printer on the 3rd floor"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Printer on the 3rd floor won't print" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Printer on the 3rd floor won't print" })).ToBeVisibleAsync();

        // Choosing the priority it already has is explained, not sent.
        var priority = page.GetByLabel("Priority", new() { Exact = true });
        await priority.SelectOptionAsync(await priority.InputValueAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Change priority" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Heading, new() { Name = "Warning" })).ToBeVisibleAsync();
        await Said(page, "is already");

        // An admin may not disable their own account: the API refuses, and that is an Error.
        var admin = await SignIn("admin@yasda.local");
        await admin.GotoAsync("/users?search=admin%40yasda.local");
        await admin.GetByRole(AriaRole.Link, new() { Name = "Ada Mendoza" }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Disable" }).ClickAsync();
        await Confirm(admin);
        await Expect(admin.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Heading, new() { Name = "Error" })).ToBeVisibleAsync();
    }
}
```

Make each one fail once. Delete `autofocus` from the question's main button: Enter no longer answers, and the Enter test fails. Make `AskCancelled` do nothing: Escape closes the popup but the page still waits for an answer. Send a 403 as `Notices.Error`: the Warning test fails.

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `lead@yasda.local` and open "Reports". The page opens on the last thirty days. If a sample ticket has had its clock answered, "SLA compliance" shows a row, and each percentage shows how many were measured, like "100% (1 of 1)". A moment after startup the clocks may not have arrived yet, and the page says "No tickets were filed on these days." Reload it.

File a ticket as `requester@yasda.local`, take it as `agent@yasda.local`, reply, and resolve it. Back on the lead's Reports page, the "Time to answer and to resolve" table shows medians in minutes. Press "Download as CSV" under any table: a file arrives. Open it in a spreadsheet and the accents are right. To see the formula guard, file a ticket with the subject `=1+1`, make it miss its deadline in `psql`, and download "Tickets that missed a target": the subject cell shows `=1+1` as text, not `2`.

Sign in as `admin@yasda.local`. The menu is short now: open **Settings**. At the top, under Appearance, choose **Dark**, then **Light**, then **Reader** again. Every setting is on that page, grouped, with what is set now under its name. Open **Business hours** from it, and notice that **Settings** stays bold in the menu and the trail at the top leads back. Sign in as `lead@yasda.local`: the page lists only Categories and SLA policies.

Sign in as `editor@yasda.local` and open "Article quality": every published article, with how many readers found it helpful, the ones with the most "no" first.

## Let's check!

1. Why can Tickets not work out how long a ticket took, and what do we do about it?
2. Why are the two new members of `DeadlinesChanged` optional?
3. Why do tickets that finished before this lesson have no time in the "how long" report?
4. Why does `ReportRange` end at midnight *after* the last day, instead of the end of the last day?
5. What does `ReportRange` do with a day whose midnight does not exist, and why?
6. What is CSV injection, and what makes a cell safe?
7. Why does `Csv` write numbers and dates with the invariant culture?
8. In `report_sla_compliance`, what is the difference between `COUNT(*)`, `COUNT(s.response_met)` and `COUNT(*) FILTER (WHERE s.response_met)`?
9. Why do we show the median and the 90th percentile, and not an average?
10. How does a team lead see only their own teams, and what do they see if they belong to none?
11. Why does a paused ticket not appear on the breached list?
12. Why are the four report endpoints written out one by one, with their own column lists, and not made into one generic function?

And that's where this lesson ends. The desk can now see whether it keeps its promises, how long things really take, how busy each week is, which tickets were late, and which articles do their job, all as screens and as files that are safe to open. Next time, we look at the product the way someone who wants to break into it would: every endpoint against every role, rate limits, security headers, a Content-Security-Policy, and a rule that deletes old tickets, files and all, so we do not keep a stranger's problem forever. Good luck, developer!

---

← [Lesson 30 — Knowledge base extras: tags, "Was this helpful?" and articles that fall due](30-kb-extras.md) · Next: [Lesson 32 — Security and privacy: closing the doors we left open](32-security.md) →
