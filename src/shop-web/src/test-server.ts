import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { Order, Product } from './api/types'

export const server = setupServer()

export const catalog: Product[] = [
  { sku: 'MUG-001', name: 'Enamel mug', description: '350 ml camp mug.', unitPrice: 14.5 },
  { sku: 'LMP-005', name: 'Desk lamp', description: 'Dimmable LED.', unitPrice: 49.5 },
]

export const order: Order = {
  id: '0192f0c1-7a55-7bb1-9a7e-2f7c3a9be410',
  customerId: 'customer-1',
  lines: [{ sku: 'MUG-001', name: 'Enamel mug', quantity: 2, unitPrice: 14.5 }],
  shipTo: { recipient: 'Carla Customer', street: 'Kade 1', city: 'Rotterdam', postalCode: '3011 AA', country: 'Netherlands' },
  total: 29,
  status: 'Placed',
  placedAt: '2026-05-01T10:00:00Z',
  updatedAt: '2026-05-01T10:00:00Z',
  trackingNumber: null,
  statusReason: null,
  history: [{ status: 'Placed', at: '2026-05-01T10:00:00Z', note: null }],
}

/** An API for someone with the given permissions. Later `server.use` calls override single routes. */
export function serveApi(permissions: string[]) {
  server.use(
    http.get('/api/ordering/me', () => HttpResponse.json({ subject: 'customer-1', permissions })),
    http.get('/api/ordering/catalog', () => HttpResponse.json(catalog)),
    http.get('/api/ordering/orders', () => HttpResponse.json([order])),
    http.get(
      '/api/ordering/orders/live',
      () => new HttpResponse(new ReadableStream(), { headers: { 'Content-Type': 'text/event-stream' } }),
    ),
    http.get('/api/ordering/orders/:id', () => HttpResponse.json(order)),
    http.get('/api/fulfillment/tasks', () => HttpResponse.json([])),
    http.get('/api/fulfillment/stock', () =>
      HttpResponse.json([{ sku: 'MUG-001', name: 'Enamel mug', onHand: 10, reserved: 4, available: 6 }]),
    ),
  )
}
