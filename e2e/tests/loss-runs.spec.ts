import { test, expect } from '@playwright/test'
import { login } from './utils'

// Stage 7: the admin's loss runs. GL01 (Daniel's restaurant, three terms) has CL18, a slip-and-fall lawsuit:
// reported Mar 16, 2025, $4,100 of defence paid by Dec 31, 2025, settled for $30,000 + $8,600 defence and closed
// on Feb 6, 2026. The same claim is valued differently as of each date. Summary first: the latest term starts
// open, an older term and each claim open on a click.

test('the admin opens a policy loss run, values it as of an earlier date and downloads the CSV', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  await page.getByLabel('Search policies').fill('GL01')
  await page.getByTestId('policies-table').locator('tbody tr', { hasText: 'GL01' }).click()
  await page.getByRole('link', { name: 'Loss run', exact: true }).click()

  const sheet = page.getByRole('article', { name: 'Loss run' })
  await expect(sheet).toContainText('Daniel Kim · Harbor Point Bistro LLC')
  await expect(sheet).toContainText('Loss & defence ratio')
  const terms = sheet.getByRole('table', { name: 'GL01 terms' })
  await expect(terms.getByRole('button', { name: 'Term 3' })).toHaveAttribute('aria-expanded', 'true')
  await expect(sheet.getByRole('table', { name: 'GL01 term 2 claims' })).toHaveCount(0)

  // Term 2, then CL18: settled and closed.
  await terms.getByRole('button', { name: 'Term 2' }).click()
  const claims = sheet.getByRole('table', { name: 'GL01 term 2 claims' })
  const today = claims.locator('tbody tr', { hasText: 'CL18' })
  await expect(today).toContainText('Closed')
  await expect(today).toContainText('$38,600')
  await today.getByRole('button', { name: 'CL18' }).click()
  const details = today.locator('xpath=following-sibling::tr[1]')
  await expect(details).toContainText('Paid to claimant$30,000')
  await expect(details).toContainText('Paid for defence$8,600')

  // As of Dec 31, 2025: still under review, defence partly paid, the rest set aside; term 3 hadn't started.
  await page.getByLabel('Valuation date ("as of")').fill('2025-12-31')
  await expect(today).toContainText('Under Review')
  await expect(today).toContainText('$45,000')
  await expect(details).toContainText('Paid for defence$4,100')
  await expect(details).toContainText('Still to pay$40,900')
  await expect(terms.getByRole('button', { name: 'Term 3' })).toHaveCount(0)

  const download = page.waitForEvent('download')
  await page.getByRole('link', { name: 'Download CSV' }).click()
  expect((await download).suggestedFilename()).toBe('loss-run_GL01_2025-12-31.csv')
})

test('the admin searches for a policy or a customer', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Loss runs' }).click()

  // A policy by its business name.
  await page.getByRole('combobox', { name: 'Policy' }).fill('bistro')
  await page.getByRole('option', { name: /GL01 · Daniel Kim · Harbor Point Bistro LLC/ }).click()
  await expect(page.getByRole('article', { name: 'Loss run' })).toContainText('Loss & defence ratio')

  // A customer by name: every policy they hold.
  await page.getByRole('button', { name: 'A customer' }).click()
  await page.getByRole('combobox', { name: 'Customer' }).fill('jordan')
  await page.getByRole('option', { name: /Jordan Rivera/ }).click()
  const sheet = page.getByRole('article', { name: 'Loss run' })
  await expect(sheet.getByRole('heading', { name: /PA01/ })).toBeVisible()
  await expect(sheet.getByRole('heading', { name: /PH01/ })).toBeVisible()
  await expect(sheet).toContainText('Earned premium')
  await expect(page.getByRole('combobox', { name: 'Customer' })).toHaveValue('Jordan Rivera')
})
