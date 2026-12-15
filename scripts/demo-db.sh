#!/usr/bin/env bash
# Resets and runs a separate ClaimSphere database for manual testing, presentations and e2e runs.
# Your everyday database (ClaimSphere) is never touched.
#
#   scripts/demo-db.sh reset [database]   drop and recreate it, and clear its uploaded files
#   scripts/demo-db.sh start [database]   apply any new database changes, then run the backend against it
#                                         (port 5019; ClaimSphere_Verify uses 5029 so tests can run alongside)
#
# [database] defaults to ClaimSphere_Demo; e2e runs use ClaimSphere_Verify. The backend seeds
# an empty database on start, including the sample documents from sample-documents/.
# Needs the SQL Server container running: docker compose up -d sqlserver
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
API="$ROOT/backend/ClaimSphere.Api"
COMMAND="${1:-}"
DB="${2:-ClaimSphere_Demo}"
# The test database runs on its own port, so tests never collide with your demo backend.
if [[ "$DB" == "ClaimSphere_Verify" ]]; then PORT="${PORT:-5029}"; else PORT="${PORT:-5019}"; fi

if [[ "$DB" == "ClaimSphere" || "$DB" != ClaimSphere_* ]]; then
  echo "Refusing to use '$DB'. Pick a separate database such as ClaimSphere_Demo or ClaimSphere_Verify." >&2
  exit 1
fi

# Same local SQL Server as appsettings.json, different database.
export ConnectionStrings__DefaultConnection="Server=localhost,1434;Database=$DB;User Id=sa;Password=ClaimSphere_Dev123;TrustServerCertificate=True;"
STORAGE="$ROOT/local-storage/$DB"

backend_running() {
  lsof -nP -iTCP:"$PORT" -sTCP:LISTEN >/dev/null 2>&1
}

case "$COMMAND" in
  reset)
    if backend_running; then
      echo "A backend is running on port $PORT ($DB). Stop it first (Ctrl+C in its terminal), then run reset again." >&2
      exit 1
    fi
    echo "Recreating $DB ..."
    (cd "$API" && dotnet ef database drop --force && dotnet ef database update)
    rm -rf "${STORAGE:?}"
    # The test inbox's emails belong to the data just deleted. Not for the e2e database, which
    # never sends email and must not touch your inbox.
    if [[ "$DB" != "ClaimSphere_Verify" ]] && curl -s -o /dev/null --max-time 2 http://localhost:8025/api/v1/info; then
      curl -s -o /dev/null -X DELETE http://localhost:8025/api/v1/messages && echo "Emptied the Mailpit test inbox."
    fi
    echo "Done. Next: scripts/demo-db.sh start $DB  (it seeds the demo data and documents on start)"
    ;;
  start)
    if backend_running; then
      echo "A backend is already running on port $PORT. Stop it first." >&2
      exit 1
    fi
    mkdir -p "$STORAGE"
    cd "$API"
    # New tables or columns from the latest code are added without touching your data.
    echo "Applying any new database changes to $DB ..."
    dotnet ef database update >/dev/null
    echo "Starting the backend on http://localhost:$PORT with $DB (files in local-storage/$DB) ..."
    FileStorage__RootPath="$STORAGE" exec dotnet run --launch-profile http -- --urls "http://localhost:$PORT"
    ;;
  *)
    echo "Usage: scripts/demo-db.sh reset|start [database]   (default database: ClaimSphere_Demo)" >&2
    exit 1
    ;;
esac
