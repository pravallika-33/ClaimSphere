import { test, expect, type Page } from '@playwright/test'
import { login } from './utils'

// C1 and C2: someone creates an account without a policy, adds their policy (PA06, held by
// Alicia Moreno, born Apr 12, 1990, seeded without a login), then adds cars. A car that passes
// every check is added at once; one on another policy goes to a senior adjuster (Alex).
// The VIN lookup needs the internet; without it the form asks for year, make and model.

async function enterVin(page: Page, vin: string, year: string, make: string, model: string) {
  await page.getByLabel('VIN (17 characters)').fill(vin)
  const decoded = page.locator('.pm-decoded')
  const manualMake = page.getByLabel('Make', { exact: true })
  await expect(decoded.or(manualMake).first()).toBeVisible({ timeout: 15000 })
  if (await manualMake.isVisible()) {
    await page.getByLabel('Year', { exact: true }).fill(year)
    await manualMake.fill(make)
    await page.getByLabel('Model', { exact: true }).fill(model)
  }
}

test('sign up, add a policy, add cars; a senior adjuster decides the one that needs it', async ({ page }) => {
  test.setTimeout(90000)
  const email = `alicia.${Date.now()}@test.com`

  await page.goto('/')
  await page.getByRole('button', { name: 'Create an account' }).click()
  const form = page.getByRole('dialog')
  await form.getByLabel('First name').fill('Alicia')
  await form.getByLabel('Last name').fill('Moreno')
  await form.getByLabel('Email').fill(email)
  await form.getByLabel('Date of birth').fill('1990-04-12')
  await form.getByLabel('Gender').selectOption({ label: 'Female' })
  await form.getByLabel(/^Password/).fill('Welcome@123')
  await form.getByLabel('Confirm password').fill('Welcome@123')
  await form.getByRole('button', { name: 'Create account' }).click()

  // Signed in straight away, with no policy yet: reporting a claim waits for one.
  await expect(page.getByRole('heading', { name: 'Welcome, Alicia' })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Account created.')
  await expect(page.getByRole('button', { name: '+ Submit a New Claim' })).toBeDisabled()

  // A wrong date of birth isn't matched; the right one adds the policy and its car.
  await page.locator('.cd-add-policy').getByRole('button', { name: '+ Add a policy' }).click()
  await page.getByLabel('Policy number').fill('PA06')
  await page.getByLabel('Date of birth').fill('1990-04-13')
  await page.getByRole('button', { name: 'Add policy' }).click()
  await expect(page.getByRole('dialog')).toContainText("We couldn't match that policy number")
  await page.getByLabel('Date of birth').fill('1990-04-12')
  await page.getByRole('button', { name: 'Add policy' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.getByRole('status')).toContainText('Policy PA06 added.')
  const policy = page.locator('.cd-policy', { hasText: 'PA06' })
  await expect(policy).toContainText('2021 Honda Accord')
  await expect(page.getByRole('button', { name: '+ Submit a New Claim' })).toBeEnabled()

  // A new car that passes every check is added.
  await policy.getByRole('button', { name: '+ Add a vehicle' }).click()
  await enterVin(page, '2T3RWRFV3PW000321', '2023', 'Toyota', 'RAV4')
  await page.getByLabel('License plate').fill('NJ-RV2309')
  await page.getByLabel('Approximate value ($)').fill('34000')
  await page.getByRole('button', { name: 'Add vehicle' }).click()
  await expect(page.getByRole('dialog', { name: '✓ Vehicle added' })).toBeVisible()
  await page.getByRole('button', { name: 'Done' }).click()
  await expect(policy).toContainText('2023 Toyota RAV4')

  // Noah Patel's Escape is still on PA07, so a senior adjuster looks at it first.
  await policy.getByRole('button', { name: '+ Add a vehicle' }).click()
  await enterVin(page, '1FMCU9J93NU000456', '2022', 'Ford', 'Escape')
  await page.getByLabel('License plate').fill('NJ-FE9999')
  await page.getByLabel('Approximate value ($)').fill('26000')
  await page.getByRole('button', { name: 'Add vehicle' }).click()
  await expect(page.getByRole('dialog', { name: 'Your request is being checked' })).toContainText('PA07')
  await page.getByRole('button', { name: 'Done' }).click()
  await expect(policy).toContainText('being checked')

  // Alex (senior) declines it with a reason; Alicia sees the reason.
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await login(page, 'Employee', 'alex@test.com', 'Test@123')
  const panel = page.getByTestId('vehicle-requests')
  const request = panel.locator('li', { hasText: 'PA06' }).first()
  await expect(request).toContainText('Not insured by anyone else')
  await request.getByRole('button', { name: 'Decline…' }).click()
  await request.getByRole('textbox').fill('This car is insured on another policy. Send us the bill of sale.')
  await request.getByRole('button', { name: 'Decline', exact: true }).click()
  await expect(panel).toHaveCount(0)

  await page.getByRole('button', { name: 'Sign Out' }).click()
  await login(page, 'Customer', email, 'Welcome@123')
  await page.getByRole('button', { name: /My policies/ }).click()
  await expect(page.locator('.cd-policy', { hasText: 'PA06' })).toContainText('not added. This car is insured on another policy.')

  // The same news is in her Messages, with the unread count on the bell.
  await expect(page.getByRole('link', { name: /Messages, \d+ unread/ })).toBeVisible()
  await page.getByRole('link', { name: /Messages, \d+ unread/ }).click()
  const list = page.getByRole('list', { name: 'Messages' })
  await expect(list).toContainText('Welcome to ClaimSphere')
  await expect(list).toContainText('is on PA06')
  await list.getByRole('button', { name: /We couldn't add the 2022 Ford Escape/ }).click()
  await expect(page.locator('.msgs-reader')).toContainText('Why: This car is insured on another policy. Send us the bill of sale.')
  await page.getByRole('button', { name: 'Mark all as read' }).click()
  await expect(page.getByRole('link', { name: /unread/ })).toHaveCount(0)
})

// Stage 6: sign-up saves the customer record and the login together or not at all. A password the login rules
// refuse (no capital letter) leaves nothing behind, so the same email works straight away with a good one.
test('a refused sign-up leaves nothing behind and the same email can sign up again', async ({ page }) => {
  const email = `retry.${Date.now()}@test.com`
  await page.goto('/')
  await page.getByRole('button', { name: 'Create an account' }).click()
  const form = page.getByRole('dialog')
  await form.getByLabel('First name').fill('Rita')
  await form.getByLabel('Last name').fill('Lopez')
  await form.getByLabel('Email').fill(email)
  await form.getByLabel('Date of birth').fill('1992-02-02')
  await form.getByLabel('Gender').selectOption({ label: 'Female' })
  await form.getByLabel(/^Password/).fill('welcome@123')
  await form.getByLabel('Confirm password').fill('welcome@123')
  await form.getByRole('button', { name: 'Create account' }).click()
  await expect(form).toContainText(/uppercase/i)

  await form.getByLabel(/^Password/).fill('Welcome@123')
  await form.getByLabel('Confirm password').fill('Welcome@123')
  await form.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome, Rita' })).toBeVisible()
})
