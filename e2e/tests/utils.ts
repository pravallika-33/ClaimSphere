import { Page, expect } from '@playwright/test'

export async function login(page: Page, portal: 'Customer' | 'Employee', email: string, password: string) {
  await page.goto('/')
  const openButtonName = portal === 'Customer' ? 'Sign In' : 'Employee Access'
  const open = page.getByRole('button', { name: openButtonName })
  // A sign-out a moment earlier may not have finished: sign out properly, then start again.
  const signOut = page.getByRole('button', { name: 'Sign Out' })
  await expect(open.or(signOut).first()).toBeVisible()
  if (await signOut.isVisible()) {
    await signOut.click()
    await page.goto('/')
  }
  // Signing out opens the customer login window a moment later; close it so it can't cover the
  // button we want.
  await page.waitForLoadState('networkidle')
  const close = page.getByRole('button', { name: 'Close', exact: true })
  if (await close.isVisible()) await close.click()
  await open.click()
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Login' }).click()
}

// Opens Report a Claim and chooses the step-by-step form, starting over if a saved claim is
// waiting. The modal first asks "How would you like to report it?" (form or documents).
export async function openClaimForm(page: Page) {
  await page.getByRole('button', { name: 'Submit a New Claim' }).click()
  const startOver = page.getByRole('button', { name: 'Start Over' })
  const formChoice = page.getByRole('button', { name: /Fill in the form myself/ })
  await expect(startOver.or(formChoice)).toBeVisible()
  if (await startOver.isVisible()) await startOver.click()
  await formChoice.click()
  await expect(page.locator('.report-claim-policy-option').first()).toBeVisible()
}
