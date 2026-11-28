-- Released scripts are never edited: change a function with a .v2 file and a new migration.
-- What readers can look up: each article's newest published version, never the working copy being revised. An article is
-- listed when it has been published and is not archived. p_public_only hides the Internal ones (the handler passes it for
-- anyone who is not staff). p_query is the search words as a tsquery (SearchText.ForTsQuery); it matches the title, summary and body.
-- Both the filter and the words come from the version, so a revision in progress changes nothing here.
CREATE OR REPLACE FUNCTION knowledge.search_published_articles(
    p_query text, p_public_only boolean, p_tag text, p_sort text, p_desc boolean, p_page integer, p_page_size integer)
RETURNS TABLE (id bigint, title text, summary text, visibility text, published_utc timestamptz, tags text[])
LANGUAGE sql STABLE
AS $$
    SELECT a.id, v.title::text, v.summary::text, v.visibility::text, v.published_utc, v.tags
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
      AND (p_tag IS NULL OR p_tag = ANY(v.tags))
      AND (p_query IS NULL OR knowledge.article_vector(v.title, v.summary, v.body, v.tags) @@ knowledge.search_query(p_query))
    ORDER BY
        CASE WHEN p_sort = 'title' AND NOT p_desc THEN v.title END ASC,
        CASE WHEN p_sort = 'title' AND p_desc     THEN v.title END DESC,
        CASE WHEN p_sort = 'updated' AND NOT p_desc THEN v.published_utc END ASC,
        CASE WHEN p_sort IS DISTINCT FROM 'updated' OR p_desc THEN v.published_utc END DESC,
        a.id DESC
    OFFSET (p_page - 1) * p_page_size
    LIMIT p_page_size;
$$;

CREATE OR REPLACE FUNCTION knowledge.count_published_articles(p_query text, p_public_only boolean, p_tag text)
RETURNS bigint
LANGUAGE sql STABLE
AS $$
    SELECT COUNT(*)
    FROM knowledge.article a
    JOIN knowledge.article_version v ON v.article_id = a.id AND v.number = a.current_version
    WHERE a.status <> 'Archived' AND a.current_version > 0
      AND (NOT p_public_only OR v.visibility = 'Public')
      AND (p_tag IS NULL OR p_tag = ANY(v.tags))
      AND (p_query IS NULL OR knowledge.article_vector(v.title, v.summary, v.body, v.tags) @@ knowledge.search_query(p_query));
$$;
