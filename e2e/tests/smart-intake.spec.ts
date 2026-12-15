import { test, expect } from '@playwright/test'
import { login } from './utils'

// Reporting a claim from documents, without calling the AI: a customer who has none of the
// documents is told to upload at least one, and can switch to the step-by-step form, which
// leaves no unfinished claim behind.
test('documents path: with nothing to upload, the customer is sent to the form', async ({ page }) => {
  await login(page, 'Customer', 'priya@test.com', 'Test@123')
  await page.getByRole('button', { name: 'Submit a New Claim' }).click()
  const startOver = page.getByRole('button', { name: 'Start Over' })
  const documentsChoice = page.getByRole('button', { name: /Upload my documents/ })
  await expect(startOver.or(documentsChoice)).toBeVisible()
  if (await startOver.isVisible()) await startOver.click()
  await documentsChoice.click()

  await expect(page.getByText('Upload your documents')).toBeVisible()
  const row = (title: string) => page.locator('.si-doc').filter({ hasText: title })
  await row('Repair estimate').getByRole('button', { name: "I don't have it yet" }).click()
  await row('Damage photos').getByRole('button', { name: "I can't take them now" }).click()
  await row('Police report').getByRole('button', { name: 'No report was made' }).click()

  await expect(page.getByText('Upload at least one document so we have something to read.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Check the details' })).toBeDisabled()
  await expect(row('Repair estimate').getByText("Your claim can't be decided until the estimate arrives.")).toBeVisible()

  await page.getByRole('button', { name: 'fill in the form yourself' }).click()
  await expect(page.locator('.report-claim-policy-option').first()).toBeVisible()

  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await expect(page.getByRole('heading', { name: /Welcome back/ })).toBeVisible()
  await expect(page.getByTestId('unfinished-claim')).toBeHidden()
})
