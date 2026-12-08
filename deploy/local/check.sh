#!/usr/bin/env bash
# Non-mutating contract smoke test; does not send email or create accounts.
set -euo pipefail
api="${API_URL:-http://127.0.0.1:5281}"
web="${WEB_URL:-http://127.0.0.1:5081}"
curl -fsS "$api/health"; echo
if [[ "${WEB_FORWARDED_HTTPS:-false}" == true ]]; then
  curl -fsS -H 'X-Forwarded-Proto: https' "$web/health/backend"; echo
else
  curl -fsS "$web/health/backend"; echo
fi
for route in login register registration-code password-reset-code reset-password; do
  status=$(curl -sS --max-time 15 -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' -d '{' "$api/api/Auth/$route")
  [[ "$status" == 400 ]] || { echo "FAIL $route: HTTP $status (expected 400 for malformed JSON)"; exit 1; }
  echo "PASS route validation: $route ($status)"
done
echo 'Routing smoke test only. Real account and email flows still require manual verification.'
