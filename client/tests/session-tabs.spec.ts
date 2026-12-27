import { expect, test } from '@playwright/test'

test('two tabs whose access token expires together stay signed in', async ({ page, context }) => {
  test.setTimeout(90_000)
  await page.goto('/register')
  await page.getByLabel('First Name').fill('Tabs')
  await page.getByLabel('Last Name').fill('Seeker')
  await page.getByLabel('Email').fill(`tabs-${Date.now()}-${Math.floor(Math.random() * 100000)}@example.com`)
  await page.getByLabel('Password').fill('Password123!')
  await page.getByRole('button', { name: 'Register' }).click()
  await expect(page).toHaveURL(/\/jobs$/)

  const secondTab = await context.newPage()
  const tabs = [page, secondTab]
  await Promise.all(tabs.map((tab) => tab.goto('/applications')))

  for (let round = 0; round < 5; round += 1) {
    for (const tab of tabs) {
      await expect(tab.getByRole('heading', { name: 'My applications' })).toBeVisible()
      await tab.waitForLoadState('networkidle')
    }
    const refreshes: number[] = []
    const record = (response: import('@playwright/test').Response) => {
      if (response.url().endsWith('/api/auth/refresh') && response.request().method() === 'POST') refreshes.push(response.status())
    }
    context.on('response', record)
    await context.clearCookies({ name: 'pursuit_token' })
    await Promise.all(tabs.map((tab) => tab.reload()))
    for (const tab of tabs) await expect(tab.getByRole('heading', { name: 'My applications' })).toBeVisible()
    context.off('response', record)

    expect(refreshes.length).toBeGreaterThan(0)
    expect(refreshes.every((status) => status === 200)).toBe(true)
  }
})
