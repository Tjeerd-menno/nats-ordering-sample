import { expect, test } from '@playwright/test'
import { openShop, placeOrder, SHOP } from './users'

test('an order travels from customer to warehouse and back, live', async ({ browser }) => {
  const [carla, wes] = await Promise.all([openShop(browser, 'carla'), openShop(browser, 'wes')])

  const orderId = await placeOrder(carla, 'Enamel mug', 2)
  const reference = orderId.slice(-8)
  await expect(carla.getByText('Stock reserved, waiting to be packed')).toBeVisible()
  await expect(carla.getByRole('status').filter({ hasText: /^Live$/ })).toBeVisible()

  // Wes works the queue; Carla's page is never reloaded from here on.
  await wes.goto(`${SHOP}/warehouse/queue`)
  await wes.getByRole('button', { name: new RegExp(`^Pack order ${reference}`, 'i') }).click()
  await expect(carla.getByText('Packed, waiting for the carrier')).toBeVisible()

  await wes.getByText('To ship').click()
  await wes.getByRole('button', { name: new RegExp(`^Packing slip of order ${reference}`, 'i') }).click()
  await expect(wes.getByRole('dialog')).toContainText('Keizersgracht 1')
  await wes.keyboard.press('Escape')
  await wes.getByRole('button', { name: new RegExp(`^Ship order ${reference}`, 'i') }).click()
  const dialog = wes.getByRole('dialog')
  await dialog.getByLabel('PostNL').check()
  await dialog.locator('button[type=submit]').click()

  await expect(carla.getByText('Shipped with PostNL')).toBeVisible()
  await expect(carla.getByText(/^SHOP-[A-Z0-9]+$/)).toBeVisible()
  await expect(carla.getByRole('button', { name: /cancel/i })).toBeHidden()
})

test('an order beyond the stock is rejected', async ({ browser }) => {
  const carla = await openShop(browser, 'carla')
  await placeOrder(carla, 'Mechanical keyboard', 99)
  await expect(carla.getByRole('alert')).toContainText('Insufficient stock: Mechanical keyboard')
  await expect(carla.getByRole('button', { name: /cancel/i })).toBeHidden()
})

test('a customer can cancel until the order is packed', async ({ browser }) => {
  const carla = await openShop(browser, 'carla')
  await placeOrder(carla, 'Dot-grid notebook', 1)
  await carla.getByRole('button', { name: /cancel/i }).click()
  await carla.getByRole('dialog').getByRole('button', { name: /cancel/i }).last().click()
  await expect(carla.getByText('Cancelled').first()).toBeVisible()
  await expect(carla.getByRole('button', { name: /cancel/i })).toBeHidden()
})

test('roles decide what each user sees, and sign-out ends the session', async ({ browser }) => {
  const [carla, wes, maya, pat] = await Promise.all(
    (['carla', 'wes', 'maya', 'pat'] as const).map(user => openShop(browser, user)),
  )
  const nav = (page: typeof carla) => page.getByRole('navigation', { name: 'Main' })

  await expect(nav(carla)).toContainText('Orders')
  await expect(nav(carla)).not.toContainText(/stock|queue|warehouse/i)
  await expect(nav(wes)).toContainText(/stock|queue|warehouse/i)
  await expect(nav(wes)).not.toContainText('Orders')
  await expect(nav(maya)).toContainText('Orders')
  await expect(nav(maya)).toContainText(/stock|queue|warehouse/i)
  await expect(pat.getByText('No access to the shop')).toBeVisible()

  // Maya sees the simulator's orders, Carla never does.
  await maya.goto(`${SHOP}/orders`)
  await expect(maya.getByText('shop-simulator').first()).toBeVisible()
  await carla.goto(`${SHOP}/orders`)
  await expect(carla.getByText('shop-simulator')).toHaveCount(0)

  await carla.getByRole('button', { name: /carla/i }).click()
  await carla.getByRole('menuitem', { name: 'Sign out' }).click()
  // OpenIdentityStack asks for confirmation before it ends the session.
  await carla.waitForURL(/localhost:7400/)
  await carla.getByRole('button', { name: 'Sign out' }).click()
  await carla.waitForURL(`${SHOP}/`)
  await expect(carla.getByRole('button', { name: 'Sign in' })).toBeVisible()
})

test('the APIs refuse calls without a token', async ({ request }) => {
  for (const path of ['/api/ordering/orders', '/api/fulfillment/tasks', '/api/fulfillment/stock']) {
    expect((await request.get(SHOP + path)).status()).toBe(401)
  }
})
