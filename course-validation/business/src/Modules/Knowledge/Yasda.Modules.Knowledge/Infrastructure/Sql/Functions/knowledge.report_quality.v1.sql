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
