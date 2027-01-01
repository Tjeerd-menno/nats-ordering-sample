import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { http } from '../../api/http'
import { queryKeys } from '../../api/queryKeys'
import type { Order, PlaceOrderRequest } from '../../api/types'
import { followOrders, type LiveStatus } from '../../live/orderStream'
import { applyOrder, mergeOrders, newest } from './orderCache'

const orderPath = (id: string) => `/api/ordering/orders/${encodeURIComponent(id)}`

export function useOrders() {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: queryKeys.orderList,
    queryFn: async ({ signal }) => {
      const fetched = await http.get<Order[]>('/api/ordering/orders', signal)
      return mergeOrders(fetched, queryClient.getQueryData<Order[]>(queryKeys.orderList))
    },
  })
}

export function useOrder(id: string) {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: queryKeys.order(id),
    queryFn: async ({ signal }) => {
      const fetched = await http.get<Order>(orderPath(id), signal)
      const known = queryClient.getQueryData<Order>(queryKeys.order(id))
      return known ? newest(known, fetched) : fetched
    },
    placeholderData: () =>
      queryClient.getQueryData<Order[]>(queryKeys.orderList)?.find((order) => order.id === id),
  })
}

export function usePlaceOrder() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (request: PlaceOrderRequest) => http.post<Order>('/api/ordering/orders', request),
    onSuccess: (order) => {
      queryClient.setQueryData(queryKeys.order(order.id), order)
      applyOrder(queryClient, order)
    },
  })
}

export function useCancelOrder(id: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => http.post<Order>(`${orderPath(id)}/cancel`),
    onSuccess: (order) => applyOrder(queryClient, order),
    // Usually a 409: the order moved on. Show where it is now.
    onError: () => queryClient.invalidateQueries({ queryKey: queryKeys.order(id) }),
  })
}

/** Keeps the cached orders current for as long as the calling component is mounted. */
export function useLiveOrders(): LiveStatus {
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<LiveStatus>('connecting')

  useEffect(() => {
    const connection = new AbortController()
    void followOrders({
      signal: connection.signal,
      onStatus: setStatus,
      onOpen: () => void queryClient.invalidateQueries({ queryKey: queryKeys.orders }),
      onOrder: (order) => applyOrder(queryClient, order),
    })
    return () => connection.abort()
  }, [queryClient])

  return status
}
