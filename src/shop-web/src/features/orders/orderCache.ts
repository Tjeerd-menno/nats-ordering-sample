import type { QueryClient } from '@tanstack/react-query'
import { queryKeys } from '../../api/queryKeys'
import type { Order } from '../../api/types'

/** The most recent of two versions of one order. The live stream and HTTP reads can cross each other. */
export function newest(a: Order, b: Order): Order {
  const difference = Date.parse(a.updatedAt) - Date.parse(b.updatedAt)
  if (difference !== 0) return difference > 0 ? a : b
  return a.history.length > b.history.length ? a : b
}

/** Combines a fetched list with what the live stream delivered while the request was under way. */
export function mergeOrders(fetched: Order[], cached: Order[] = []): Order[] {
  const byId = new Map(cached.map((order) => [order.id, order]))
  for (const order of fetched) {
    const known = byId.get(order.id)
    byId.set(order.id, known ? newest(known, order) : order)
  }
  return [...byId.values()].sort((a, b) => Date.parse(b.placedAt) - Date.parse(a.placedAt))
}

export function applyOrder(queryClient: QueryClient, order: Order) {
  const detailKey = queryKeys.order(order.id)
  if (queryClient.getQueryState(detailKey)) {
    queryClient.setQueryData<Order>(detailKey, (known) => (known ? newest(known, order) : order))
  }

  if (queryClient.getQueryData(queryKeys.orderList)) {
    queryClient.setQueryData<Order[]>(queryKeys.orderList, (known) => mergeOrders([order], known))
  } else {
    void queryClient.invalidateQueries({ queryKey: queryKeys.orderList })
  }
}
