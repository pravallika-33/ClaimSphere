import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { test, expect } from '@playwright/test'
import { login } from './utils'

const ESTIMATE = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../sample-documents/intake/5-priya-photos-only/later/altima-rear-estimate.pdf')

// CL16 (Priya, photos only) has its repair estimate promised and the cost not known yet.
// When she uploads it, ClaimSphere reads it (layout rules, no AI), checks it is an estimate,
// compares it with the claim, fills in the cost and recalculates severity (Medium → Low).
// Not additive: run on a freshly reset ClaimSphere_Verify database.
test('a promised estimate uploaded later is checked, compared, and fills in the cost and severity', async ({ page }) => {
  await login(page, 'Customer', 'priya@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await page.goto('/customer/claims/16') // CL16 = id 16 in the seed
  const row = page.locator('tr', { hasText: 'Repair estimate' }).filter({ hasText: 'Still to come' })
  await row.getByRole('button', { name: 'Upload' }).click()
  await row.locator('input[type="file"]').setInputFiles(ESTIMATE)
  await row.getByRole('button', { name: 'Upload' }).click()
  // Reading the estimate and re-running the risk checks can take a while (online address and weather look-ups).
  await expect(page.getByText('Thanks, your repair estimate is received.')).toBeVisible({ timeout: 30000 })
  await page.getByRole('button', { name: 'Sign Out' }).click()

  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster$/)
  await page.goto('/adjuster/review/16')
  await expect(page.locator('.cs-stat', { hasText: 'Reported loss' })).toContainText('$1,180')
  await expect(page.locator('.cs-stat', { hasText: 'Reported loss' })).toContainText('from estimate')
  await expect(page.locator('.cs-stat', { hasText: 'Severity' })).toContainText('Low')
  await expect(page.locator('.cs-stat', { hasText: 'Severity' })).toContainText('was Medium')
  await expect(page.getByText('Severity changed from Medium to Low: Estimate total $1,180.')).toBeVisible()

  // Its readings side by side (B1c): read by ClaimSphere's rules at upload, no AI reading yet.
  await page.getByRole('tab', { name: 'Verification' }).click()
  await expect(page.getByText(/open every document's readings/)).toBeVisible() // CL16 is still New
  const estimate = page.locator('tr', { hasText: 'altima-rear-estimate.pdf' })
  await estimate.getByRole('button', { name: /Readings|Review/ }).click()
  const panel = page.locator('tr.dr-panel')
  await expect(panel.locator('.dr-cmp')).toContainText('VIN')
  await expect(panel.locator('.dr-cmp')).toContainText('ClaimSphere only')
  await panel.getByRole('button', { name: /Close the readings/ }).click()
  await expect(panel).toHaveCount(0)

  // B3: Priya's upload made ClaimSphere check the claim for automatic approval. The estimate
  // is small and the story is fine, but her photos haven't been seen by anyone (no AI here),
  // so the Decision tab says why it wasn't approved automatically.
  await page.getByRole('tab', { name: 'Decision' }).click()
  const auto = page.getByRole('region', { name: 'Automatic approval' })
  await expect(auto).toContainText('Why not approved automatically')
  await expect(auto).toContainText('Estimate $1,180.00 is under $3,000')
  await expect(auto.locator('li', { hasText: 'Documents' })).toContainText('need')
})
