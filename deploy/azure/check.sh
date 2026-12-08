#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
curl --fail --silent --show-error http://127.0.0.1:5282/health; echo
# Direct web health uses HTTP; simulate the trusted local TLS proxy.
curl --fail --silent --show-error -H 'X-Forwarded-Proto: https' http://127.0.0.1:5082/health; echo
curl --fail --silent --show-error -H 'X-Forwarded-Proto: https' http://127.0.0.1:5082/health/backend; echo
API_URL=http://127.0.0.1:5282 WEB_URL=http://127.0.0.1:5082 WEB_FORWARDED_HTTPS=true bash ../local/check.sh
sudo docker compose --env-file .env exec -T web dotnet JobMatchAI.Web.dll --check-gemini
