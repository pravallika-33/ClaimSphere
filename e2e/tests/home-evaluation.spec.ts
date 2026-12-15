import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { test, expect, Page } from '@playwright/test'
import { login } from './utils'

// LOB Phase 4c on the seeded home claim CL17 (Jordan's kitchen fire, Sam's): the items are valued with
// wear (age ÷ lifespan, at most 80%), the one $1,000 deductible comes off what is paid now, and the wear
// is held back until Jordan sends the final invoice. Not additive: run on a freshly reset ClaimSphere_Verify.
const LATER = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../sample-documents/home/1-jordan-kitchen-fire/later')
const REPORT = path.join(LATER, 'edison-fire-department-report.pdf')
const ESTIMATE = path.join(LATER, 'maple-ave-contractor-estimate.pdf')
const INVOICE = path.join(LATER, 'raritan-final-invoice.pdf')

async function signOutAndLogin(page: Page, portal: 'Customer' | 'Employee', email: string) {
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await login(page, portal, email, 'Test@123')
}

// The customer uploads a document they promised, from its "Still to come" row.
async function uploadPromised(page: Page, name: string, file: string) {
  const row = page.locator('tr', { hasText: name }).filter({ hasText: 'Still to come' })
  await row.getByRole('button', { name: 'Upload' }).click()
  await row.locator('input[type="file"]').setInputFiles(file)
  await row.getByRole('button', { name: 'Upload' }).click()
  await expect(page.locator('tr', { hasText: name }).filter({ hasText: 'Still to come' })).toHaveCount(0, { timeout: 15000 })
}

async function addItem(page: Page, item: { description: string; kind?: string; cost: string; age?: string; date?: string }) {
  await page.getByRole('button', { name: /^\+ Add an? (item|expense)$/ }).click()
  await page.locator('#home-item-description').fill(item.description)
  if (item.kind) await page.locator('#home-item-kind').selectOption({ label: item.kind })
  await page.locator('#home-item-cost').fill(item.cost)
  if (item.age) await page.locator('#home-item-age').fill(item.age)
  if (item.date) await page.locator('#home-item-date').fill(item.date)
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page.locator('.cs-table tbody tr', { hasText: item.description })).toBeVisible()
}

