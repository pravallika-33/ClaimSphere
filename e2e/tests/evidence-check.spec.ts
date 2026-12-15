import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { test, expect } from '@playwright/test'
import { login } from './utils'

const ESTIMATE = path.join(
  path.dirname(fileURLToPath(import.meta.url)),
  '../../sample-documents/intake/7-jordan-hail-claim-collision-estimate/camry-front-estimate.pdf',
)

// B1: CL07 (Jordan, reported as hail) gets a repair estimate for a front-left collision. The
// evidence check (layout rules, no AI) says the estimate points to a collision. Dana resolves it
// as "Not resolved" (a note is required), undoes that, then corrects the incident type to
// Collision: the coverage moves and the finding closes as "Claim corrected".
// Not additive: run on a freshly reset ClaimSphere_Verify database.
test('the evidence check flags a hail claim with a collision estimate, and the adjuster resolves it and corrects the type', async ({ page }) => {
  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/7') // CL07 = id 7 in the seed
  await expect(page.getByRole('heading', { name: /CL07/ })).toBeVisible()
  await page.getByRole('button', { name: 'Start review' }).click()

  // The evidence check is on the Risk tab; documents are uploaded on Verification.
  await page.getByRole('tab', { name: 'Risk' }).click()
  const panel = page.locator('section', { has: page.getByText('Evidence check', { exact: true }) })
  // The first check looks the address up (Photon), which can take several seconds.
  await expect(panel.getByText('Not enough to compare yet')).toBeVisible({ timeout: 20000 })

  await page.getByRole('tab', { name: 'Verification' }).click()
  await page.getByRole('button', { name: 'Upload', exact: true }).click()
  await page.getByLabel('Document type').selectOption({ label: 'Repair Estimate' })
  await page.getByLabel(/File \(PDF/).setInputFiles(ESTIMATE)
  await page.locator('form').getByRole('button', { name: 'Upload', exact: true }).click()
  await expect(page.locator('tr', { hasText: 'camry-front-estimate.pdf' })).toBeVisible()
  await expect(page.locator('.cs-rail')).toContainText(/Evidence check: \d to look at/)

  await page.getByRole('tab', { name: 'Risk' }).click()
  const finding = panel.locator('.evc-finding', { hasText: /The estimate points to a collision/ })
  await expect(finding).toBeVisible()

  // What each source says: the estimate's type of loss doesn't fit.
  await panel.getByRole('button', { name: 'Show what each source says' }).click()
  await expect(panel.locator('tr', { hasText: 'What happened' })).toContainText('Collision - fixed object')

  // Resolve as "Not resolved": a note is required. Then undo.
  await finding.getByRole('button', { name: 'Mark explained' }).click()
  await finding.getByRole('radio', { name: /Not resolved/ }).click()
  const save = finding.getByRole('button', { name: 'Save' })
  await expect(save).toBeDisabled()
  await finding.getByLabel(/What doesn.t hold up/).fill('Jordan says hail, but there was no storm and the shop says pole.')
  await save.click()
  await expect(finding.locator('.evc-outcome')).toHaveText('Not resolved')
  await finding.getByRole('button', { name: 'Undo' }).click()
  await expect(finding.getByRole('button', { name: 'Mark explained' })).toBeVisible()

  // Correct the incident type to Collision: what backs it, the coverage change, a reason.
  await finding.getByRole('button', { name: 'Correct the incident type' }).click()
  const correction = page.locator('.itc')
  await expect(correction.locator('#itc-type')).toHaveValue('0')
  await expect(correction).toContainText('Repair estimate: Collision - fixed object')
  await expect(correction).toContainText('Collision, $500 deductible')
  await correction.getByLabel(/Why\?/).fill('Called Jordan: it was a pole while parking; hail was picked by mistake.')
  await correction.getByRole('button', { name: /Correct to Collision/ }).click()

  await expect(panel.locator('.evc-finding', { hasText: 'Claim corrected' })).toBeVisible()
  // Still open, rightly: the estimate's date of loss (6 Oct) isn't the claim's (11 Sep).
  await expect(panel.locator('.evc-finding', { hasText: 'gives a different date' })).toBeVisible()
  await page.getByRole('tab', { name: 'Verification' }).click()
  await expect(page.locator('.cs-rail')).toContainText('Evidence check: 1 to look at')
})
