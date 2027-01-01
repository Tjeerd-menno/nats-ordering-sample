export const queryKeys = {
  me: ['me'] as const,
  catalog: ['catalog'] as const,
  orders: ['orders'] as const,
  orderList: ['orders', 'list'] as const,
  order: (id: string) => ['orders', 'detail', id] as const,
  tasks: ['fulfillment', 'tasks'] as const,
  packingSlip: (orderId: string) => ['fulfillment', 'packing-slip', orderId] as const,
  stock: ['fulfillment', 'stock'] as const,
}