test('a home claim is valued item by item, paid now, and the held-back wear is paid after the final invoice', async ({ page }) => {
  // Jordan sends the fire department report he promised.
  await login(page, 'Customer', 'jordan@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await page.goto('/customer/claims/17') // CL17 = id 17 in the seed
  await uploadPromised(page, 'Fire department report', REPORT)

  // Sam verifies: the contractor's estimate, and each document reviewed by hand.
  await signOutAndLogin(page, 'Employee', 'sam@test.com')
  await expect(page).toHaveURL(/\/adjuster$/)
  await page.goto('/adjuster/review/17')
  await page.getByRole('button', { name: 'Start review' }).click()
  await page.getByRole('tab', { name: 'Verification' }).click()
  await page.getByRole('button', { name: 'Upload', exact: true }).click()
  await page.locator('form').getByLabel('Document type').selectOption({ label: "Contractor's Estimate" })
  await page.getByLabel(/File \(PDF/).setInputFiles(ESTIMATE)
  await page.locator('form').getByRole('button', { name: 'Upload', exact: true }).click()
  await expect(page.getByText('maple-ave-contractor-estimate.pdf')).toBeVisible()
  const markReviewed = page.getByRole('button', { name: 'Mark reviewed' })
  for (let i = 0; i < 3; i++) {
    await markReviewed.first().click()
    await expect(markReviewed).toHaveCount(2 - i)
  }
  await page.getByRole('button', { name: 'Complete verification' }).click()

  // Evaluation: wear = age ÷ lifespan, at most 80%; cleaning has none; hotel receipts have no deductible.
  await expect(page.getByRole('button', { name: '+ Add an item' })).toBeVisible()
  await addItem(page, { description: 'Kitchen cabinets, upper and lower', kind: 'Cabinets (20 yrs)', cost: '7800', age: '12' })
  await addItem(page, { description: 'Smoke cleaning and deodorizing', kind: 'Cleaning, labor and debris removal (no wear)', cost: '2850' })
  const cabinets = page.locator('.cs-table tbody tr', { hasText: 'Kitchen cabinets' })
  await expect(cabinets).toContainText('60%')
  await expect(cabinets).toContainText('$3,120')
  const rail = page.locator('.cs-rail')
  await expect(rail.locator('.ev-money').first()).toContainText('Pay now$4,970')
  await expect(rail.locator('.ev-money').first()).toContainText('Held back until the repair$4,680')

  await page.getByRole('button', { name: /^Personal Property/ }).click()
  await addItem(page, { description: 'Kitchen curtains and towels', kind: 'Clothing and textiles (5 yrs)', cost: '250', age: '5' })
  await expect(page.locator('.cs-table tbody tr', { hasText: 'Kitchen curtains' })).toContainText('max 80%')

  await page.getByRole('button', { name: /^Loss of Use/ }).click()
  await addItem(page, { description: 'Hotel, 21 nights at $140', cost: '2940', date: '2026-11-08' })

  const whole = rail.locator('.cs-panel-section', { hasText: 'Whole claim' })
  await expect(whole).toContainText('Pay now$7,960')
  await expect(whole).toContainText('After the repair (up to)$4,880')
  await page.getByRole('button', { name: 'Finalize evaluation' }).click()
  await expect(page.getByText('✓ Evaluation finalized.')).toBeVisible()

  // Decision: a Full approval, the customer message says now and after the repair.
  await page.getByRole('button', { name: 'Continue to decision' }).click()
  await page.getByRole('radio', { name: /Full approval/ }).click()
  await expect(page.locator('#dec-explanation')).toHaveValue(/We'll pay \$7,960 now.*Up to \$4,880 more/)
  await page.getByLabel('Internal note (never shown to the customer)').fill('Kitchen fire; contractor estimate checked against the photos.')
  await page.getByRole('button', { name: 'Submit decision' }).click()
  await expect(page.getByText('Decision recorded')).toBeVisible()

  // First payment; the held-back amount then waits for proof of repair.
  await page.getByRole('button', { name: 'Start settlement' }).click()
  await page.getByLabel('Method').selectOption({ label: 'Bank transfer' })
  await page.getByRole('button', { name: 'Record first payment' }).click()
  await expect(page.locator('.ev-label', { hasText: 'After the repair' })).toContainText('Waiting')
  await expect(page.getByRole('button', { name: 'Close claim' })).toHaveCount(0)

  // Jordan sees both amounts and sends the final invoice.
  await signOutAndLogin(page, 'Customer', 'jordan@test.com')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await page.goto('/customer/claims/17')
  const payments = page.getByTestId('home-payments')
  await expect(payments).toContainText('Approved now$7,960')
  await expect(payments).toContainText('After the repair (up to)$4,880')
  await expect(payments).toContainText('Send your final repair invoice by')
  await uploadPromised(page, 'Final repair invoice', INVOICE)

  // Sam pays what was spent above the worth today, up to the held-back amount, and closes.
  await signOutAndLogin(page, 'Employee', 'sam@test.com')
  await expect(page).toHaveURL(/\/adjuster$/)
  await page.goto('/adjuster/review/17')
  await page.getByRole('tab', { name: 'Decision' }).click()
  await expect(page.locator('.ev-label', { hasText: 'After the repair' })).toContainText('Invoice received')
  await page.locator('#held-back-invoice').fill('10650')
  await expect(page.getByText('At most $4,680 for these totals.')).toBeVisible()
  await page.locator('#held-back-receipts').fill('250')
  await expect(page.getByText('At most $4,880 for these totals.')).toBeVisible()
  await page.locator('#held-back-method').selectOption({ label: 'Bank transfer' })
  await page.getByRole('button', { name: 'Confirm repair and record second payment' }).click()
  await expect(page.locator('.ev-label', { hasText: 'After the repair' })).toContainText('Paid')
  await page.getByRole('button', { name: 'Close claim' }).click()
  await expect(page.getByText(/Closed .* No further actions for this claim/).first()).toBeVisible()

  await signOutAndLogin(page, 'Customer', 'jordan@test.com')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await page.goto('/customer/claims/17')
  await expect(page.getByTestId('home-payments')).toContainText(/after the repair\$4,880/)
})
