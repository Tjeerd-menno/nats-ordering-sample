// Payloads of Shop.Contracts (Model.cs) as the APIs serialize them.

export type OrderStatus = 'Placed' | 'Accepted' | 'Rejected' | 'Packed' | 'Shipped' | 'Cancelled'
export type FulfillmentStatus = 'ReadyToPack' | 'Packed' | 'Shipped' | 'Rejected' | 'Cancelled'

export interface Me {
  subject: string
  permissions: string[]
}

export interface Product {
  sku: string
  name: string
  description: string
  unitPrice: number
}

export interface OrderLine {
  sku: string
  name: string
  quantity: number
  unitPrice: number
}

export interface ShippingAddress {
  recipient: string
  street: string
  city: string
  postalCode: string
  country: string
}

export interface OrderHistoryEntry {
  status: OrderStatus
  at: string
  note: string | null
}

export interface Order {
  id: string
  customerId: string
  lines: OrderLine[]
  shipTo: ShippingAddress
  total: number
  status: OrderStatus
  placedAt: string
  updatedAt: string
  trackingNumber: string | null
  statusReason: string | null
  history: OrderHistoryEntry[]
}

export interface PlaceOrderRequest {
  lines: { sku: string; quantity: number }[]
  shipTo: ShippingAddress
}

export interface FulfillmentTask {
  orderId: string
  lines: OrderLine[]
  shipTo: ShippingAddress
  status: FulfillmentStatus
  createdAt: string
  updatedAt: string
  handledBy: string | null
  carrier: string | null
  trackingNumber: string | null
  reason: string | null
}

export interface StockItem {
  sku: string
  name: string
  onHand: number
  reserved: number
  available: number
}
