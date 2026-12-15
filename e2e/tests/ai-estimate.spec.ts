import { test, expect } from '@playwright/test'
import { login } from './utils'

// Repair estimate review, end to end in the adjuster UI (AI Repair Estimate plan §2–§7):
// Dana analyzes the CL10 estimate (Elena's 2025 Mercedes GLE, Comprehensive $1,000 / $100,000),
// lets ClaimSphere read and review it automatically, completes verification, adds the AI's lines, accepts the suggested
// amounts, decides the oil change herself and finalizes: $6,100 estimate -> $5,550 supported
// -> $4,550 payable.
//
// The ClaimSphere review reads our sample estimate with layout rules (no AI, no token). Not
// additive: run it on a freshly reset ClaimSphere_Verify database.

test('adjuster turns the AI reading of CL10 into a finalized evaluation', async ({ page }) => {
  test.setTimeout(180_000)
  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/10') // CL10 is claim id 10 on a freshly seeded database
  await expect(page.getByRole('heading', { name: /CL10/ })).toBeVisible()

  // Verification: the seeded estimate hasn't been read yet. ClaimSphere's rules read it; the
  // readings need nothing more, so the estimate is reviewed automatically and its reading
  // confirmed. The two photos have no AI reading, so they're reviewed by hand.
  await page.getByRole('tab', { name: 'Verification' }).click()
  const estimate = page.locator('tr', { hasText: 'Repair estimate' }).first()
  await estimate.getByRole('button', { name: 'Review', exact: true }).click()
  const readings = page.locator('tr.dr-panel')
  await readings.getByRole('button', { name: /Read with ClaimSphere.s rules/ }).click()
  await expect(readings.locator('.dr-cmp')).toContainText('VIN', { timeout: 120_000 })
  await expect(readings.getByText(/reading is used automatically/)).toBeVisible()
  await expect(estimate).toContainText('Reviewed automatically')
  for (let i = 0; i < 2; i++) {
    await page.getByRole('button', { name: 'Mark reviewed' }).first().click()
  }
  await expect(page.getByText('Documents reviewed: 3 of 3')).toBeVisible()
  await page.getByRole('button', { name: 'Complete verification' }).click()

  // Evaluation: the confirmed lines arrive as Needs review, marked as AI.
  await page.getByRole('button', { name: /Add 4 lines to the evaluation/ }).click()
  await expect(page.locator('.ev-table tbody .cs-tag-ai')).toHaveCount(4)
  await page.getByRole('button', { name: /Accept suggested amounts for 3 lines/ }).click()

  const refinish = page.locator('.ev-table tbody tr', { hasText: /Refinish/ })
  await expect(refinish.getByText('Over by $400')).toBeVisible()

  // The oil change has no benchmark: the adjuster decides it.
  await page.locator('.ev-table tbody tr', { hasText: /Oil change/ }).getByRole('button', { name: 'Edit' }).click()
  await page.getByRole('group', { name: 'Line status' }).getByRole('button', { name: 'Unsupported' }).click()
  await page.locator('#ev-reason').fill('Maintenance, not part of the vandalism damage.')
  await page.getByRole('button', { name: 'Save line' }).click()

  await expect(page.locator('.ev-total')).toContainText('$4,550')
  await page.getByRole('button', { name: 'Finalize evaluation' }).click()
  await expect(page.getByText('Lines are locked.')).toBeVisible()
})
