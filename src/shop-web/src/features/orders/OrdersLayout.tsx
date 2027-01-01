import { Outlet, useOutletContext } from 'react-router-dom'
import type { LiveStatus } from '../../live/orderStream'
import { useLiveOrders } from './useOrders'

/** Shares one live connection between the order list and the order pages. */
export function OrdersLayout() {
  return <Outlet context={useLiveOrders()} />
}

// eslint-disable-next-line react-refresh/only-export-components
export const useLiveStatus = () => useOutletContext<LiveStatus>()
