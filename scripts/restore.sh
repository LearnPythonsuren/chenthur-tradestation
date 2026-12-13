#!/usr/bin/env bash
# Restores a dump made by scripts/backup.sh into the running Docker Compose install.
#   scripts/restore.sh backups/tradestation-20261213T040000Z.dump [--yes]
# This REPLACES all current data. Use the .env that belongs to the backup: data encrypted with other
# keys cannot be read, and sessions signed with other keys are invalid.
set -euo pipefail
cd "$(dirname "$0")/.."

file="${1:-}"
[[ -n "$file" && -f "$file" ]] || { echo "Usage: scripts/restore.sh <backup.dump> [--yes]" >&2; exit 2; }
if [[ "${2:-}" != "--yes" ]]; then
  read -r -p "Replace ALL current TradeStation data with $file? Type 'restore' to continue: " answer
  [[ "$answer" == "restore" ]] || { echo "Cancelled."; exit 1; }
fi

app_services=(api realtime marketdata-worker history-worker analytics-worker strategy-worker execution-worker frontend)
tmp="/tmp/restore-$$.dump"
echo "Stopping application services..."
docker compose stop "${app_services[@]}" >/dev/null
docker compose cp "$file" "postgres:$tmp" >/dev/null
echo "Restoring..."
docker compose exec -T postgres pg_restore -U postgres -d tradestation --clean --if-exists \
  --single-transaction --exit-on-error "$tmp"
docker compose exec -T postgres rm -f "$tmp"
echo "Starting the stack..."
docker compose up -d --no-build --wait --wait-timeout 300 >/dev/null
echo "Restore complete."
