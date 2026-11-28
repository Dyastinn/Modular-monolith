-- The knowledge base settings and who changed them last. There is one row.
CREATE OR REPLACE FUNCTION knowledge.get_settings()
RETURNS TABLE (review_after_months integer, updated_utc timestamptz, updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT s.review_after_months, s.updated_utc, s.updated_by_id, s.updated_by_name::text
    FROM knowledge.settings s
    ORDER BY s.id
    LIMIT 1;
$$;

-- Is an article due for another look at p_now? It is when it was last reviewed more than the set number of months ago. false when
-- it has never been published (no review date) or when reviews are off.
CREATE OR REPLACE FUNCTION knowledge.review_due(p_reviewed_utc timestamptz, p_now timestamptz)
RETURNS boolean
LANGUAGE sql STABLE
AS $$
    SELECT coalesce((SELECT p_reviewed_utc + make_interval(months => s.review_after_months) <= p_now
                     FROM knowledge.settings s ORDER BY s.id LIMIT 1), false);
$$;

-- The tags on published articles this reader may see, with how many articles carry each.
CREATE OR REPLACE FUNCTION knowledge.list_tags(p_public_only boolean)
RETURNS TABLE (tag text, articles bigint)
LANGUAGE sql STABLE
AS $$
    SELECT t.tag::text, COUNT(*)
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    CROSS JOIN LATERAL unnest(v.tags) AS t(tag)
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
    GROUP BY t.tag
    ORDER BY t.tag;
$$;
