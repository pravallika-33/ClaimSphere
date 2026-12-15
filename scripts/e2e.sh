#!/usr/bin/env bash
# Runs the browser tests on their own servers, next to yours:
#   scripts/e2e.sh [playwright args]     e.g. scripts/e2e.sh tests/risk-level.spec.ts
# Resets ClaimSphere_Verify, starts its backend on :5029 and a frontend on :5183, runs Playwright,
# then stops both. Your demo backend (:5019) and frontend (:5173) keep running.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LOGS="$ROOT/local-storage/e2e-logs"
mkdir -p "$LOGS"

cleanup() {
  [[ -n "${BACKEND_PID:-}" ]] && kill "$BACKEND_PID" 2>/dev/null || true
  [[ -n "${FRONTEND_PID:-}" ]] && kill "$FRONTEND_PID" 2>/dev/null || true
  # dotnet run starts the app as a child process: stop whatever still listens on the test ports.
  lsof -tiTCP:5029 -sTCP:LISTEN 2>/dev/null | xargs kill 2>/dev/null || true
  lsof -tiTCP:5183 -sTCP:LISTEN 2>/dev/null | xargs kill 2>/dev/null || true
}
trap cleanup EXIT

"$ROOT/scripts/demo-db.sh" reset ClaimSphere_Verify >/dev/null
# No background risk backfill during tests: risk levels are still worked out when a claim opens.
# No rate limits: the tests sign in many times from this one computer.
Risk__BackfillOnStartup=false Email__Enabled=false RateLimits__Enabled=false "$ROOT/scripts/demo-db.sh" start ClaimSphere_Verify >"$LOGS/backend.log" 2>&1 &
BACKEND_PID=$!
(cd "$ROOT/frontend" && CLAIMSPHERE_API=http://localhost:5029 exec npx vite --port 5183 --strictPort) >"$LOGS/frontend.log" 2>&1 &
FRONTEND_PID=$!

echo "Waiting for the test servers ..."
for _ in $(seq 1 120); do
  if curl -s -o /dev/null http://localhost:5029/api/auth/me && curl -s -o /dev/null http://localhost:5183; then
    break
  fi
  sleep 2
done
sleep 2

cd "$ROOT/e2e"
npx playwright test "$@"
