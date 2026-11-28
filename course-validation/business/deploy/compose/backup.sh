#!/bin/sh
# Every night at BACKUP_TIME (local, from TZ), two files in /backups: the database (yasda-DATE.dump) and the ticket attachments
# (yasda-DATE-attachments.tar.gz). The database is dumped first: every attachment a dumped row points to is then in the archive made a
# moment later (a file added in between only has no row in the dump, which does no harm).
# It keeps the last KEEP_DAILY days, and the Sunday backups of the last KEEP_WEEKLY weeks.
# /backups is a folder on the host. Copy it off this machine too: a backup that dies with the server is no backup.
set -e

keep_daily=${KEEP_DAILY:-7}
keep_weekly=${KEEP_WEEKLY:-4}

backup_once() {
    day=$(date +%F)
    dump="/backups/yasda-$day.dump"
    files="/backups/yasda-$day-attachments.tar.gz"

    if pg_dump --host db --username yasda_owner --dbname yasda --format=custom --file "$dump.partial"; then
        mv "$dump.partial" "$dump"
    else
        rm -f "$dump.partial"
        echo "$(date) BACKUP FAILED: the database could not be dumped" >&2
        return
    fi

    if tar -czf "$files.partial" -C /attachments .; then
        mv "$files.partial" "$files"
        echo "$(date) backup written: $dump and $files"
    else
        rm -f "$files.partial"
        echo "$(date) BACKUP FAILED: the attachments could not be archived" >&2
    fi
}

# Removes the backups that are neither recent nor from a Sunday of the last weeks.
remove_old() {
    now=$(date +%s)
    for dump in /backups/yasda-*.dump; do
        [ -e "$dump" ] || continue
        day=$(basename "$dump" .dump | sed 's/^yasda-//')
        age=$(( (now - $(date -d "$day" +%s)) / 86400 ))
        weekday=$(date -d "$day" +%u)   # 7 is Sunday

        keep=no
        [ "$age" -le "$keep_daily" ] && keep=yes
        [ "$weekday" = 7 ] && [ "$age" -le $((keep_weekly * 7)) ] && keep=yes
        if [ "$keep" = no ]; then
            rm -f "$dump" "/backups/yasda-$day-attachments.tar.gz"
        fi
    done
}

while true; do
    target=$(date -d "today ${BACKUP_TIME:-01:00}" +%s)
    [ "$target" -le "$(date +%s)" ] && target=$(date -d "tomorrow ${BACKUP_TIME:-01:00}" +%s)
    sleep $((target - $(date +%s)))

    backup_once
    remove_old
done
