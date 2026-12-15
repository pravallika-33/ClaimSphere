import { test, expect } from '@playwright/test'
import { login } from './utils'

// The customer Dashboard (My Coverage & Claims merged in). On a freshly seeded database
// Priya has 5 open claims: CL03 and CL12 in review, CL04 waiting on her
// (2 documents requested), CL08 and CL16 submitted; and one policy, PA02.

test('dashboard: glance bars filter My claims; policies and tracker expand', async ({ page }) => {
  await login(page, 'Customer', 'priya@test.com', 'Test@123')
  await expect(page.getByRole('heading', { name: 'Welcome back, Priya' })).toBeVisible()

  // Needs your action links to the claim waiting on her.
  const action = page.locator('.cd-action', { hasText: 'CL04' })
  await expect(action).toContainText('Police Report')
  await expect(action.getByRole('link', { name: 'Upload' })).toHaveAttribute('href', '/customer/claims/4')

  // Glance: clicking "In review" opens My claims filtered to those two claims.
  await page.locator('.cd-bar', { hasText: 'In review' }).click()
  const claims = page.getByTestId('my-claims-panel')
  await expect(claims.locator('.cd-item')).toHaveCount(2)
  await expect(claims.locator('.cd-item', { hasText: 'CL03' })).toBeVisible()
  await expect(claims.locator('.cd-item', { hasText: 'CL12' })).toBeVisible()
  await claims.getByRole('button', { name: 'clear' }).click()
  await expect(claims.locator('.cd-item')).toHaveCount(5)

  // Search narrows the list.
  await claims.getByLabel('Search claims').fill('CL08')
  await expect(claims.locator('.cd-item')).toHaveCount(1)

  // My policies expands to PA02 and links to its page.
  await page.getByRole('button', { name: /My policies/ }).click()
  await expect(page.locator('.cd-policy', { hasText: 'PA02' })).toContainText('2023 Nissan Altima')

  // Track a claim shows nothing until a claim is chosen.
  await page.getByRole('button', { name: /Track a claim/ }).click()
  await expect(page.locator('.cd-tracked')).toHaveCount(0)
  await page.getByLabel('Choose a claim').selectOption({ label: 'CL04 · Hit-and-Run Collision (needs you)' })
  const tracked = page.locator('.cd-tracked')
  await expect(tracked).toContainText('Waiting on you')
  await expect(tracked).toContainText('Upload the documents your adjuster asked for')
  await expect(tracked.locator('.claim-timeline-step-done')).toHaveCount(2)

  await page.locator('.cd-policy', { hasText: 'PA02' }).getByRole('link', { name: /See more details/ }).click()
  await expect(page).toHaveURL(/\/customer\/policies\/2$/)
  await expect(page.getByRole('link', { name: /Back to Dashboard/ })).toBeVisible()
})
