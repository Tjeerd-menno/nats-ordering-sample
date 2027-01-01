import { createContext, useContext } from 'react'
import type { OrderLine, PlaceOrderRequest, Product, ShippingAddress } from '../../api/types'

/** Quantity by SKU. */
export type CartItems = Record<string, number>

export const MAX_QUANTITY = 999

export interface Cart {
  items: CartItems
  setQuantity: (sku: string, quantity: number) => void
  clear: () => void
}

export const CartContext = createContext<Cart | null>(null)

export function useCart(): Cart {
  const cart = useContext(CartContext)
  if (!cart) throw new Error('CartContext is missing')
  return cart
}

/** Cart lines in catalog order. Products that left the catalog are dropped. */
export function toLines(items: CartItems, catalog: Product[]): OrderLine[] {
  return catalog.flatMap(({ sku, name, unitPrice }) => {
    const quantity = items[sku] ?? 0
    return quantity > 0 ? [{ sku, name, unitPrice, quantity }] : []
  })
}

export const totalOf = (lines: OrderLine[]) => lines.reduce((sum, line) => sum + line.quantity * line.unitPrice, 0)

export const unitsIn = (lines: OrderLine[]) => lines.reduce((sum, line) => sum + line.quantity, 0)

/** The API prices the order itself, so only SKUs and quantities are sent. */
export function toOrderRequest(lines: OrderLine[], address: ShippingAddress): PlaceOrderRequest {
  return {
    lines: lines.map(({ sku, quantity }) => ({ sku, quantity })),
    shipTo: {
      recipient: address.recipient.trim(),
      street: address.street.trim(),
      city: address.city.trim(),
      postalCode: address.postalCode.trim(),
      country: address.country.trim(),
    },
  }
}
