-- Full-text search pieces. unaccent is not IMMUTABLE, so an index can't use it directly; these wrappers promise it is (it is: the
-- dictionary never changes), which lets the index below be built on them. 'simple' means no stemming: words are matched as typed,
-- so Taglish works, and a prefix ("pri:*") finds "printer".
CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;

CREATE OR REPLACE FUNCTION tickets.search_vector(p_text text)
RETURNS tsvector
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT to_tsvector('simple', public.unaccent('public.unaccent'::regdictionary, coalesce(p_text, '')));
$$;

-- The query the handler built with SearchText.ForTsQuery, unaccented the same way as the text it is matched against.
CREATE OR REPLACE FUNCTION tickets.search_query(p_query text)
RETURNS tsquery
LANGUAGE sql STABLE PARALLEL SAFE
AS $$
    SELECT to_tsquery('simple', public.unaccent('public.unaccent'::regdictionary, p_query));
$$;

CREATE INDEX ix_ticket_search ON tickets.ticket USING gin (tickets.search_vector(subject));
CREATE INDEX ix_ticket_message_search ON tickets.ticket_message USING gin (tickets.search_vector(body));
