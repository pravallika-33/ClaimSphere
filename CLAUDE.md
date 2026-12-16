# ClaimSphere – Claude Code instructions

## Stack
- backend/ClaimSphere.Api – .NET 10 Web API, EF Core, Azure SQL
- backend/ClaimSphere.Api.Tests – xUnit (in-memory DB + fake AI, no secrets needed)
- frontend – React 19 + Vite, linted with oxlint
- services/document-reader – Python 3.13 FastAPI service that reads repair estimates (C# reader is the fallback)
- e2e – Playwright (local only: needs SQL Server + seeded DB, see e2e/README.md)

## Check commands (run the ones that match what you changed)
- Backend:  dotnet test backend/ClaimSphere.Api.Tests --nologo
- Frontend: cd frontend && npm run build && npm run lint
- Document reader (Python): cd services/document-reader && .venv/bin/pytest && .venv/bin/ruff check . && .venv/bin/ruff format --check .
- E2E:      cd e2e && npx playwright test   (only when asked; needs local DB)

## Rules
- Preview the list of files to change and wait for approval before non-trivial edits.
- Small, focused steps; verify each one (build/test) before the next. No over-engineering.
- Never claim tests passed without running them; show the command and result.
- Payable amounts are always calculated in the backend; never trust values sent from React.
- Document AI only summarises/extracts; it never decides eligibility, amounts or approval.
- Never read or print .env files or secrets in appsettings*.json.
- Do not commit, push, merge or deploy without explicit approval.
- Project background: README.md and docs/ (CONCEPTS.md, CODE_FLOW.md, FOLDER_STRUCTURE.md).

## Agents
architect, developer, tester and reviewer live in .claude/agents/.
`/pipeline <task>` runs the full flow. Run tester and reviewer in parallel.
