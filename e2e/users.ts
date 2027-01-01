import { execFileSync } from 'node:child_process'
import { expect, type Browser, type Page } from '@playwright/test'

export const SHOP = 'http://localhost:7420'
export const NATS_MANAGER = 'http://localhost:7410'

export type User = 'carla' | 'wes' | 'maya' | 'pat'

/** The generated password, from DEMO_USER_PASSWORD or else from the AppHost's Aspire secrets. */
const password =
  process.env.DEMO_USER_PASSWORD ??
  (JSON.parse(
    execFileSync('aspire', ['secret', 'list', '--format', 'json', '--non-interactive'], { cwd: '..', encoding: 'utf8' }),
  ) as Record<string, string>)['Parameters:demo-user-password']

async function submitLogin(page: Page, user: User) {
  await page.waitForURL(/localhost:7400/)
  await page.locator('input[name=Email]').fill(`${user}@shop.example`)
  await page.locator('input[name=Password]').fill(password)
  await page.locator('form:has(input[name=Password]) button[type=submit]').click()
}

/** Each user gets an isolated browser session. */
export async function openShop(browser: Browser, user: User): Promise<Page> {
  const page = await (await browser.newContext()).newPage()
  await page.goto(SHOP)
  await page.getByRole('button', { name: /sign in/i }).click()
  await submitLogin(page, user)
  await page.waitForURL(url => url.origin === SHOP && !url.pathname.startsWith('/auth'))
  return page
}

export async function openNatsManager(browser: Browser, user: User): Promise<Page> {
  const page = await (await browser.newContext()).newPage()
  await page.goto(`${NATS_MANAGER}/login`)
  await page.getByRole('button', { name: 'Sign in with OpenID Connect' }).click()
  await submitLogin(page, user)
  await page.waitForURL(url => url.origin === NATS_MANAGER && url.pathname !== '/login')
  return page
}

/** Orders through the shop UI and returns the order id. */
export async function placeOrder(page: Page, product: string, quantity: number): Promise<string> {
  await page.goto(`${SHOP}/shop`)
  await page.getByLabel(`${product}, quantity`).fill(String(quantity))
  await page.getByRole('link', { name: /check ?out|address|continue/i }).first().click()
  await page.getByLabel('Recipient').fill('Carla Customer')
  await page.getByLabel('Street').fill('Keizersgracht 1')
  await page.getByLabel(/postal code/i).fill('1015 CJ')
  await page.getByLabel('City').fill('Amsterdam')
  await page.getByLabel('Country').fill('Netherlands')
  await page.getByRole('button', { name: /place order/i }).click()
  await page.waitForURL(/\/orders\/[0-9a-f]{32}$/)
  await expect(page.getByText('Keizersgracht 1')).toBeVisible()
  return page.url().split('/').pop()!
}
