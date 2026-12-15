import { test, expect, Page } from '@playwright/test'
import { login } from './utils'

// Evaluation design §15 / Policy-Vehicle rules §15, end to end in the adjuster UI:
// Sam evaluates seeded CL03 (Priya's 2025 BMW X5, Luxury, Collision $1,000 / $100,000)
// from a repair estimate and approves it. $18,200 estimate -> $17,500 supported -> $16,500.
//
// Not additive: it moves CL03 to Approved, so run it on a freshly reset
// ClaimSphere_Verify database: scripts/demo-db.sh reset ClaimSphere_Verify (see sample-documents/README.md).

const LINES: [string, string, string][] = [
  ['Front bumper / exterior repair', 'Body / Exterior', '4500'],
  ['Windshield / glass', 'Glass', '5400'],
  ['Headlamp', 'Lighting', '3000'],
  ['Paint / refinish', 'Paint / Refinish', '2500'],
  ['Calibration / electronics', 'Calibration / Electronics', '2800'],
]

const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')

// On a freshly seeded database CL03 is claim id 3.
async function openClaim(page: Page, claimNumber: string, claimId: number) {
  await login(page, 'Employee', 'sam@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto(`/adjuster/review/${claimId}`)
  await expect(page.getByRole('heading', { name: new RegExp(claimNumber) })).toBeVisible()
}

test('adjuster evaluates CL03 line by line and approves the calculated payable', async ({ page }) => {
  await openClaim(page, 'CL03', 3)

  // Verification: attach the shop's repair estimate (adjuster uploads count as reviewed), then complete.
  await page.getByRole('tab', { name: 'Verification' }).click()
  await page.getByRole('button', { name: 'Upload', exact: true }).click()
  await page.getByLabel('Document type').selectOption({ label: 'Repair Estimate' })
  await page.getByLabel(/File \(PDF/).setInputFiles({ name: 'bmw-estimate.pdf', mimeType: 'application/pdf', buffer: PDF })
  await page.locator('form').getByRole('button', { name: 'Upload', exact: true }).click()
  await expect(page.getByText('bmw-estimate.pdf')).toBeVisible()
  await page.getByRole('button', { name: 'Complete verification' }).click()

  // Evaluation: enter each line; ClaimSphere applies the Luxury benchmarks.
  await expect(page.getByRole('button', { name: '+ Add line' })).toBeVisible()
  for (const [description, category, estimate] of LINES) {
    await page.getByRole('button', { name: '+ Add line' }).click()
    await page.getByLabel('Repair item').fill(description)
    await page.getByLabel('Category').selectOption({ label: category })
    await page.getByLabel('Estimate', { exact: true }).fill(estimate)
    await page.getByRole('button', { name: 'Save line' }).click()
    await expect(page.locator('.ev-table tbody tr', { hasText: description })).toBeVisible()
  }

  const glass = page.locator('.ev-table tbody tr', { hasText: 'Windshield / glass' })
  await expect(glass.getByText('Over by $400')).toBeVisible()
  await expect(glass.getByText('capped at $5,000')).toBeVisible()
  await expect(page.getByText('2 of 5 lines over benchmark')).toBeVisible()

  const payable = page.locator('.ev-total')
  await expect(payable).toContainText('$16,500')

  await page.getByRole('button', { name: 'Finalize evaluation' }).click()
  await expect(page.getByText('Lines are locked.')).toBeVisible()
  await expect(page.getByRole('button', { name: '+ Add line' })).toHaveCount(0)

  // Decision: benchmark caps alone are a Full approval.
  await page.getByRole('button', { name: 'Continue to Decision' }).click()
  await expect(page.getByText('Why Full Approval:')).toBeVisible()
  await expect(page.getByRole('radio', { name: /Partial approval/ })).toBeDisabled()
  await page.getByRole('radio', { name: /Full approval/ }).click()
  await page.getByLabel('Internal note (never shown to the customer)').fill('Glass and calibration capped at Luxury benchmarks.')
  await page.getByRole('button', { name: 'Submit decision' }).click()

  await expect(page.getByText('Decision recorded')).toBeVisible()
  // The decision panel's calculated payable (the settlement rail repeats it as the approved amount).
  await expect(page.locator('.cs-kv').getByText('$16,500', { exact: true })).toBeVisible()
})
