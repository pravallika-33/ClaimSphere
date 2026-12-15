import { test, expect, Page } from '@playwright/test'
import { login } from './utils'

// Claim lifecycle endings (03 Remaining Work §3–§4) on a freshly seeded database, where
// CL0N is claim id N on a fresh database: CL05 is approved for $850 (Dana), CL06 is denied (Sam),
// CL04 waits on Priya for two requested documents (Alex).

async function openAsAdjuster(page: Page, email: string, claimNumber: string, claimId: number, tab: string) {
  await login(page, 'Employee', email, 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto(`/adjuster/review/${claimId}`)
  await expect(page.getByRole('heading', { name: new RegExp(claimNumber) })).toBeVisible()
  await page.getByRole('tab', { name: tab }).click()
}

async function openAsCustomer(page: Page, email: string, claimId: number) {
  await page.context().clearCookies()
  await login(page, 'Customer', email, 'Test@123')
  await expect(page).toHaveURL(/\/customer/)
  await page.goto(`/customer/claims/${claimId}`)
}

test('approved claim: start settlement, record a lower amount with a note, close', async ({ page }) => {
  await openAsAdjuster(page, 'dana@test.com', 'CL05', 5, 'Decision')

  await page.getByRole('button', { name: 'Start settlement' }).click()
  await expect(page.getByLabel('Settled amount')).toHaveValue('850')

  const record = page.getByRole('button', { name: 'Record settlement' })
  await page.getByLabel('Method').selectOption({ label: 'Check' })
  await page.getByLabel('Reference (optional)').fill('CHK-77')

  // More than approved is blocked; less than approved needs the internal note.
  await page.getByLabel('Settled amount').fill('900')
  await expect(page.getByText(/more than the approved \$850/)).toBeVisible()
  await expect(record).toBeDisabled()
  await page.getByLabel('Settled amount').fill('800')
  await expect(page.getByText('Internal note (required: less than approved)')).toBeVisible()
  await expect(record).toBeDisabled()
  await page.getByLabel(/Internal note/).fill('Customer accepted $800 after a shop discount.')
  await record.click()

  await expect(page.getByText('$800 of $850')).toBeVisible()
  await page.getByRole('button', { name: 'Close claim' }).click()
  await expect(page.getByText(/Closed .*No further actions/)).toBeVisible()

  // The customer sees the amount, date and reference, never the internal note.
  await openAsCustomer(page, 'marcus@test.com', 5)
  await expect(page.getByText('Settled: $800')).toBeVisible()
  await expect(page.getByText('Reference CHK-77')).toBeVisible()
  await expect(page.getByText('This claim has been approved and settled.', { exact: false })).toBeVisible()
  await expect(page.getByText('shop discount')).toHaveCount(0)
  // Every step, Closed included, is ticked.
  await expect(page.locator('.claim-timeline-step-done')).toHaveCount(6)
})

test('denied claim can be closed and reads "Denied · Closed" to the customer', async ({ page }) => {
  await openAsAdjuster(page, 'sam@test.com', 'CL06', 6, 'Decision')

  await page.getByRole('button', { name: 'Close claim' }).click()
  await expect(page.getByText(/Closed .*No further actions/)).toBeVisible()

  await openAsCustomer(page, 'marcus@test.com', 6)
  await expect(page.getByText('Denied · Closed')).toBeVisible()
  await expect(page.getByText('This claim was denied and is now closed.', { exact: false })).toBeVisible()
  await expect(page.getByText('approved', { exact: false })).toHaveCount(0)
  // Settlement doesn't apply to a denial; Closed is ticked.
  const settlementStep = page.locator('.claim-timeline-step', { hasText: 'Settlement' })
  await expect(settlementStep).toHaveClass(/claim-timeline-step-skipped/)
  await expect(settlementStep.getByText('Not applicable')).toBeVisible()
  await expect(page.locator('.claim-timeline-step', { hasText: 'Closed' })).toHaveClass(/claim-timeline-step-done/)
})

test('customer stepper ticks Assigned as soon as an adjuster is assigned', async ({ page }) => {
  // CL11 is New with Dana already assigned: Submitted and Assigned done, Review current.
  await openAsCustomer(page, 'marcus@test.com', 11)
  await expect(page.getByRole('heading', { name: /CL11/ })).toBeVisible()
  await expect(page.locator('.claim-timeline-step-done')).toHaveCount(2)
  await expect(page.locator('.claim-timeline-step', { hasText: 'Review' })).toHaveClass(/claim-timeline-step-current/)
})

test('withdrawing the last open request puts the claim back to Under review', async ({ page }) => {
  await openAsAdjuster(page, 'alex@test.com', 'CL04', 4, 'Verification')

  const openRows = page.locator('.cs-table tr', { has: page.getByRole('button', { name: 'Withdraw' }) })
  await expect(openRows.first()).toBeVisible()
  const count = await openRows.count()
  expect(count).toBeGreaterThan(0)

  for (let i = 0; i < count; i++) {
    await openRows.first().getByRole('button', { name: 'Withdraw' }).click()
    await page.getByLabel(/Why are you withdrawing it/).fill('Documents no longer needed for this review.')
    await page.getByRole('button', { name: 'Withdraw request' }).click()
    await expect(page.getByRole('button', { name: 'Withdraw request' })).toBeHidden()
  }

  await expect(page.locator('.cs-badge', { hasText: 'Withdrawn' })).toHaveCount(count)
  await expect(page.getByText('No open information requests')).toBeVisible()
  await expect(page.getByText('Under Review').first()).toBeVisible()

  // Priya no longer has anything to do, and doesn't see the adjuster's reason.
  await openAsCustomer(page, 'priya@test.com', 4)
  await expect(page.getByText('Request withdrawn: no longer needed').first()).toBeVisible()
  await expect(page.getByText('Action Required')).toHaveCount(0)
  await expect(page.getByText('no longer needed for this review')).toHaveCount(0)
})
