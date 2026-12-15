import { test, expect } from '@playwright/test'
import { login, openClaimForm } from './utils'

// LOB Phase 4b: Jordan reports fire damage to the home on PH01 with the step-by-step form; the claim
// goes to Sam (Senior, handles Property), who sees it under Homeowners with the home's facts. Additive:
// asserts only on the new claim's own number.

test('customer reports a kitchen fire and the property adjuster sees it', async ({ page }) => {
  await login(page, 'Customer', 'jordan@test.com', 'Test@123')
  await openClaimForm(page)

  await expect(page.getByText('What is this claim for?')).toBeVisible()
  await page.locator('.report-claim-policy-option', { hasText: '48 Maple Avenue' }).locator('input[type="radio"]').check()

  // The cause is fixed to fire or smoke and the place is the insured home: no address to type.
  await expect(page.getByLabel('What caused it?')).toHaveValue('7')
  await expect(page.getByLabel('Street Address')).toHaveCount(0)

  const yesterday = new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString().slice(0, 10)
  await page.getByLabel('Incident Date').fill(yesterday)
  await page.getByLabel('Incident Time').fill('18:15')
  await page.getByLabel('Yes').first().check()
  await page.getByLabel('Fire department report number (optional)').fill('EFD-TEST-77')
  await page.getByLabel("I'll send the fire department report later").check()

  await page.getByLabel('The house itself').check()
  await page.getByLabel('We had to stay somewhere else').check()
  await page.getByLabel('Staying elsewhere since').fill(yesterday)
  await expect(page.getByText('Eligible to Continue')).toBeVisible({ timeout: 10000 })
  await expect(page.locator('.report-claim-fact', { hasText: 'The house itself' })).toContainText(/Dwelling · \$1,000 deductible/)
  await expect(page.locator('.report-claim-fact', { hasText: 'We had to stay somewhere else' })).toContainText('Loss of Use')

  await page.getByLabel('Description').fill('A pan caught fire on the stove; smoke through the ground floor.')
  await page.locator('fieldset', { hasText: 'Is the home safe to live in now?' }).getByLabel('No').check()
  await page.getByLabel('Estimated Loss Amount ($)').fill('12000')

  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByText('What Was Damaged')).toBeVisible()
  await expect(page.getByText('Report to send later', { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Submit Claim' }).click()

  await expect(page.getByText('Claim Submitted Successfully')).toBeVisible()
  const claimNumber = (await page.getByText(/Claim #/).textContent())?.match(/Claim #(\S+)/)?.[1]
  expect(claimNumber).toBeTruthy()

  // The customer's claim page shows the home, not a vehicle, and the promised report.
  await page.getByRole('button', { name: 'View Claim' }).click()
  await expect(page.getByText('Home & Policy')).toBeVisible()
  await expect(page.getByText('⌂ 48 Maple Avenue', { exact: false }).first()).toBeVisible()
  await expect(page.getByText('Fire department report', { exact: false }).first()).toBeVisible()

  // High severity, Property: Sam (Senior, Property) gets it.
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await page.getByRole('button', { name: 'Close' }).click()
  await login(page, 'Employee', 'sam@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Claims', exact: true }).click()
  const row = page.locator('.cs-table tbody tr', { hasText: claimNumber! })
  await expect(row).toContainText('Homeowners')
  await expect(row).toContainText('⌂ 48 Maple Avenue, Edison')

  // Product pills filter the list.
  await page.getByRole('button', { name: 'Homeowners', exact: true }).click()
  await expect(row).toBeVisible()
  await page.getByRole('button', { name: 'Personal Auto', exact: true }).click()
  await expect(row).toHaveCount(0)
  await page.getByRole('button', { name: 'All products' }).click()

  await row.getByRole('link').click()
  await expect(page.locator('.cs-stats')).toContainText('⌂ 48 Maple Avenue')
  await expect(page.getByText('What was damaged')).toBeVisible()
  await expect(page.getByText('Called · report EFD-TEST-77')).toBeVisible()

  await page.getByRole('tab', { name: 'Risk' }).click()
  await expect(page.getByText('The risk checks are built for car claims.')).toBeVisible()
  // Home evaluation (LOB Phase 4c) waits for the review and verification, as for cars.
  await page.getByRole('tab', { name: 'Evaluation' }).click()
  await expect(page.getByText(/Complete verification before evaluating the loss\./)).toBeVisible()
  await page.getByRole('tab', { name: 'Verification' }).click()
  await expect(page.getByText('What was damaged → coverage')).toBeVisible()
  await expect(page.locator('.cs-table', { hasText: 'Reported fact' })).toContainText('Dwelling')
})

test('the admin sees who handles car and home claims', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Employees' }).click()
  const sam = page.locator('.employees-table tbody tr', { hasText: 'sam@test.com' })
  await expect(sam).toContainText('Property')
  const dana = page.locator('.employees-table tbody tr', { hasText: 'dana@test.com' })
  await expect(dana).toContainText('Auto, Property')
  // Each line has an active senior, so there is no warning.
  await expect(page.locator('.cs-notice-warn')).toHaveCount(0)
})
