import { test, expect, Page } from '@playwright/test'
import { login, openClaimForm } from './utils'

// Additive by design: creates one new claim per run and asserts on that claim's own
// claim number (never on an absolute count), so it stays repeatable without any DB
// reset. Leaves Police Report at its default ("Available"), so no promised document with a
// due date is created (a "Pending" report would add one — see ClaimCreationService).
//
// The address fields are typed directly (not via the live Photon autocomplete) so this
// test doesn't depend on a third-party service's availability — format validation alone
// (a letter in Street/City, a non-empty State, a 5-digit ZIP) is what actually gates
// progress, autocomplete is just a UX aid on top of it.
// Fills the one-page wizard for a collision and submits it; returns the new claim number.
// `facts` are the "What happened?" checkbox labels to tick.
async function submitCollision(page: Page, email: string, facts: string[], expectNotIncluded?: string) {
  await login(page, 'Customer', email, 'Test@123')

  // Starts over if a leftover draft from a previous run is still around.
  await openClaimForm(page)

  // Step 1 — everything except Review (Vehicle, Incident, What happened, Details, Documents)
  await page.locator('.report-claim-policy-option').first().locator('input[type="radio"]').check()

  await page.getByLabel('What caused it?').selectOption({ label: 'Collision with Vehicle or Object' })
  const yesterday = new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString().slice(0, 10)
  await page.getByLabel('Incident Date').fill(yesterday)
  await page.getByLabel('Incident Time').fill('14:30')
  await page.getByLabel('Street Address').fill('123 Main St')
  await page.getByLabel('City').fill('Springfield')
  await page.getByLabel('State').fill('IL')
  await page.getByLabel('ZIP Code').fill('62704')

  for (const fact of facts) {
    await page.getByLabel(fact).check()
  }
  await expect(page.getByText('Eligible to Continue')).toBeVisible({ timeout: 10000 })
  // Each ticked fact shows the coverage that handles it, with its deductible and limit.
  await expect(page.locator('.report-claim-fact', { hasText: 'My vehicle was damaged' })).toContainText(/Collision · \$[\d,]+ deductible/)
  if (expectNotIncluded) {
    await expect(page.locator('.report-claim-fact', { hasText: 'Someone else was injured' })).toContainText(
      `${expectNotIncluded}: not on your policy`
    )
    await expect(page.locator('.report-claim-fact-note')).toBeVisible()
  }

  await page.getByLabel('Description').fill('Rear-ended at a stop light during evening traffic.')
  await page.getByLabel('Estimated Loss Amount ($)').fill('1500')

  await page.getByRole('button', { name: 'Continue' }).click()

  // Step 2 — Review & submit
  await page.getByRole('button', { name: 'Submit Claim' }).click()

  await expect(page.getByText('Claim Submitted Successfully')).toBeVisible()
  const successText = await page.getByText(/Claim #/).textContent()
  const claimNumber = successText?.match(/Claim #(\S+)/)?.[1]
  expect(claimNumber).toBeTruthy()
  return claimNumber!
}

// Marcus, not Jordan: a customer has one saved draft, and Jordan's belongs to home-claims.spec.ts,
// which may run at the same time in another worker.
test('customer submits a claim through the (now 2-step) wizard', async ({ page }) => {
  const claimNumber = await submitCollision(page, 'marcus@test.com', ['My vehicle was damaged'])

  await page.getByRole('button', { name: 'Back to Dashboard' }).click()
  await expect(page).toHaveURL(/\/customer$/)

  // The new claim is in My claims on the Dashboard, as Submitted.
  const panel = page.getByTestId('my-claims-panel')
  await panel.getByRole('button', { name: /My claims/ }).click()
  const row = panel.locator('.cd-item', { hasText: claimNumber })
  await expect(row).toBeVisible()
  await expect(row.getByText('Submitted')).toBeVisible()
})

// Policy/Vehicle rules §9: Marcus's policy has no Bodily Injury Liability. Reporting an
// injury alongside his own car damage is still one claim; the injury shows as not included.
test('a reported injury without Bodily Injury coverage is recorded, not blocked', async ({ page }) => {
  await submitCollision(
    page,
    'marcus@test.com',
    ['My vehicle was damaged', 'Someone else was injured'],
    'Bodily Injury Liability',
  )
})
