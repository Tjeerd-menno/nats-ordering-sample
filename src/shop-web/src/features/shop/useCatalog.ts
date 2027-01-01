import { useQuery } from '@tanstack/react-query'
import { http } from '../../api/http'
import { queryKeys } from '../../api/queryKeys'
import type { Product } from '../../api/types'

export function useCatalog() {
  return useQuery({
    queryKey: queryKeys.catalog,
    queryFn: () => http.get<Product[]>('/api/ordering/catalog'),
    staleTime: 5 * 60_000,
  })
}
