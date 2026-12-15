import { test, expect } from '@playwright/test'
import { login } from './utils'

// A flagged document is internal; "Request a corrected document" is how the customer finds out.
// CL14 (claim id 14, Alex) is Under review with one customer photo; no other test uses it.

test('flagging a document offers a pre-filled request, and the customer sees what to send', async ({ page }) => {
  await login(page, 'Employee', 'alex@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/14')
  await expect(page.getByRole('heading', { name: /CL14/ })).toBeVisible()
  await page.getByRole('tab', { name: 'Verification' }).click()

  const photoRow = page.locator('.cs-table tr', { hasText: 'ioniq5-hail.jpg' })
  await photoRow.getByRole('button', { name: 'Flag', exact: true }).click()
  await page.getByLabel('What needs attention? (internal)').fill('Photo shows a different car')
  await page.getByRole('button', { name: 'Flag document' }).click()

  await photoRow.getByRole('button', { name: 'Request a corrected document' }).click()
  const message = page.getByLabel('Message to customer')
  await expect(message).toHaveValue(/Please upload a corrected damage photo/)
  await expect(page.getByRole('checkbox', { name: 'Damage Photo' })).toBeChecked()
  await page.getByRole('button', { name: 'Send Request' }).click()
  await expect(page.getByText('More Info Required').first()).toBeVisible()

  // Daniel is told what to send; the adjuster's internal note stays internal.
  await page.context().clearCookies()
  await login(page, 'Customer', 'daniel@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/customer/)
  await page.goto('/customer/claims/14')
  await expect(page.getByText(/Please upload a corrected damage photo/).first()).toBeVisible()
  await expect(page.getByText('Photo shows a different car')).toHaveCount(0)
})
