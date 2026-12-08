#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
if [[ ! -f .env ]]; then
  umask 077
  cp .env.example .env
  echo 'Edit deploy/azure/.env with real values, then run this script again.'
  exit 1
fi
chmod 600 .env
sudo install -d -m 0700 -o 1654 -g 1654 /var/lib/jobmatch/production
sudo docker compose --env-file .env config --quiet
sudo docker compose --env-file .env up -d --build
sudo docker compose --env-file .env ps
