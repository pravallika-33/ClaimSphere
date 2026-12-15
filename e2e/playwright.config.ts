import { defineConfig, devices } from '@playwright/test'

// Assumes the normal dev stack (SQL Server, `dotnet run`, `npm run dev`) is already
// running per the repo's PROJECT_GUIDE.md — this config doesn't try to orchestrate
// three separate processes/languages itself. See e2e/README.md.
export default defineConfig({
  testDir: './tests',
  fullyParallel: false,
  retries: 0,
  reporter: 'list',
  use: {
    // The test frontend (scripts/e2e.sh) runs on 5183, next to your own on 5173.
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:5183',
    trace: 'on-first-retry',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
