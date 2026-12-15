import { test, expect } from '@playwright/test'
import { login } from './utils'

// Seeded accounts (PROJECT_GUIDE.md): <firstname>@test.com / Test@123 for every role.
test.describe('Login', () => {
  test('customer logs in and lands on the customer dashboard', async ({ page }) => {
    await login(page, 'Customer', 'jordan@test.com', 'Test@123')
    await expect(page).toHaveURL(/\/customer$/)
    await expect(page.getByText('My claims at a glance')).toBeVisible()
  })

  test('adjuster logs in and lands on the adjuster dashboard', async ({ page }) => {
    await login(page, 'Employee', 'alex@test.com', 'Test@123')
    await expect(page).toHaveURL(/\/adjuster$/)
    await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()
  })

  test('admin logs in and lands on the admin dashboard', async ({ page }) => {
    await login(page, 'Employee', 'taylor@test.com', 'Test@123')
    await expect(page).toHaveURL(/\/admin$/)
    await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()
  })

  test('wrong password stays on the landing page with an error', async ({ page }) => {
    await login(page, 'Customer', 'jordan@test.com', 'WrongPassword123')
    await expect(page).toHaveURL('/')
    await expect(page.getByText('Invalid email or password.')).toBeVisible()
  })

  test('a server that is down is reported as such, not as a wrong password', async ({ page }) => {
    // What the dev proxy answers when the API isn't running.
    await page.route('**/api/auth/login', (route) => route.fulfill({ status: 502, body: '' }))
    await login(page, 'Employee', 'alex@test.com', 'Test@123')
    await expect(page.getByText("ClaimSphere can't reach the server right now. Please try again in a moment.")).toBeVisible()
    await expect(page.getByText('Invalid email or password.')).toHaveCount(0)
  })

  // Faked answers, so no seeded account really gets locked (docs/PRODUCTION-SECURITY-PLAN.md).
  test('a locked account is told so, and how to get out', async ({ page }) => {
    const message = 'Too many sign-in attempts. Please wait 15 minutes, or reset your password.'
    await page.route('**/api/auth/login', (route) =>
      route.fulfill({ status: 423, contentType: 'application/json', body: JSON.stringify({ message }) }))
    await login(page, 'Customer', 'jordan@test.com', 'Test@123')
    await expect(page.getByText(message)).toBeVisible()
    await expect(page.getByText('Invalid email or password.')).toHaveCount(0)
  })

  test('too many attempts from one computer asks to wait', async ({ page }) => {
    const message = 'Too many attempts. Please wait a minute and try again.'
    await page.route('**/api/auth/login', (route) =>
      route.fulfill({ status: 429, contentType: 'application/json', body: JSON.stringify({ message }) }))
    await login(page, 'Employee', 'alex@test.com', 'Test@123')
    await expect(page.getByText(message)).toBeVisible()
  })
})
