import { MantineProvider } from '@mantine/core'
import { Notifications } from '@mantine/notifications'
import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { createQueryClient } from './api/queryClient'
import { homePath, Permission, useCan, useMe } from './auth/access'
import type { Session } from './auth/session'
import { SessionContext, useSessionState } from './auth/session-context'
import { CartProvider } from './features/shop/CartProvider'
import { CheckoutPage } from './features/shop/CheckoutPage'
import { ShopPage } from './features/shop/ShopPage'
import { OrderPage } from './features/orders/OrderPage'
import { OrdersLayout } from './features/orders/OrdersLayout'
import { OrdersPage } from './features/orders/OrdersPage'
import { QueuePage } from './features/warehouse/QueuePage'
import { StockPage } from './features/warehouse/StockPage'
import { AppLayout } from './layout/AppLayout'
import { Landing } from './layout/Landing'
import { NoAccess, NotFound } from './layout/Notices'
import { Require } from './layout/Require'
import { LoadError, PageLoader } from './shared/states'
import { cssVariables, theme } from './theme'

export function App({ session }: { session: Session }) {
  const [queryClient] = useState(createQueryClient)
  return (
    <MantineProvider theme={theme} cssVariablesResolver={cssVariables} defaultColorScheme="auto">
      <Notifications position="bottom-right" />
      <QueryClientProvider client={queryClient}>
        <SessionContext value={session}>
          <Gate />
        </SessionContext>
      </QueryClientProvider>
    </MantineProvider>
  )
}

function Gate() {
  const session = useSessionState()
  // The router reads the address when it mounts, so it has to wait until the sign-in callback is done.
  if (session.status === 'loading') return <PageLoader label="Signing in" />
  return (
    <BrowserRouter>
      {session.status === 'signedOut' ? (
        <Landing notice={session.notice} />
      ) : (
        <CartProvider key={session.subject} owner={session.subject}>
          <AppLayout name={session.name}>
            <Pages />
          </AppLayout>
        </CartProvider>
      )}
    </BrowserRouter>
  )
}

function Pages() {
  const me = useMe()
  const can = useCan()
  if (me.isPending) return <PageLoader label="Loading your access" />
  if (!me.data) return <LoadError error={me.error} onRetry={() => void me.refetch()} what="your access" />

  const home = homePath(can)
  if (!home) return <NoAccess />

  return (
    <Routes>
      <Route index element={<Navigate to={home} replace />} />
      <Route element={<Require permission={Permission.OrderRead} />}>
        <Route path="shop" element={<ShopPage />} />
        <Route path="orders" element={<OrdersLayout />}>
          <Route index element={<OrdersPage />} />
          <Route path=":id" element={<OrderPage />} />
        </Route>
      </Route>
      <Route element={<Require permission={Permission.OrderCreate} />}>
        <Route path="shop/checkout" element={<CheckoutPage />} />
      </Route>
      <Route element={<Require permission={Permission.FulfillmentRead} />}>
        <Route path="warehouse/queue" element={<QueuePage />} />
      </Route>
      <Route element={<Require permission={Permission.InventoryRead} />}>
        <Route path="warehouse/stock" element={<StockPage />} />
      </Route>
      <Route path="*" element={<NotFound />} />
    </Routes>
  )
}
