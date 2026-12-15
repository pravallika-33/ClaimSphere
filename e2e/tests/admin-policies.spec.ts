import { test, expect } from '@playwright/test'
import { login } from './utils'

// The admin issues a policy for someone new; that person signs up and adds it. The VIN lookup
// needs the internet; without it the form asks for year, make and model.

test('admin issues a policy, the holder signs up and adds it', async ({ page }) => {
  test.setTimeout(90000)
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  // Stage 8d: the list comes a page at a time; the server finds the policy.
  await page.getByLabel('Search policies').fill('PA06')
  await expect(page.getByTestId('policies-table')).toContainText('PA06')
  await page.getByRole('link', { name: '+ New policy' }).click()

  await page.getByLabel('First name').fill('Akanksh')
  await page.getByLabel('Last name').fill('Reddy')
  await page.getByLabel('Date of birth').fill('1998-07-12')
  await page.getByLabel('Email').fill('akanksh@test.com')
  // Stage 6: the state it's written in, and a 6-month term (the end date follows).
  await page.getByLabel('State').selectOption('NJ')
  const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
  const now = new Date()
  const start = new Date(now.getFullYear(), now.getMonth() + 1, 1)   // the 1st of next month
  await page.getByLabel('Starts').fill(iso(start))
  await page.getByRole('button', { name: '6 months' }).click()
  await expect(page.getByLabel('Ends')).toHaveValue(iso(new Date(start.getFullYear(), start.getMonth() + 6, 0)))

  // A car already on Jordan's policy is refused.
  await page.getByLabel('VIN (17 characters)').fill('4T1CS24C5RU000001')
  await expect(page.locator('.ap-warn')).toContainText('already insured on PA01')
  // "Use a sample VIN" (development) fills a valid VIN no car has yet; the car fills in from it.
  await page.getByRole('button', { name: 'Use a sample VIN' }).click()
  await expect(page.getByLabel('VIN (17 characters)')).toHaveValue(/^[A-HJ-NPR-Z0-9]{17}$/)
  const decoded = page.locator('.ap-decoded')
  const manualMake = page.getByLabel('Make', { exact: true })
  await expect(decoded.or(manualMake).first()).toBeVisible({ timeout: 15000 })
  if (await manualMake.isVisible()) {
    await page.getByLabel('Year', { exact: true }).fill('2023')
    await manualMake.fill('Toyota')
    await page.getByLabel('Model', { exact: true }).fill('RAV4')
  }
  await page.getByLabel('License plate').fill('NJ-AR2301')
  await page.getByLabel('Approximate value ($)').fill('34000')
  // Issuing emails the holder, so the form shows a summary first.
  await page.getByRole('button', { name: 'Review & issue' }).click()
  await expect(page.locator('.ap-summary')).toContainText('Personal Auto')
  await expect(page.locator('.ap-summary')).toContainText('NJ')
  await page.getByRole('button', { name: 'Issue policy' }).click()

  const issued = page.getByRole('status')
  await expect(issued).toContainText('Policy issued for Akanksh Reddy')
  await expect(issued).toContainText('We emailed the policy number to akanksh@test.com')
  const number = (await page.locator('.ap-issued-num').innerText()).trim()
  expect(number).toMatch(/^PA\d{2,}$/)
  await expect(page.locator('tr', { hasText: number })).toContainText('Waiting for sign-up')
  await expect(page.locator('tr', { hasText: number })).toContainText('Active')

  // Akanksh signs up and adds the policy.
  await page.getByRole('button', { name: 'Sign Out' }).click()
  // Signing out opens the login window; close it to reach Create an account.
  await page.getByRole('button', { name: 'Close' }).click()
  await page.getByRole('button', { name: 'Create an account' }).click()
  const form = page.getByRole('dialog')
  await form.getByLabel('First name').fill('Akanksh')
  await form.getByLabel('Last name').fill('Reddy')
  await form.getByLabel('Email').fill(`akanksh.${Date.now()}@test.com`)
  await form.getByLabel('Date of birth').fill('1998-07-12')
  await form.getByLabel('Gender').selectOption({ label: 'Male' })
  await form.getByLabel(/^Password/).fill('Welcome@123')
  await form.getByLabel('Confirm password').fill('Welcome@123')
  await form.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome, Akanksh' })).toBeVisible()

  await page.locator('.cd-add-policy').getByRole('button', { name: '+ Add a policy' }).click()
  await page.getByLabel('Policy number').fill(number)
  await page.getByLabel('Date of birth').fill('1998-07-12')
  await page.getByRole('button', { name: 'Add policy' }).click()
  await expect(page.getByRole('status')).toContainText(`Policy ${number} added.`)
  await expect(page.locator('.cd-policy', { hasText: number })).toContainText(/20\d\d /)
  await expect(page.getByRole('button', { name: '+ Submit a New Claim' })).toBeEnabled()
})

// Stage 6: one record per person. Alicia (PA06, waiting to sign up) is recognised by her email and date of
// birth; the same email with another date of birth is someone else and is refused.
test('the New policy form recognises an existing policyholder and refuses a mismatched date of birth', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  await page.getByRole('link', { name: '+ New policy' }).click()
  await page.getByLabel('First name').fill('Alicia')
  await page.getByLabel('Last name').fill('Moreno')
  await page.getByLabel('Email').fill('alicia.moreno@policy.test')
  await page.getByLabel('Date of birth').fill('1990-04-12')
  await expect(page.getByRole('status')).toContainText('Alicia Moreno is already a policyholder (PA06)')

  await page.getByLabel('Date of birth').fill('1991-04-12')
  await expect(page.getByRole('alert')).toContainText('This email belongs to Alicia Moreno, born Apr 12, 1990.')
})

// Stage 8d: the server sorts, filters and pages; the page and filters stay in the web address, so Back returns to them.
test('the admin sorts, filters and pages through policies, and Back keeps the place', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  const table = page.getByTestId('policies-table')
  const pager = page.getByRole('navigation', { name: 'Pages' })
  await expect(pager).toContainText(/^1–\d+ of \d+ policies/)
  await expect(pager.getByRole('button', { name: '‹ Previous' })).toBeDisabled()

  // Policy no. descending: the highest Workers' Comp number comes first.
  await page.getByRole('button', { name: /^Policy no\./ }).click()
  await page.getByRole('button', { name: /^Policy no\./ }).click()
  await expect(page).toHaveURL(/dir=desc/)
  await expect(table.locator('tbody tr').first()).toContainText('WC')

  // Products are a dropdown; every row is then that product.
  await page.getByRole('combobox', { name: 'Product' }).selectOption({ label: 'Homeowners' })
  await expect(page).toHaveURL(/product=1/)
  await expect(table.locator('tbody tr').first()).toContainText('Homeowners')
  await expect(table.locator('tbody tr', { hasNotText: 'Homeowners' })).toHaveCount(0)

  // Rows per page.
  await page.getByRole('combobox', { name: 'Rows per page' }).selectOption('50')
  await expect(page).toHaveURL(/size=50/)

  // Open a policy and come back: the same filter and order.
  await table.locator('tbody tr').first().click()
  await expect(page).toHaveURL(/\/admin\/policies\/\d+$/)
  await page.goBack()
  await expect(page).toHaveURL(/product=1/)
  await expect(page.getByRole('combobox', { name: 'Product' })).toHaveValue('1')
  await expect(table.locator('tbody tr').first()).toContainText('Homeowners')
})
