import { useMutation, useQuery, useQueryClient, type QueryClient, type QueryKey } from '@tanstack/react-query'
import { http } from '../../api/http'
import { queryKeys } from '../../api/queryKeys'
import type { FulfillmentTask, StockItem } from '../../api/types'

const POLL_MS = 4000

const taskPath = (orderId: string) => `/api/fulfillment/tasks/${encodeURIComponent(orderId)}`

export function useTasks() {
  return useQuery({
    queryKey: queryKeys.tasks,
    queryFn: ({ signal }) => http.get<FulfillmentTask[]>('/api/fulfillment/tasks', signal),
    refetchInterval: POLL_MS,
  })
}

export function usePackTask() {
  return useTaskAction((orderId: string) => http.post<FulfillmentTask>(`${taskPath(orderId)}/pack`))
}

export function useShipTask() {
  return useTaskAction(({ orderId, carrier }: { orderId: string; carrier: string }) =>
    http.post<FulfillmentTask>(`${taskPath(orderId)}/ship`, { carrier }),
  )
}

function useTaskAction<T>(action: (input: T) => Promise<FulfillmentTask>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: action,
    onSuccess: async (task) => {
      // A poll that started before the change would bring the old status back.
      await queryClient.cancelQueries({ queryKey: queryKeys.tasks })
      queryClient.setQueryData<FulfillmentTask[]>(queryKeys.tasks, (tasks) =>
        tasks?.map((known) => (known.orderId === task.orderId ? task : known)),
      )
    },
    onSettled: () => refresh(queryClient, queryKeys.tasks),
  })
}

export function usePackingSlip(orderId: string) {
  return useQuery({
    queryKey: queryKeys.packingSlip(orderId),
    queryFn: () => http.getText(`${taskPath(orderId)}/packing-slip`),
  })
}

export function useStock() {
  return useQuery({
    queryKey: queryKeys.stock,
    queryFn: ({ signal }) => http.get<StockItem[]>('/api/fulfillment/stock', signal),
    refetchInterval: POLL_MS,
  })
}

export function useRestock(sku: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (quantity: number) =>
      http.post<StockItem[]>(`/api/fulfillment/stock/${encodeURIComponent(sku)}/restock`, { quantity }),
    onSuccess: async (stock) => {
      await queryClient.cancelQueries({ queryKey: queryKeys.stock })
      queryClient.setQueryData(queryKeys.stock, stock)
    },
  })
}

function refresh(queryClient: QueryClient, queryKey: QueryKey) {
  void queryClient.invalidateQueries({ queryKey })
}
