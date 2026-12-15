import { test, expect } from '@playwright/test'
import { login } from './utils'

// Dashboard and Claims page count claims the same way (shared stages). On a freshly
// seeded database Dana has 6 claims: New 3, Under review 2, Waiting 0, To finish 1
// (CL05, approved), Closed 0.

async function stageCount(page, id: string) {
  return Number(await page.getByTestId(`stage-${id}`).locator('.cs-stat-v').textContent())
}

test('dashboard stages add up and match the Claims page; a stage opens its claims', async ({ page }) => {
  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster$/)
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()

  const counts = {
    new: await stageCount(page, 'new'),
    review: await stageCount(page, 'review'),
    waiting: await stageCount(page, 'waiting'),
    finish: await stageCount(page, 'finish'),
    closed: await stageCount(page, 'closed'),
  }
  // Includes CL15 (under review, police report promised) and CL16 (new, estimate promised).
  expect(counts).toEqual({ new: 4, review: 3, waiting: 0, finish: 1, closed: 0 })
  await expect(page.getByText('Your 8 assigned claims')).toBeVisible()

  // Both charts render; every open claim is a dot.
  await expect(page.getByText('How long have my open claims been waiting?')).toBeVisible()
  await expect(page.locator('.ad-dot')).toHaveCount(8)
  await expect(page.getByText('Open claims over time')).toBeVisible()

  // Needs attention lists the claim to finish.
  await expect(page.locator('.ad-attention-row', { hasText: 'CL05' })).toContainText('To finish: settle')

  // "To finish" opens the Claims page on that filter, with the same counts.
  await page.getByTestId('stage-finish').click()
  await expect(page).toHaveURL(/\/adjuster\/claims\?stage=finish/)
  await expect(page.getByRole('button', { name: 'To finish' })).toHaveClass(/cs-filter-on/)
  await expect(page.getByText('CL05')).toBeVisible()
  await expect(page.getByText('CL09')).toHaveCount(0)

  const stat = (label: string) => page.locator('.cs-stat', { hasText: label }).locator('.cs-stat-v')
  await expect(stat('Open')).toHaveText('8')
  await expect(stat('New')).toHaveText(String(counts.new))
  await expect(stat('Waiting on customer')).toHaveText(String(counts.waiting))
  await expect(stat('To finish')).toHaveText(String(counts.finish))
})
