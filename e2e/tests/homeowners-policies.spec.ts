import { test, expect } from '@playwright/test'
import { login } from './utils'

// LOB Phase 4a: the admin issues a Homeowners policy (the home and its six coverages), and a customer
// sees their home policy (Jordan's seeded PH01).

test('admin issues a homeowners policy with its home and coverages', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  await page.getByLabel('Search policies').fill('PH01')
  await expect(page.getByTestId('policies-table')).toContainText('PH01')
  await page.getByRole('link', { name: '+ New policy' }).click()

  await page.getByRole('button', { name: /^Homeowners/ }).click()
  await expect(page.getByText('The home', { exact: true })).toBeVisible()
  await expect(page.getByLabel('VIN (17 characters)')).toHaveCount(0)

  await page.getByLabel('First name').fill('Grace')
  await page.getByLabel('Last name').fill('Okafor')
  await page.getByLabel('Date of birth').fill('1985-03-09')
  await page.getByLabel('Email').fill('grace.okafor@test.com')
  await page.getByLabel('Street address').fill('17 Willow Court')
  await page.getByLabel('City').fill('Metuchen')
  await page.getByLabel('State').fill('nj')
  await page.getByLabel('ZIP').fill('08840')
  await page.getByLabel('Year built').fill('2004')
  await page.getByLabel('Square feet').fill('1850')
  await page.getByLabel('Rebuild cost ($)').fill('300000')
  await page.getByLabel('Roof replaced (year)').fill('2016')
  await page.getByLabel('Company name').fill('Garden State Home Loans')
  await page.getByLabel('Loan number').fill('GS-4410298')

  // A rented-out home belongs on Dwelling Fire.
  await page.getByLabel('Who lives there').selectOption({ label: 'Rented out to tenants' })
  await expect(page.locator('.ap-warn')).toContainText('needs a Dwelling Fire policy')
  await page.getByLabel('Who lives there').selectOption({ label: 'The owner lives there' })

  // Changing Dwelling suggests Other Structures (10%).
  const dwelling = page.locator('.ap-cov', { hasText: 'Dwelling' })
  await dwelling.getByLabel('Limit ($)').fill('300000')
  await expect(page.locator('.ap-cov', { hasText: 'Other Structures' }).getByLabel('Limit ($)')).toHaveValue('30000')
  await page.locator('.ap-cov', { hasText: 'Personal Property' }).getByLabel('Belongings paid at').selectOption({ label: 'Actual cash value' })

  await page.getByRole('button', { name: 'Review & issue' }).click()
  const summary = page.locator('.ap-summary')
  await expect(summary).toContainText('17 Willow Court, Metuchen, NJ 08840')
  await expect(summary).toContainText('Actual cash value')
  await page.getByRole('button', { name: 'Issue policy' }).click()

  const issued = page.getByRole('status')
  await expect(issued).toContainText('Policy issued for Grace Okafor')
  const number = (await page.locator('.ap-issued-num').innerText()).trim()
  expect(number).toMatch(/^PH\d{2,}$/)
  const row = page.locator('tr', { hasText: number })
  await expect(row).toContainText('Homeowners')
  await expect(row).toContainText('17 Willow Court, Metuchen, NJ 08840')
})

test("a customer sees their home and its coverages on the policy page", async ({ page }) => {
  await login(page, 'Customer', 'jordan@test.com', 'Test@123')
  await page.getByRole('button', { name: /My policies/ }).click()
  const card = page.locator('.cd-policy', { hasText: 'PH01' })
  await expect(card).toContainText('48 Maple Avenue, Edison, NJ 08817')
  await card.getByRole('link', { name: 'See more details →' }).click()

  await expect(page.getByText('Homeowners Insurance', { exact: false })).toBeVisible()
  await expect(page.getByText('Your home', { exact: true })).toBeVisible()
  await expect(page.getByText('Garden State Home Loans')).toBeVisible()
  for (const coverage of ['Dwelling', 'Other Structures', 'Personal Property', 'Loss of Use', 'Personal Liability', 'Medical Payments']) {
    await expect(page.getByText(coverage, { exact: true })).toBeVisible()
  }
  await expect(page.getByText('For up to 24 months.', { exact: false })).toBeVisible()
})
