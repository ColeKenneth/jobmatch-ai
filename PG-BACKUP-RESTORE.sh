#!/usr/bin/env bash
# Run on approved Linux VM from official repo root, NOT on Windows PowerShell.
set -euo pipefail
umask 077
mode=${1:-}
for c in psql pg_dump pg_restore sha256sum; do command -v "$c" >/dev/null || { echo "Missing $c"; exit 2; }; done
: "${PGHOST:?Set PGHOST to approved PostgreSQL host}"
: "${PGUSER:?Set PGUSER to approved PostgreSQL user}"
: "${PGDATABASE:?Set PGDATABASE explicitly}"
export PGSSLMODE=verify-full
: "${PGSSLROOTCERT:?Set PGSSLROOTCERT to trusted CA bundle}"
# Use a protected ~/.pgpass or PGPASSFILE; never put passwords in commands.
[[ "$PGDATABASE" =~ ^[a-zA-Z0-9_]+$ ]] || exit 2
case "$mode" in
 backup)
  [[ -f deploy/azure/compose.yaml && -f deploy/azure/.env ]] || { echo 'Run at official repo root with configured Azure deployment'; exit 2; }
  compose=(sudo docker compose --project-directory deploy/azure --env-file deploy/azure/.env -f deploy/azure/compose.yaml)
  psql -X -w -v ON_ERROR_STOP=1 -c 'SELECT current_database(), current_user, inet_server_addr();'
  echo 'Compare this target with the private POSTGRES_CONNECTION in .env. Stop any other writers first.'
  read -r -p "Type BACKUP-$PGDATABASE to approve maintenance downtime: " confirm
  [[ "$confirm" == "BACKUP-$PGDATABASE" ]] || exit 2
  [[ $("${compose[@]}" exec -T api printenv Database__Provider) == PostgreSql ]] || { echo 'API is not configured for PostgreSql'; exit 2; }
  dest=$(mktemp -d "$HOME/jobmatch-backup-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX")
  # Restart services on success or failure. Run only when both were running.
  [[ $("${compose[@]}" ps --status running --services | grep -Ec '^(api|web)$') == 2 ]] || { echo 'Both api and web must be running'; exit 2; }
  trap '"${compose[@]}" start api web' EXIT
  "${compose[@]}" stop web api
  pg_dump -w --format=custom --file="$dest/database.dump"
  pg_restore --list "$dest/database.dump" > "$dest/archive-list.txt"
  sudo tar -czf - -C /var/lib/jobmatch production > "$dest/private-data.tar.gz"
  tar -tzf "$dest/private-data.tar.gz" >/dev/null
  printf '%s\n' "$PGDATABASE" > "$dest/source-database.txt"
  (cd "$dest"; sha256sum database.dump private-data.tar.gz source-database.txt > SHA256SUMS)
  echo "BACKUP CREATED: $dest (private; encrypt and copy to approved off-host storage)"
  echo 'Archive readability checked; actual restore drill still required.'
  ;;
 restore-test)
  dest=$(realpath "${2:?Supply backup directory}")
  (cd "$dest"; sha256sum -c SHA256SUMS)
  source_db=$(cat "$dest/source-database.txt")
  [[ "$PGDATABASE" == jobmatch_restore_* && "$PGDATABASE" != "$source_db" ]] || { echo 'Use a separate empty database named jobmatch_restore_*; never production'; exit 2; }
  psql -X -w -v ON_ERROR_STOP=1 -c 'SELECT current_database(), current_user, inet_server_addr();'
  objects=$(psql -X -w -At -v ON_ERROR_STOP=1 -c "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON c.relnamespace=n.oid WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_%';")
  [[ "$objects" == 0 ]] || { echo 'Restore database not empty; refusing'; exit 2; }
  read -r -p "Type RESTORE-$PGDATABASE to confirm isolated test target: " confirm
  [[ "$confirm" == "RESTORE-$PGDATABASE" ]] || exit 2
  pg_restore -w --single-transaction --exit-on-error --no-owner --no-privileges --dbname="$PGDATABASE" "$dest/database.dump"
  psql -X -w -v ON_ERROR_STOP=1 -c 'SELECT count(*) AS restored_user_count FROM public.users;'
  echo 'Database restored; compare row counts and validate roles, grants, login, private file recovery and restart in isolated staging. No production restore performed.'
  ;;
 *) echo 'Usage: bash PG-BACKUP-RESTORE.sh backup | restore-test BACKUP_DIRECTORY'; exit 2;;
esac
