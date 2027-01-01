import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { CartContext, MAX_QUANTITY, type CartItems } from './cart'

/** Keeps the cart of one person for the browser session, so it survives a reload or a new sign-in. */
export function CartProvider({ owner, children }: { owner: string; children: ReactNode }) {
  const storageKey = `dockside-cart:${owner}`
  const [items, setItems] = useState(() => read(storageKey))

  useEffect(() => {
    sessionStorage.setItem(storageKey, JSON.stringify(items))
  }, [items, storageKey])

  const setQuantity = useCallback((sku: string, quantity: number) => {
    setItems((current) => {
      const next = { ...current }
      if (quantity > 0) next[sku] = Math.min(quantity, MAX_QUANTITY)
      else delete next[sku]
      return next
    })
  }, [])
  const clear = useCallback(() => setItems({}), [])

  const cart = useMemo(() => ({ items, setQuantity, clear }), [items, setQuantity, clear])
  return <CartContext value={cart}>{children}</CartContext>
}

function read(storageKey: string): CartItems {
  try {
    const stored: unknown = JSON.parse(sessionStorage.getItem(storageKey) ?? '{}')
    if (typeof stored !== 'object' || stored === null) return {}
    return Object.fromEntries(Object.entries(stored).filter(([, quantity]) => Number.isInteger(quantity) && quantity > 0))
  } catch {
    return {}
  }
}
