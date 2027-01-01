import { useQuery } from '@tanstack/react-query'
import { http } from '../api/http'
import { queryKeys } from '../api/queryKeys'
import type { Me } from '../api/types'

/** Mirrors Shop.Contracts.Access.Permissions. The APIs enforce these; the UI only hides what would fail. */
export const Permission = {
  OrderRead: 'shop:order:read',
  OrderCreate: 'shop:order:create',
  OrderCancel: 'shop:order:cancel',
  OrderManage: 'shop:order:manage',
  FulfillmentRead: 'shop:fulfillment:read',
  FulfillmentProcess: 'shop:fulfillment:process',
  InventoryRead: 'shop:inventory:read',
  InventoryRestock: 'shop:inventory:restock',
} as const

export type Permission = (typeof Permission)[keyof typeof Permission]

export type Can = (permission: Permission) => boolean

export function useMe() {
  return useQuery({
    queryKey: queryKeys.me,
    queryFn: () => http.get<Me>('/api/ordering/me'),
    staleTime: 60_000,
  })
}

export function useCan(): Can {
  const { data } = useMe()
  return (permission) => data?.permissions.includes(permission) ?? false
}

/** The first page this person can use, or null when no shop permission applies. */
export function homePath(can: Can): string | null {
  if (can(Permission.OrderRead)) return can(Permission.OrderCreate) ? '/shop' : '/orders'
  if (can(Permission.FulfillmentRead)) return '/warehouse/queue'
  if (can(Permission.InventoryRead)) return '/warehouse/stock'
  return null
}
