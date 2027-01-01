import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import type { Order } from './api/types'
import { Permission } from './auth/access'
import { order, serveApi, server } from './test-server'
import { fakeSession, renderApp } from './test-utils'

const CUSTOMER = [Permission.OrderRead, Permission.OrderCreate, Permission.OrderCancel]
const WAREHOUSE = [Permission.FulfillmentRead, Permission.FulfillmentProcess, Permission.InventoryRead]

const menu = async () => within(await screen.findByRole('navigation', { name: 'Main' })).getAllByRole('link').map((link) => link.textContent)

describe('permissions', () => {
  it('offers a customer the shop and their orders only', async () => {
    serveApi(CUSTOMER)
    renderApp('/')
    expect(await menu()).toEqual(['Shop', 'Orders'])
    expect(await screen.findByRole('heading', { name: 'Shop' })).toBeInTheDocument()
  })

  it('starts warehouse staff in the queue and hides restocking', async () => {
    serveApi(WAREHOUSE)
    renderApp('/')
    expect(await screen.findByRole('heading', { name: 'Work queue' })).toBeInTheDocument()
    expect(await menu()).toEqual(['Queue', 'Stock'])
    await userEvent.click(screen.getByRole('link', { name: 'Stock' }))
    expect(await screen.findByRole('cell', { name: '6' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Add' })).not.toBeInTheDocument()
  })

  it('refuses a page the role does not include', async () => {
    serveApi(CUSTOMER)
    renderApp('/warehouse/queue')
    expect(await screen.findByRole('heading', { name: 'You cannot open this page' })).toBeInTheDocument()
  })

  it('explains that an account without shop permissions has no access', async () => {
    serveApi([])
    renderApp('/')
    expect(await screen.findByRole('heading', { name: 'No access to the shop' })).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Main' })).not.toBeInTheDocument()
  })

  it('shows managers whose order it is', async () => {
    serveApi([...CUSTOMER, Permission.OrderManage])
    renderApp('/orders')
    expect(await screen.findByRole('heading', { name: 'Orders of all customers' })).toBeInTheDocument()
    expect(await screen.findByText('customer-1')).toBeInTheDocument()
  })
})

describe('session', () => {
  it('renews the token once after a 401 and repeats the request', async () => {
    serveApi(CUSTOMER)
    server.use(
      http.get('/api/ordering/me', ({ request }) =>
        request.headers.get('Authorization') === 'Bearer renewed'
          ? HttpResponse.json({ subject: 'customer-1', permissions: CUSTOMER })
          : new HttpResponse(null, { status: 401 }),
      ),
    )
    let token = 'stale'
    const renew = vi.fn(async () => (token = 'renewed'))
    renderApp('/', fakeSession({ accessToken: () => token, renew }))
    expect(await screen.findByRole('heading', { name: 'Shop' })).toBeInTheDocument()
    expect(renew).toHaveBeenCalledOnce()
  })

  it('falls back to sign-in when the token cannot be renewed', async () => {
    serveApi(CUSTOMER)
    server.use(http.get('/api/ordering/me', () => new HttpResponse(null, { status: 401 })))
    renderApp('/orders')
    expect(await screen.findByRole('button', { name: 'Sign in' })).toBeInTheDocument()
    expect(screen.getByText('Your session has ended.')).toBeInTheDocument()
  })
})

describe('placing an order', () => {
  async function checkOut() {
    const user = userEvent.setup()
    renderApp('/shop')
    await user.click(await screen.findByRole('button', { name: 'One Enamel mug more' }))
    await user.click(screen.getByRole('button', { name: 'One Enamel mug more' }))
    const lamps = screen.getByRole('textbox', { name: 'Desk lamp, quantity' })
    await user.clear(lamps)
    await user.type(lamps, '12')
    await user.click(within(screen.getByRole('region', { name: 'Cart' })).getByRole('link', { name: 'Continue to delivery' }))
    await user.type(await screen.findByLabelText('Recipient'), ' Carla Customer ')
    await user.type(screen.getByLabelText('Street and number'), 'Kade 1')
    await user.type(screen.getByLabelText('City'), 'Rotterdam')
    await user.type(screen.getByLabelText('Country'), 'Netherlands')
    return user
  }

  it('sends SKUs, quantities and the address, then opens the order', async () => {
    serveApi(CUSTOMER)
    const sent: unknown[] = []
    server.use(
      http.post('/api/ordering/orders', async ({ request }) => {
        sent.push(await request.json())
        return HttpResponse.json(order, { status: 201 })
      }),
    )
    const user = await checkOut()

    await user.click(screen.getByRole('button', { name: 'Place order' }))
    expect(await screen.findByText('Enter the postal code')).toBeInTheDocument()
    expect(sent).toEqual([])

    await user.type(screen.getByLabelText('Postal code'), '3011 AA')
    await user.click(screen.getByRole('button', { name: 'Place order' }))

    expect(await screen.findByRole('heading', { name: 'Order 3A9BE410' })).toBeInTheDocument()
    expect(sent).toEqual([
      {
        lines: [
          { sku: 'MUG-001', quantity: 2 },
          { sku: 'LMP-005', quantity: 12 },
        ],
        shipTo: order.shipTo,
      },
    ])
    await waitFor(() => expect(sessionStorage.getItem('dockside-cart:customer-1')).toBe('{}'))
  })

  it('puts server-side validation messages next to their field and keeps the cart', async () => {
    serveApi(CUSTOMER)
    server.use(
      http.post('/api/ordering/orders', () =>
        HttpResponse.json(
          { title: 'One or more validation errors occurred.', errors: { 'ShipTo.PostalCode': ['Postal code is unknown.'] } },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const user = await checkOut()
    await user.type(screen.getByLabelText('Postal code'), 'nope')
    await user.click(screen.getByRole('button', { name: 'Place order' }))

    await waitFor(() => expect(screen.getByLabelText('Postal code')).toHaveAccessibleDescription('Postal code is unknown.'))
    expect(sessionStorage.getItem('dockside-cart:customer-1')).toContain('MUG-001')
  })
})

describe('an open order', () => {
  it('follows the live stream', async () => {
    serveApi(CUSTOMER)
    let push: (text: string) => void = () => {}
    server.use(
      http.get('/api/ordering/orders/live', () => {
        const stream = new ReadableStream<Uint8Array>({
          start: (controller) => {
            push = (text) => controller.enqueue(new TextEncoder().encode(text))
          },
        })
        return new HttpResponse(stream, { headers: { 'Content-Type': 'text/event-stream' } })
      }),
    )
    renderApp(`/orders/${order.id}`)
    expect(await screen.findByText('Live')).toBeInTheDocument()
    const shipped: Order = {
      ...order,
      status: 'Shipped',
      trackingNumber: 'TRACK-42',
      updatedAt: '2026-05-01T11:00:00Z',
      history: [...order.history, { status: 'Shipped', at: '2026-05-01T11:00:00Z', note: null }],
    }
    const event = `data: ${JSON.stringify(shipped)}\n\n`
    push(event.slice(0, 40))
    push(event.slice(40))
    expect(await screen.findByText('TRACK-42')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel order' })).not.toBeInTheDocument()
  })

  it('explains why it could not be cancelled and shows where the order is now', async () => {
    serveApi(CUSTOMER)
    const packed: Order = { ...order, status: 'Packed', updatedAt: '2026-05-01T11:00:00Z' }
    let current = order
    server.use(
      http.get(`/api/ordering/orders/${order.id}`, () => HttpResponse.json(current)),
      http.post('/api/ordering/orders/:id/cancel', () => {
        current = packed
        return HttpResponse.json(
          { title: 'Conflict', detail: 'The order is already packed.' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        )
      }),
    )
    const user = userEvent.setup()
    renderApp(`/orders/${order.id}`)
    await user.click(await screen.findByRole('button', { name: 'Cancel order' }))
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Cancel order' }))

    expect(await screen.findByText('The order is already packed.')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel order' })).not.toBeInTheDocument())
  })
})
