#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
# This legacy archive-only backup is not sufficient for PostgreSQL.
provider=$(sudo docker compose --env-file .env exec -T api printenv Database__Provider)
if [[ "${provider,,}" != sqlite ]]; then
  echo 'Refusing incomplete backup: PostgreSQL requires pg_dump plus private data-directory backup.' >&2
  exit 1
fi
# Cold backup: stop writers, include private uploads and encryption keys.
sudo docker compose --env-file .env stop web api
trap 'sudo docker compose --env-file .env start api web' EXIT
sudo install -d -m 0700 /var/backups/jobmatch
sudo sh -c 'umask 077; tar -czf /var/backups/jobmatch/production-$(date -u +%Y%m%dT%H%M%SZ).tar.gz -C /var/lib/jobmatch production'
