#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-}" in
  create) operation=--create-staff ;;
  reset) operation=--reset-staff-password ;;
  *) echo 'Usage: bash staff.sh create|reset'; exit 2 ;;
esac
sudo docker compose --env-file .env exec api dotnet JobMatchAI.dll "$operation"
