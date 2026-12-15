import { test, expect, Page } from '@playwright/test'
import { login } from './utils'

// Inactivity sign-out (60 minutes, warning for the last 2). The browser clock is faked so
// the test can jump ahead instead of waiting an hour.

const MINUTE = 60 * 1000

async function idle(page: Page, minutes: number) {
  await page.clock.fastForward(minutes * MINUTE)
  // Let the once-a-second check run on the new time.
  await page.clock.runFor(2000)
}

test('customer: warning at 58 minutes, Stay signed in keeps the session, 60 idle minutes signs out', async ({ page }) => {
  await page.clock.install()
  await login(page, 'Customer', 'jordan@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()

  await idle(page, 58)
  const dialog = page.getByRole('alertdialog', { name: 'Still there?' })
  await expect(dialog).toBeVisible()
  await expect(dialog).toContainText('Your unfinished claim, if any, is saved.')

  await dialog.getByRole('button', { name: 'Stay signed in' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()

  await idle(page, 61)
  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await expect(page.getByText('You were signed out after 60 minutes of inactivity.')).toBeVisible()
})

test('adjuster: after 60 idle minutes the Employee login opens', async ({ page }) => {
  await page.clock.install()
  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()

  await idle(page, 61)
  await expect(page.getByRole('heading', { name: 'Employee Login' })).toBeVisible()
  await expect(page.getByText('You were signed out after 60 minutes of inactivity.')).toBeVisible()
})

test('an expired session shows a clear message instead of "Request failed"', async ({ page }) => {
  await login(page, 'Customer', 'jordan@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()

  // The server session is gone (e.g. expired elsewhere); the next API call finds out.
  await page.context().clearCookies()
  await page.getByRole('link', { name: 'Profile' }).first().click()

  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await expect(page.getByText('Your session has expired. Please sign in again.')).toBeVisible()
  await expect(page.getByText('Request failed')).toHaveCount(0)
})
