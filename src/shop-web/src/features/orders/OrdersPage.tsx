import { Button, Text } from '@mantine/core'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { Order } from '../../api/types'
import { Permission, useCan } from '../../auth/access'
import { FilterBar } from '../../shared/FilterBar'
import { formatMoment, formatMoney, shortId } from '../../shared/format'
import { Page } from '../../shared/Page'
import { EmptyState, QueryState } from '../../shared/states'
import { LiveIndicator } from './LiveIndicator'
import { useLiveStatus } from './OrdersLayout'
import classes from './OrdersPage.module.css'
import { StatusTrack } from './StatusTrack'
import { isOpen, isStopped } from './status'
import { useOrders } from './useOrders'

export function OrdersPage() {
  const orders = useOrders()
  const live = useLiveStatus()
  const can = useCan()
  const everyone = can(Permission.OrderManage)

  return (
    <Page
      title={everyone ? 'Orders of all customers' : 'Your orders'}
      aside={<LiveIndicator status={live} />}
    >
      <QueryState query={orders} what="orders">
        {(data) =>
          data.length === 0 ? (
            <EmptyState
              title={everyone ? 'No orders yet' : 'You have not ordered anything yet'}
              action={
                can(Permission.OrderCreate) && (
                  <Button component={Link} to="/shop" mt="xs">
                    Go to the shop
                  </Button>
                )
              }
            >
              New orders appear here by themselves.
            </EmptyState>
          ) : (
            <OrderList orders={data} showCustomer={everyone} />
          )
        }
      </QueryState>
    </Page>
  )
}

type Filter = 'all' | 'open' | 'shipped' | 'stopped'

const FILTERS: { value: Filter; label: string; matches: (order: Order) => boolean }[] = [
  { value: 'all', label: 'All', matches: () => true },
  { value: 'open', label: 'In progress', matches: (order) => isOpen(order.status) },
  { value: 'shipped', label: 'Shipped', matches: (order) => order.status === 'Shipped' },
  { value: 'stopped', label: 'Rejected or cancelled', matches: (order) => isStopped(order.status) },
]

const PAGE_SIZE = 50

function OrderList({ orders, showCustomer }: { orders: Order[]; showCustomer: boolean }) {
  const [filter, setFilter] = useState<Filter>('all')
  const [limit, setLimit] = useState(PAGE_SIZE)
  const matching = orders.filter(FILTERS.find((option) => option.value === filter)!.matches)

  return (
    <div>
      <FilterBar
        label="Show orders"
        value={filter}
        onChange={(next) => {
          setFilter(next)
          setLimit(PAGE_SIZE)
        }}
        options={FILTERS.map(({ value, label, matches }) => ({ value, label, count: orders.filter(matches).length }))}
      />
      {matching.length === 0 ? (
        <Text c="dimmed" py="xl">
          No orders here at the moment.
        </Text>
      ) : (
        <ul className={classes.list}>
          {matching.slice(0, limit).map((order) => (
            <li key={order.id}>
              <Link to={`/orders/${encodeURIComponent(order.id)}`} className={classes.row}>
                <span>
                  <span className={classes.reference}>{shortId(order.id)}</span>
                  <Text span display="block" size="sm" c="dimmed">
                    {formatMoment(order.placedAt)}
                  </Text>
                </span>
                <span className={classes.contents}>
                  <span className={classes.items}>
                    {order.lines.map((line) => `${line.quantity} × ${line.name}`).join(', ')}
                  </span>
                  <Text span display="block" size="sm" c="dimmed" truncate>
                    {order.shipTo.recipient}, {order.shipTo.city}
                  </Text>
                  {showCustomer && (
                    <Text span display="block" size="sm" c="dimmed" truncate title={order.customerId}>
                      Customer <span className="code">{order.customerId}</span>
                    </Text>
                  )}
                </span>
                <span className={classes.total}>{formatMoney(order.total)}</span>
                <StatusTrack status={order.status} />
              </Link>
            </li>
          ))}
        </ul>
      )}
      {matching.length > limit && (
        <Button variant="default" mt="lg" onClick={() => setLimit(limit + PAGE_SIZE)}>
          Show {Math.min(PAGE_SIZE, matching.length - limit)} more
        </Button>
      )}
    </div>
  )
}
