#!/usr/bin/env bash
# Backs up the TradeStation database of a running Docker Compose install.
#   scripts/backup.sh               -> backups/tradestation-<UTC timestamp>.dump
#   scripts/backup.sh path/to/file.dump
# The dump is PostgreSQL custom format (compressed). It does NOT contain the encryption keys:
# keep a copy of .env (separately protected) with your backups, or the restored data is unreadable.
set -euo pipefail
cd "$(dirname "$0")/.."

out="${1:-backups/tradestation-$(date -u +%Y%m%dT%H%M%SZ).dump}"
mkdir -p "$(dirname "$out")"
tmp="/tmp/backup-$$.dump"

docker compose exec -T postgres pg_dump -U postgres -d tradestation --format=custom --file="$tmp"
docker compose cp "postgres:$tmp" "$out" >/dev/null
docker compose exec -T postgres rm -f "$tmp"
chmod 600 "$out"
echo "Backup written: $out ($(du -h "$out" | cut -f1))"
echo "Reminder: back up .env too (it holds the keys that decrypt stored credentials)."
