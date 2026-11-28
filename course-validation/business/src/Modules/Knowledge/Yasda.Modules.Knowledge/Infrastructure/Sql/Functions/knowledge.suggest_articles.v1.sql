-- The published articles most likely to answer a question: any word may match, the best match first. p_query comes from
-- SearchText.ForAnyWord. p_public_only hides the Internal ones, as in search_published_articles.
CREATE OR REPLACE FUNCTION knowledge.suggest_articles(p_query text, p_public_only boolean, p_limit integer)
RETURNS TABLE (id bigint, title text, summary text)
LANGUAGE sql STABLE
AS $$
    SELECT a.id, v.title::text, v.summary::text
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
      AND knowledge.article_vector(v.title, v.summary, v.body, v.tags) @@ knowledge.search_query(p_query)
    ORDER BY ts_rank(knowledge.article_vector(v.title, v.summary, v.body, v.tags), knowledge.search_query(p_query)) DESC, v.published_utc DESC, a.id DESC
    LIMIT p_limit;
$$;
