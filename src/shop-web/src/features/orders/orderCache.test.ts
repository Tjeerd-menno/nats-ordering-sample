import { order } from '../../test-server'
import { mergeOrders } from './orderCache'

describe('mergeOrders', () => {
  const packed = { ...order, status: 'Packed' as const, updatedAt: '2026-05-01T11:00:00Z' }

  it('keeps the newer live version when an older response arrives later', () => {
    expect(mergeOrders([order], [packed])).toEqual([packed])
  })

  it('keeps an order placed while the list was loading, newest first', () => {
    const placedLater = { ...order, id: 'later', placedAt: '2026-05-01T12:00:00Z' }
    expect(mergeOrders([packed], [placedLater, order]).map(({ id }) => id)).toEqual(['later', order.id])
  })
})
