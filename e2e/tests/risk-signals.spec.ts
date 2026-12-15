import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { test, expect } from '@playwright/test'
import { login } from './utils'

// The hail photo already attached to CL14 (Daniel's claim).
const REUSED_PHOTO = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../sample-documents/CL14/attached/ioniq5-hail.jpg')

// B2: the same photo uploaded to Jordan's CL01 is a High risk signal (the same file is on
// another customer's claim), with a next step and a pre-filled request for the customer.
// Not additive: run on a freshly reset ClaimSphere_Verify database.
test('a photo already used on another claim is a high risk signal with a next step', async ({ page }) => {
  await login(page, 'Employee', 'alex@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/1') // CL01 = id 1 in the seed
  await expect(page.getByRole('heading', { name: /CL01/ })).toBeVisible()
  // Risk signals are on the Risk tab; documents are uploaded on Verification.
  await page.getByRole('tab', { name: 'Risk' }).click()
  const panel = page.locator('section', { has: page.getByText('Risk signals', { exact: true }) })
  await expect(panel.getByText('What ClaimSphere checks (21)')).toBeVisible()

  await page.getByRole('tab', { name: 'Verification' }).click()
  await expect(page.locator('.cs-rail')).not.toContainText('need a look')

  await page.getByRole('button', { name: 'Upload', exact: true }).click()
  await page.getByRole('combobox', { name: 'Document type', exact: true }).selectOption({ label: 'Damage Photo' })
  await page.getByLabel(/File \(/).setInputFiles(REUSED_PHOTO)
  await page.locator('form').getByRole('button', { name: 'Upload', exact: true }).click()
  await expect(page.locator('tr', { hasText: 'ioniq5-hail.jpg' })).toBeVisible()
  await expect(page.locator('.cs-rail')).toContainText('Risk signals: 1 needs a look')

  await page.getByRole('tab', { name: 'Risk' }).click()
  const signal = panel.locator('.rs-signal', { hasText: 'A photo was already used on another claim' })
  await expect(signal).toBeVisible()
  await expect(signal.locator('.rs-strength')).toHaveText('High')
  await expect(signal).toContainText('CL14 · another customer')
  await expect(signal).toContainText('Next step:')

  await signal.getByRole('button', { name: 'Request information' }).click()
  await expect(page.getByRole('textbox').first()).toHaveValue(/send the original photos/)
})
