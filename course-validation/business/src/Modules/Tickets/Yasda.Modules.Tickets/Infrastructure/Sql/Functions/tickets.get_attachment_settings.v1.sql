-- The attachment limits and who changed them last. There is one row.
CREATE OR REPLACE FUNCTION tickets.get_attachment_settings()
RETURNS TABLE (max_size_mb integer, allow_images boolean, allow_pdf boolean, allow_office boolean, allow_text boolean,
               updated_utc timestamptz, updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT s.max_size_mb, s.allow_images, s.allow_pdf, s.allow_office, s.allow_text,
           s.updated_utc, s.updated_by_id, s.updated_by_name::text
    FROM tickets.attachment_settings s
    ORDER BY s.id
    LIMIT 1;
$$;
