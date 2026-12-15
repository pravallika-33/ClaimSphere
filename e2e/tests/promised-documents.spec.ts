import { test, expect } from '@playwright/test'
import { login } from './utils'

// CL15 (Marcus, reported from documents) has its police report promised, due 5 days after the
// database was seeded (DbSeeder.PoliceReportDueInDays), at 08:00 UTC. The
// customer is reminded; the adjuster sees it's due, can't approve, and waives it with a reason;
// the customer then sees "No longer needed" and no reminder. Not additive: run on a freshly
// reset ClaimSphere_Verify database (the waiver stays).
// The due date as the screens show it, e.g. "Oct 21". The test runs right after the reset that seeded it.
const dueDate = new Date()
dueDate.setUTCHours(8, 0, 0, 0)
dueDate.setUTCDate(dueDate.getUTCDate() + 5)
const DUE = dueDate.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })

test('a promised police report is due, blocks approval, and can be waived with a reason', async ({ page }) => {
  // Customer: reminder on the dashboard and on the claim page.
  await login(page, 'Customer', 'marcus@test.com', 'Test@123')
  const card = page.locator('.cd-action', { hasText: 'CL15' })
  await expect(card).toContainText(`Upload your police report by ${DUE}`)
  await card.getByRole('link', { name: 'Upload' }).click()
  await expect(page.getByText(`Still to come · due ${DUE}`)).toBeVisible()
  await expect(page.getByText('The police department usually sends the report within 3 to 10 business days.')).toBeVisible()
  await page.getByRole('button', { name: 'Sign Out' }).click()

  // Adjuster: due date in the Claims list, approval blocked, waive with a reason.
  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster$/)
  await page.goto('/adjuster/claims')
  const row = page.locator('tr', { hasText: 'CL15' })
  await expect(row).toContainText(`Police report due ${DUE}`)
  await row.getByRole('link').click()

  await page.getByRole('tab', { name: 'Decision' }).click()
  await expect(page.getByText(`Waiting for the police report (due ${DUE})`, { exact: false })).toBeVisible()
  await expect(page.getByRole('radio', { name: /Full approval/ })).toBeDisabled()

  await page.getByRole('button', { name: 'Go to Verification' }).click()
  const panel = page.locator('.cs-panel', { hasText: 'Promised documents' })
  await expect(panel).toContainText(`Pending · due ${DUE}`)
  await panel.getByRole('button', { name: 'Waive: not needed for this claim' }).click()
  const waive = panel.getByRole('button', { name: 'Waive police report' })
  await panel.getByRole('textbox').fill('too short')
  await expect(waive).toBeDisabled()
  await panel.getByRole('textbox').fill('Minor sideswipe; the other driver is named in the estimate notes.')
  await waive.click()
  await expect(panel).toContainText('Waived')
  await expect(panel).toContainText('Minor sideswipe; the other driver is named in the estimate notes.')

  await page.getByRole('tab', { name: 'Decision' }).click()
  await expect(page.getByText(/Waiting for the police report/)).toBeHidden()
  await page.getByRole('button', { name: 'Sign Out' }).click()

  // Customer: no reminder; the report is "No longer needed", without the internal reason.
  await login(page, 'Customer', 'marcus@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await expect(page.locator('.cd-action', { hasText: 'CL15' })).toHaveCount(0)
  await page.goto('/customer/claims/15') // CL15 = id 15 in the seed
  await expect(page.getByText('No longer needed')).toBeVisible()
  await expect(page.getByText(/Minor sideswipe/)).toHaveCount(0)
})
