-- Full-text search pieces for articles (see tickets.search_text for why the wrappers exist). A word in the title or a tag counts
-- most, then the summary, then the body: ts_rank uses those weights to put the best match first. 'simple' means no stemming; "pri:*" finds "printer".
CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;

CREATE OR REPLACE FUNCTION knowledge.article_vector(p_title text, p_summary text, p_body text, p_tags text[])
RETURNS tsvector
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_title, ''))), 'A')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, array_to_string(p_tags, ' '))), 'A')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_summary, ''))), 'B')
        || setweight(to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_body, ''))), 'C');
$$;

-- The query the handler built with SearchText.ForTsQuery, unaccented the same way as the text it is matched against.
CREATE OR REPLACE FUNCTION knowledge.search_query(p_query text)
RETURNS tsquery
LANGUAGE sql STABLE PARALLEL SAFE
AS $$
    SELECT to_tsquery('simple', public.unaccent('public.unaccent'::regdictionary, p_query));
$$;

CREATE INDEX ix_article_search ON knowledge.article USING gin (knowledge.article_vector(title, summary, body, tags));
CREATE INDEX ix_article_version_search ON knowledge.article_version USING gin (knowledge.article_vector(title, summary, body, tags));
