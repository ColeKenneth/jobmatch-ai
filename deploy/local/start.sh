#!/usr/bin/env bash
# Local integration only. No public listener or automatic demo seeding.
set -euo pipefail
cd "$(dirname "$0")/../.."
root="$PWD"
command -v dotnet >/dev/null || { echo 'Install .NET 10 SDK first.' >&2; exit 1; }
command -v curl >/dev/null || { echo 'Install curl first.' >&2; exit 1; }
export Data__Directory="${Data__Directory:-$root/Data}"
mkdir -p "$Data__Directory"
export ASPNETCORE_ENVIRONMENT=Development JobMatch__AutoDemo=false JobMatch__Azure=false
export Database__Provider="${Database__Provider:-Sqlite}"
export Backend__BaseUrl=http://127.0.0.1:5281/
# Refuse to attach to old processes, which may use another database.
for port in 5281 5081; do
  if (echo >/dev/tcp/127.0.0.1/$port) 2>/dev/null; then
    echo "Port $port is occupied. Stop the old service before starting this copy." >&2; exit 1
  fi
done
dotnet build JobMatchAI.API.slnx -c Release
api_pid= web_pid=
cleanup() { [[ -z "$web_pid" ]] || kill "$web_pid" 2>/dev/null || true; [[ -z "$api_pid" ]] || kill "$api_pid" 2>/dev/null || true; }
trap cleanup EXIT
trap 'exit 130' INT TERM
(cd JobMatchAI && exec dotnet bin/Release/net10.0/JobMatchAI.dll --urls http://127.0.0.1:5281) & api_pid=$!
ready=false
for i in {1..60}; do
  if curl -fsS --max-time 2 http://127.0.0.1:5281/health | grep -q '"ready":true'; then ready=true; break; fi
  kill -0 "$api_pid" 2>/dev/null || break
  sleep 1
done
[[ "$ready" == true ]] || { echo 'API startup failed; inspect output above.' >&2; exit 1; }
(cd JobMatchAI.Web && exec dotnet bin/Release/net10.0/JobMatchAI.Web.dll --urls http://127.0.0.1:5081) & web_pid=$!
ready=false
for i in {1..60}; do
  if curl -fsS --max-time 2 http://127.0.0.1:5081/health/backend | grep -q '"ready":true'; then ready=true; break; fi
  kill -0 "$web_pid" 2>/dev/null || break
  sleep 1
done
[[ "$ready" == true ]] || { echo 'Website cannot reach bundled API; inspect output above.' >&2; exit 1; }
echo 'Website READY: http://127.0.0.1:5081 (local only)'
echo 'Keep this terminal open. Ctrl+C stops both processes.'
wait -n "$api_pid" "$web_pid"
