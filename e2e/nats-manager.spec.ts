import { expect, test, type Page } from '@playwright/test'
import { NATS_MANAGER, openNatsManager, openShop } from './users'

/** Calls NATS Manager's API with the signed-in user's session cookie. */
const get = (page: Page, path: string) => page.request.get(`${NATS_MANAGER}/api${path}`)

async function shopEnvironment(page: Page): Promise<string> {
  const body = await (await get(page, '/environments')).json()
  const environments = Array.isArray(body) ? body : body.items
  return environments.find((e: { name: string }) => e.name === 'Shop (local)').id
}

test('the platform admin sees the whole shop in NATS Manager', async ({ browser }) => {
  const pat = await openNatsManager(browser, 'pat')

  const pages = {
    dashboard: ['/dashboard', '2 consumers'],
    streams: ['/jetstream/streams', 'ORDERS'],
    stream: ['/jetstream/streams/ORDERS', 'orders.'],
    kv: ['/kv/buckets', 'shop-stock'],
    stock: ['/kv/buckets/shop-stock', 'KBD-006'],
    objects: ['/objectstore/buckets', 'shop-packing-slips'],
    services: ['/services', 'inventory'],
    slips: ['/objectstore/buckets/shop-packing-slips', /[0-9a-f]{32}/],
    service: ['/services/inventory', /stock|check/i],
  } as const
  for (const [name, [path, text]] of Object.entries(pages)) {
    await test.step(name, async () => {
      await pat.goto(NATS_MANAGER + path)
      await expect(pat.getByRole('main').getByText(text).first()).toBeVisible()
      await pat.screenshot({ path: `test-results/nats-manager-${name}.png` })
    })
  }
})

test('roles from the identity provider decide access in NATS Manager', async ({ browser }) => {
  const [pat, wes, carla] = await Promise.all(
    (['pat', 'wes', 'carla'] as const).map(user => openNatsManager(browser, user)),
  )
  const environment = await shopEnvironment(pat)
  const streams = `/environments/${environment}/jetstream/streams`
  const keys = `/environments/${environment}/kv/buckets/shop-stock/keys`

  expect((await get(pat, streams)).status()).toBe(200)
  expect((await get(pat, keys)).status()).toBe(200)
  // Read-only: streams yes, stored values no.
  expect((await get(wes, streams)).status()).toBe(200)
  expect((await get(wes, keys)).status()).toBe(403)
  // Signed in, but without a NATS Manager role.
  expect((await get(carla, streams)).status()).toBe(403)
  await carla.screenshot({ path: 'test-results/nats-manager-no-role.png' })
})

test('one sign-in covers the shop and NATS Manager', async ({ browser }) => {
  const maya = await openShop(browser, 'maya')
  await maya.goto(`${NATS_MANAGER}/login`)
  await maya.getByRole('button', { name: 'Sign in with OpenID Connect' }).click()
  await maya.waitForURL(url => url.origin === NATS_MANAGER && url.pathname !== '/login')
})
