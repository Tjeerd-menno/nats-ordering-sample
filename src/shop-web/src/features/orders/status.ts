import type { OrderStatus } from '../../api/types'

/** The route an order follows when nothing goes wrong. */
export const ROUTE: OrderStatus[] = ['Placed', 'Accepted', 'Packed', 'Shipped']

export const isStopped = (status: OrderStatus) => status === 'Rejected' || status === 'Cancelled'

export const isOpen = (status: OrderStatus) => !isStopped(status) && status !== 'Shipped'

/** Ordering refuses to cancel once an order is packed. */
export const isCancellable = (status: OrderStatus) => status === 'Placed' || status === 'Accepted'

export const STATUS_TEXT: Record<OrderStatus, string> = {
  Placed: 'Checking stock',
  Accepted: 'Stock reserved, waiting to be packed',
  Packed: 'Packed, waiting for the carrier',
  Shipped: 'Handed to the carrier',
  Rejected: 'Could not be fulfilled',
  Cancelled: 'Cancelled',
}
