#!/usr/bin/env bash
# Run from the approved Azure Linux VM, after deployment using deploy/azure/compose.yaml.
# No provisioning, schema migrations, account creation, or secrets printed.
set -uo pipefail
if [[ ! -f deploy/azure/compose.yaml ]]; then echo 'Run from the official repository root.'; exit 2; fi
cd deploy/azure || exit 2
[[ -f .env ]] || { echo 'Missing private deploy/azure/.env'; exit 2; }
for cmd in curl python3 sudo; do command -v "$cmd" >/dev/null || { echo "Missing $cmd"; exit 2; }; done
compose=(sudo docker compose --env-file .env)
failed=0
check() { local label="$1"; shift; if "$@"; then printf 'PASS: %s\n' "$label"; else printf 'FAIL: %s\n' "$label"; failed=1; fi; }
api_health() { curl -fsS --max-time 15 http://127.0.0.1:5282/health | python3 -c 'import json,sys; d=json.load(sys.stdin); sys.exit(not(d.get("app")=="JobMatch.CSharp.Api" and d.get("ready") is True and d.get("database")=="PostgreSql" and d.get("registrationEmailConfigured") is True))'; }
web_health() { curl -fsS --max-time 15 -H 'X-Forwarded-Proto: https' http://127.0.0.1:5082/health/backend | python3 -c 'import json,sys; sys.exit(json.load(sys.stdin).get("ready") is not True)'; }
public_health() { curl -fsS --max-time 20 "$1/health/backend" | python3 -c 'import json,sys; sys.exit(json.load(sys.stdin).get("ready") is not True)'; }
check 'Compose configuration parses' "${compose[@]}" config --quiet
check 'API health, PostgreSQL connectivity, SMTP settings present' api_health
check 'Web-to-API health' web_health
if [[ $# -eq 1 && "$1" =~ ^https://[A-Za-z0-9.-]+(:[0-9]+)?/?$ ]]; then check 'Public HTTPS and backend health' public_health "${1%/}"; else echo 'PENDING: supply public HTTPS origin as sole argument'; failed=1; fi
check 'Malformed auth request validation' env API_URL=http://127.0.0.1:5282 WEB_URL=http://127.0.0.1:5082 WEB_FORWARDED_HTTPS=true bash ../local/check.sh
check 'Live Gemini synthetic greeting (uses API quota)' "${compose[@]}" exec -T web dotnet JobMatchAI.Web.dll --check-gemini
check 'Ranking model file present (not model quality or compatibility)' "${compose[@]}" exec -T api test -s /app/MLModels/candidateRankingModel.zip
printf '\nMANUAL RELEASE GATES (not automatically verified):\n- Real verification/reset email and all five role workflows\n- Reviewed PostgreSQL migration or approved dedicated database; account migration/provisioning\n- Backup and restore drill on separate database; private uploads and encryption keys\n- Validated ML model, evaluated ranking pipeline, and removal of Resume API guard only after tests\n- Security review, HTTPS-only access, private data isolation and restart persistence\n'
if (( failed )); then echo 'AUTOMATED PRODUCTION PROBES INCOMPLETE OR FAILED'; exit 1; fi
echo 'AUTOMATED PROBES PASSED; MANUAL RELEASE GATES STILL REQUIRED.'
