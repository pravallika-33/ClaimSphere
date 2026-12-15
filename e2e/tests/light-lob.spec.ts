import { test, expect, Page } from '@playwright/test'
import { login } from './utils'

// Stage 5 (light LOB expansion): the seeded General Liability policy GL01 (Daniel's restaurant, three terms)
// and Workers' Comp policy WC01 (Elena's landscaping business), each with a closed claim (CL18, CL19).
// The admin opens policies and claims read-only, with the money record and status history; the customer
// sees the business, coverages and claim facts, never the reserves.

async function signOutAndLogin(page: Page, portal: 'Customer' | 'Employee', email: string) {
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await expect(page.getByRole('heading', { name: 'Customer Login' })).toBeVisible()
  await page.getByRole('button', { name: 'Close', exact: true }).click()
  await login(page, portal, email, 'Test@123')
}

test('the admin opens a liability policy and its claim, with the money record and status history', async ({ page }) => {
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  await page.getByRole('link', { name: 'Policies' }).click()
  // Stage 8d: products are a dropdown.
  await page.getByRole('combobox', { name: 'Product' }).selectOption({ label: 'General Liability' })
  const row = page.getByTestId('policies-table').locator('tbody tr', { hasText: 'GL01' })
  await expect(row).toContainText('Harbor Point Bistro LLC')
  await expect(row).toContainText('$4,700')
  await row.click()

  await expect(page.getByRole('heading', { name: /GL01/ })).toBeVisible()
  // Stage 6: status, state, New or Renewal per term; a term is picked to see its coverages.
  await expect(page.getByRole('heading', { name: /GL01/ })).toContainText('Active')
  await expect(page.locator('.cs-stats')).toContainText('NJ')
  const terms = page.getByRole('group', { name: 'Terms' })
  await expect(terms.getByRole('button', { name: /Term 3/ })).toContainText('Renewal')
  await expect(terms.getByRole('button', { name: /Term 1/ })).toContainText('New')
  await expect(page.getByRole('table', { name: 'Term 3 coverages' })).toContainText('$2,000,000')
  await expect(page.getByText('The same in all 3 terms.')).toBeVisible()
  await terms.getByRole('button', { name: /Term 1/ }).click()
  await expect(page.getByRole('table', { name: 'Term 1 coverages' })).toContainText('$2,000,000')
  await expect(page.locator('.cs-rail')).toContainText('$13,350')
  const claim = page.getByRole('table', { name: 'Claims on this policy' }).locator('tbody tr', { hasText: 'CL18' })
  await expect(claim).toContainText('$38,600')
  await claim.getByRole('link', { name: 'CL18' }).click()

  await expect(page.getByRole('heading', { name: /CL18/ })).toBeVisible()
  await expect(page.locator('.cs-stats')).toContainText('Maria Lopez')
  await expect(page.getByText('Reyes & Kim LLP')).toBeVisible()
  await expect(page.locator('.crr-pot', { hasText: 'Loss' })).toContainText('$30,000')
  await expect(page.locator('.crr-pot', { hasText: 'ALAE' })).toContainText('$8,600')
  await expect(page.getByRole('table', { name: 'Money record' }).locator('tbody tr')).toHaveCount(9)
  await expect(page.locator('.crr-history li')).toHaveCount(5)
  await expect(page.locator('.crr-history li').last()).toContainText('Closed')

  // Workers' Comp: Medical and wage benefits.
  await page.goto('/admin/policies?q=WC01')
  await page.getByTestId('policies-table').locator('tbody tr', { hasText: 'WC01' }).click()
  await page.getByRole('link', { name: 'CL19' }).click()
  await expect(page.locator('.cs-stats')).toContainText('Luis Ortiz')
  await expect(page.locator('.crr-pot', { hasText: 'Medical' })).toContainText('$6,200')
  await expect(page.locator('.crr-pot', { hasText: 'Indemnity' })).toContainText('$3,780')
})

test('the customer sees the business policy and the claim facts, and the adjuster sees the claim read-only', async ({ page }) => {
  await login(page, 'Customer', 'daniel@test.com', 'Test@123')
  await page.getByRole('button', { name: /My policies/ }).click()
  const card = page.locator('.cd-policy', { hasText: 'GL01' })
  await expect(card).toContainText('Harbor Point Bistro LLC')
  await expect(card.getByRole('button', { name: '+ Add a vehicle' })).toHaveCount(0)
  await card.getByRole('link', { name: /See more details/ }).click()
  await expect(page.getByText('Your business')).toBeVisible()
  await expect(page.getByText('Premium $4,700 this term', { exact: false })).toBeVisible()
  await expect(page.getByText('$1,000,000 each · $2,000,000 aggregate')).toBeVisible()
  await page.getByRole('link', { name: /CL18/ }).click()
  await expect(page.getByText('Maria Lopez claims bodily injury. A lawsuit was filed.')).toBeVisible()
  await expect(page.getByText('ALAE')).toHaveCount(0)

  await signOutAndLogin(page, 'Employee', 'alex@test.com')
  await expect(page).toHaveURL(/\/adjuster$/)
  await page.goto('/adjuster/review/18')
  await expect(page.getByRole('heading', { name: /CL18/ })).toBeVisible()
  await expect(page.getByText("Read-only: Liability and Workers' Comp claims have no review steps in ClaimSphere yet.")).toBeVisible()
  await expect(page.getByRole('tab', { name: 'Evaluation' })).toHaveCount(0)
})
