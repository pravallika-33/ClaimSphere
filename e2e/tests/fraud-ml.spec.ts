import path from 'node:path'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { test, expect } from '@playwright/test'
import { login } from './utils'

const ORIGINAL = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../sample-documents/CL11/attached/model-y-rear.jpg')

// Perceptual hashing in the app: CL11's photo (Marcus), cropped, shrunk and recompressed into a
// different file, is uploaded to CL09 (Daniel). The Risk tab says it looks like a copy and shows
// the fingerprints. Then the admin's Fraud detection panel. Run on a freshly reset database.
test('a resized, cropped copy of another customer\'s photo is caught, and the admin sees the fraud checks', async ({ page }) => {
  // Make the copy in the browser: crop 25px off each side, scale to 700px wide, JPEG quality 0.6.
  const original = `data:image/jpeg;base64,${readFileSync(ORIGINAL).toString('base64')}`
  await page.goto('/')
  const copy = await page.evaluate(async (src) => {
    const img = new Image()
    img.src = src
    await img.decode()
    const canvas = document.createElement('canvas')
    canvas.width = 700
    canvas.height = Math.round(700 * (img.height - 50) / (img.width - 50))
    canvas.getContext('2d')!.drawImage(img, 25, 25, img.width - 50, img.height - 50, 0, 0, canvas.width, canvas.height)
    return canvas.toDataURL('image/jpeg', 0.6).split(',')[1]
  }, original)

  await login(page, 'Employee', 'dana@test.com', 'Test@123')
  await expect(page).toHaveURL(/\/adjuster/)
  await page.goto('/adjuster/review/9') // CL09 = id 9 in the seed
  await expect(page.getByRole('heading', { name: /CL09/ })).toBeVisible()

  await page.getByRole('tab', { name: 'Verification' }).click()
  await page.getByRole('button', { name: 'Upload', exact: true }).click()
  await page.getByRole('combobox', { name: 'Document type', exact: true }).selectOption({ label: 'Damage Photo' })
  await page.getByLabel(/File \(/).setInputFiles({ name: 'my-rear-damage.jpg', mimeType: 'image/jpeg', buffer: Buffer.from(copy, 'base64') })
  await page.locator('form').getByRole('button', { name: 'Upload', exact: true }).click()
  await expect(page.locator('tr', { hasText: 'my-rear-damage.jpg' })).toBeVisible()

  await page.getByRole('tab', { name: 'Risk' }).click()
  const signal = page.locator('.rs-signal', { hasText: 'looks like a resized or cropped copy of a photo on CL11' })
  await expect(signal).toBeVisible({ timeout: 20000 })
  await expect(signal.locator('.rs-strength')).toHaveText('High')
  await expect(signal.locator('.rs-method')).toHaveText('Photo match')
  await expect(signal).toContainText("another customer's claim")
  await signal.getByRole('button', { name: 'Show the evidence' }).click()
  await expect(signal.locator('.rs-details')).toContainText(/\d+ of 63 points differ/)
  await expect(page.getByText(/What ClaimSphere checks \(21\)/)).toBeVisible()

  // The admin sees what each check works with; the learned model is still learning.
  await page.getByRole('button', { name: 'Sign Out' }).click()
  await login(page, 'Employee', 'taylor@test.com', 'Test@123')
  const panel = page.locator('section', { has: page.getByText('Fraud detection', { exact: true }) })
  await expect(panel).toContainText('Reused photos (perceptual hashing)')
  await expect(panel.locator('li', { hasText: 'Learned from outcomes' })).toContainText('Learning')
  await panel.getByRole('button', { name: 'Retrain now' }).click()
  await expect(panel).toContainText('Not enough closed investigations yet')
})
