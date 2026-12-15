import { test, expect } from '@playwright/test'
import { login, openClaimForm } from './utils'

// Report a Claim: each address field explains what's wrong once the customer leaves it,
// and a date outside the policy period shows a red notice. Uses Daniel so it doesn't share
// a draft with the other claim tests; the draft is discarded at the end.

test('address fields show what is wrong, and clear once fixed', async ({ page }) => {
  await login(page, 'Customer', 'daniel@test.com', 'Test@123')
  await openClaimForm(page)
  await page.locator('.report-claim-policy-option').first().locator('input[type="radio"]').check()

  const zip = page.getByLabel('ZIP Code')
  await zip.fill('123')
  await zip.blur()
  await expect(page.getByText('ZIP code must be 5 digits')).toBeVisible()
  await expect(zip).toHaveAttribute('aria-invalid', 'true')
  await zip.fill('62704')
  await expect(page.getByText('ZIP code must be 5 digits')).toHaveCount(0)

  const state = page.getByLabel('State')
  await state.fill('Ill')
  await state.blur()
  await expect(page.getByText('Use the 2-letter state code, e.g. IL')).toBeVisible()
  await state.fill('Illinois')
  await state.blur()
  // A full state name is turned into its code.
  await expect(state).toHaveValue('IL')
  await expect(page.getByText('Use the 2-letter state code, e.g. IL')).toHaveCount(0)

  const street = page.getByLabel('Street Address')
  await street.fill('1234')
  await street.blur()
  await expect(page.getByText('Enter a street address, e.g. 123 Main St')).toBeVisible()

  const city = page.getByLabel('City')
  await city.focus()
  await city.blur()
  await expect(page.getByText('Enter a city')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Continue' })).toBeDisabled()

  // A date before the policy started (PA05 begins Apr 1, 2026) shows the red notice.
  await page.getByLabel('Incident Date').fill('2026-01-15')
  await expect(page.locator('.report-claim-block-notice')).toContainText('policy was not active')

  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Discard claim' }).click()
  await page.getByRole('button', { name: 'Yes, discard' }).click()
})
