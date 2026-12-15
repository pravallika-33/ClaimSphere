import { test, expect } from '@playwright/test'
import { login } from './utils'

// B2b: CL13 (Alex, Under review) shows its risk level with reasons. Alex refers it for
// investigation: the Claims list tags it, approval is blocked on the Decision tab, and closing the
// investigation as Cleared lifts the block. Not additive: run on a freshly reset ClaimSphere_Verify database.
test('a claim referred for investigation is tagged and blocks approval until cleared', async ({ page }) => {
  await login(page, 'Employee', 'alex@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/13') // CL13 = id 13 in the seed
  await expect(page.getByRole('heading', { name: /CL13/ })).toBeVisible()

  // The risk pill opens the Risk tab, with the reasons.
  const pill = page.getByRole('button', { name: /risk · \d+ points?/ })
  await expect(pill).toBeVisible()
  await pill.click()
  await expect(page.getByText(/High signal \+3, Medium \+2/)).toBeVisible()

  // Refer for investigation (a reason is required).
  await page.getByRole('button', { name: 'Refer for investigation' }).click()
  const refer = page.locator('.rl-form')
  await expect(refer.getByRole('button', { name: 'Refer for investigation' })).toBeDisabled()
  await refer.getByLabel(/Why\?/).fill('Highway crash with an estimate near the car value; checking the tow yard.')
  await refer.getByRole('button', { name: 'Refer for investigation' }).click()
  await expect(page.locator('.rl-banner')).toContainText('Under investigation since')
  await expect(page.locator('.rl-banner')).toContainText('checking the tow yard')

  // Approval is blocked on the Decision tab.
  await page.getByRole('tab', { name: 'Decision' }).click()
  await expect(page.getByRole('radio', { name: /Full approval/ })).toBeDisabled()
  await expect(page.getByText('Under investigation: close the investigation first.').first()).toBeVisible()

  // The Claims list tags it.
  await page.goto('/adjuster/claims')
  await expect(page.locator('tr', { hasText: 'CL13' })).toContainText('Under investigation')

  // Close it as Cleared: the block is gone.
  await page.goto('/adjuster/review/13')
  await expect(page.getByText('Under investigation.')).toBeVisible()
  await page.getByRole('button', { name: 'Open the Risk tab' }).click()
  await page.getByRole('button', { name: 'Close the investigation' }).click()
  await page.getByRole('radio', { name: /Cleared/ }).click()
  await page.getByLabel(/What did the investigation find/).fill('Tow yard confirmed the crash date and damage; nothing suspicious.')
  await page.getByRole('button', { name: 'Close investigation' }).click()
  await expect(page.locator('.rl-banner')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Refer for investigation' })).toBeVisible()
})
