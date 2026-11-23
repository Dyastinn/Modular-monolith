-- A ticket's files, oldest first. Internal files only when the caller is staff.
CREATE OR REPLACE FUNCTION tickets.get_ticket_attachments(p_id bigint, p_include_internal boolean)
RETURNS TABLE (id bigint, author_id bigint, author_name text, file_name text, content_type text, size_bytes bigint,
               is_internal boolean, created_utc timestamptz)
LANGUAGE sql STABLE
AS $$
    SELECT a.id, a.author_id, a.author_name::text, a.file_name::text, a.content_type::text, a.size_bytes,
           a.is_internal, a.created_utc
    FROM tickets.ticket_attachment a
    WHERE a.ticket_id = p_id AND (p_include_internal OR NOT a.is_internal)
    ORDER BY a.created_utc, a.id;
$$;

-- One file to download, or no row when it doesn't exist or the caller may not see it: someone else's ticket (p_requester_id) or an
-- internal file (p_include_internal false).
CREATE OR REPLACE FUNCTION tickets.get_attachment(p_ticket_id bigint, p_id bigint, p_requester_id bigint, p_include_internal boolean)
RETURNS TABLE (stored_name uuid, file_name text, content_type text)
LANGUAGE sql STABLE
AS $$
    SELECT a.stored_name, a.file_name::text, a.content_type::text
    FROM tickets.ticket_attachment a
    JOIN tickets.ticket t ON t.id = a.ticket_id
    WHERE a.ticket_id = p_ticket_id AND a.id = p_id
      AND (p_requester_id IS NULL OR t.requester_id = p_requester_id)
      AND (p_include_internal OR NOT a.is_internal);
$$;
