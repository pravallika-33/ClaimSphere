#!/usr/bin/env bash
# Makes fictional documents (repair estimate, damage photo, police report) for a claim you created
# yourself, matching its customer, policy and vehicle. Files go to sample-documents/live/<claim>/.
#
#   scripts/make-documents.sh CL15 [database] [--total 3200]
#
# [database] defaults to ClaimSphere_Demo. Needs `npm install` in e2e/ (for its Playwright browser)
# and the SQL Server container running.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
exec node "$ROOT/sample-documents/make-documents.mjs" "$@"
