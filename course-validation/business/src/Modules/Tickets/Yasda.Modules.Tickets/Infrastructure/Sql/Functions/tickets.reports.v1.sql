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
