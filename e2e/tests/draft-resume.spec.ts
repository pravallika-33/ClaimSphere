import { test, expect, Page } from '@playwright/test'
import { login, openClaimForm } from './utils'

// Save and finish later: closing the wizard keeps the draft, the customer finds it again as
// an "Unfinished claim" row after logging out and back in, and Resume restores the answers
// and uploaded file. Uses Elena so it doesn't share a draft with submit-claim.spec.ts.
const EMAIL = 'elena@test.com'
const DESCRIPTION = 'Side-swiped in a parking garage; driver door dented.'
const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')

// Leftovers from an earlier failed run would change what the page shows, so clear them first.
async function discardLeftoverDraft(page: Page) {
  const row = page.getByTestId('unfinished-claim')
  await expect(page.getByRole('button', { name: 'Submit a New Claim' })).toBeVisible()
  if (await row.isVisible()) {
    await row.getByRole('button', { name: 'Discard' }).click()
    await row.getByRole('button', { name: 'Yes, discard' }).click()
    await expect(row).toBeHidden()
  }
}

async function openNewClaimForm(page: Page) {
  await openClaimForm(page)
}

test('a saved claim survives logout and can be resumed and submitted', async ({ page }) => {
  await login(page, 'Customer', EMAIL, 'Test@123')
  await discardLeftoverDraft(page)
  await openNewClaimForm(page)

  await page.locator('.report-claim-policy-option').first().locator('input[type="radio"]').check()
  await page.getByLabel('What caused it?').selectOption({ label: 'Collision with Vehicle or Object' })
  const yesterday = new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString().slice(0, 10)
  await page.getByLabel('Incident Date').fill(yesterday)
  await page.getByLabel('Incident Time').fill('09:15')
  await page.getByLabel('Street Address').fill('45 Oak Ave')
  await page.getByLabel('City').fill('Springfield')
  await page.getByLabel('State').fill('IL')
  await page.getByLabel('ZIP Code').fill('62701')
  await page.getByLabel('My vehicle was damaged').check()
  await expect(page.getByText('Eligible to Continue')).toBeVisible({ timeout: 10000 })
  await page.getByLabel('Description').fill(DESCRIPTION)
  await page.getByLabel('Estimated Loss Amount ($)').fill('2200')

  await page.getByRole('button', { name: 'Add Document' }).click()
  await page.getByLabel(/File \(/).setInputFiles({ name: 'door-estimate.pdf', mimeType: 'application/pdf', buffer: PDF })
  await page.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(page.getByText('door-estimate.pdf')).toBeVisible()

  // Close → Save and finish later.
  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await expect(page.getByText('Leave this claim for now?')).toBeVisible()
  await page.getByRole('button', { name: 'Save and finish later' }).click()
  await expect(page.getByText('Leave this claim for now?')).toBeHidden()

  const dashboardRow = page.getByTestId('unfinished-claim')
  await expect(dashboardRow).toContainText('Collision with Vehicle or Object')

  // A new login still finds it.
  // Signing out lands on /login with the Customer Login window already open.
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await page.getByLabel('Email').fill(EMAIL)
  await page.getByLabel('Password').fill('Test@123')
  await page.getByRole('button', { name: 'Login' }).click()
  await expect(page.getByTestId('unfinished-claim')).toBeVisible()

  // The old My Coverage & Claims address now lands on the Dashboard; resume from there.
  await page.goto('/customer/coverage')
  await expect(page).toHaveURL(/\/customer$/)
  const dashboardRowAgain = page.getByTestId('unfinished-claim')
  await expect(dashboardRowAgain).toBeVisible()
  await dashboardRowAgain.getByRole('button', { name: 'Resume' }).click()

  await expect(page.getByLabel('Description')).toHaveValue(DESCRIPTION)
  await expect(page.getByText('door-estimate.pdf')).toBeVisible()
  await expect(page.getByText('Resume Your Claim?')).toBeHidden()

  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByRole('button', { name: 'Submit Claim' }).click()
  await expect(page.getByText('Claim Submitted Successfully')).toBeVisible()

  // Submitting uses up the draft.
  await page.getByRole('button', { name: 'Back to Dashboard' }).click()
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await expect(page.getByTestId('unfinished-claim')).toBeHidden()
})

test('Discard claim on close deletes the draft', async ({ page }) => {
  await login(page, 'Customer', EMAIL, 'Test@123')
  await discardLeftoverDraft(page)
  await openNewClaimForm(page)

  await page.locator('.report-claim-policy-option').first().locator('input[type="radio"]').check()
  await page.getByLabel('What caused it?').selectOption({ label: 'Theft' })

  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Discard claim' }).click()
  await expect(page.getByText('Discard this claim?')).toBeVisible()
  await page.getByRole('button', { name: 'Yes, discard' }).click()

  await expect(page.getByRole('button', { name: 'Submit a New Claim' })).toBeVisible()
  await expect(page.getByTestId('unfinished-claim')).toBeHidden()
  await page.reload()
  await expect(page.getByRole('button', { name: 'Submit a New Claim' })).toBeVisible()
  await expect(page.getByTestId('unfinished-claim')).toBeHidden()
})
