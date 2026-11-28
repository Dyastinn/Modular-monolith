#!/bin/sh
# Puts a backup back. Run it on the server, in this folder:
#   ./restore.sh backups/yasda-2026-11-28.dump
# It stops the app, replaces the database with the dump, and (if the matching yasda-DATE-attachments.tar.gz is beside it) replaces the
# attachments with the archive. Then it starts the app again. Everything saved after the backup was made is lost: that is what a
# restore means. Use `docker compose` instead of `podman compose` if that is what this server runs.
set -e

dump=$1
if [ -z "$dump" ] || [ ! -f "$dump" ]; then
    echo "Usage: ./restore.sh backups/yasda-DATE.dump" >&2
    exit 1
fi
files="${dump%.dump}-attachments.tar.gz"

echo "Stopping the app..."
podman compose stop caddy api

echo "Restoring the database from $dump..."
podman compose exec -T db pg_restore --username yasda_owner --dbname yasda --clean --if-exists --no-owner < "$dump"

if [ -f "$files" ]; then
    echo "Restoring the attachments from $files..."
    podman compose run --rm --no-deps -T -v "$(pwd)/$files:/restore/attachments.tar.gz:ro,z" --entrypoint sh api \
        -c 'rm -rf /var/lib/yasda/attachments/* && tar -xzf /restore/attachments.tar.gz -C /var/lib/yasda/attachments'
else
    echo "No attachments archive beside the dump ($files): the attachments are left as they are." >&2
fi

echo "Starting the app..."
podman compose start api caddy
echo "Done. Sign in and check a ticket with a file on it."
