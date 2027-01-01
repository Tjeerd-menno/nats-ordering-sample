import { Button, NumberInput, Text } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { useState, type FormEvent } from 'react'
import { errorMessage } from '../../api/problem'
import type { StockItem } from '../../api/types'
import { Permission, useCan } from '../../auth/access'
import { Page } from '../../shared/Page'
import { EmptyState, QueryState } from '../../shared/states'
import classes from './StockPage.module.css'
import { useRestock, useStock } from './useWarehouse'

const LOW_STOCK = 5

export function StockPage() {
  const stock = useStock()
  const canRestock = useCan()(Permission.InventoryRestock)
  return (
    <Page title="Stock" intro="Available is what can still be sold: on hand minus reserved for open orders.">
      <QueryState query={stock} what="stock">
        {(items) =>
          items.length === 0 ? (
            <EmptyState title="No stock registered">The inventory service has no products yet.</EmptyState>
          ) : (
            <table className={classes.table}>
              <thead>
                <tr>
                  <th scope="col">Product</th>
                  <th scope="col" className={classes.number}>
                    Available
                  </th>
                  <th scope="col" className={classes.number}>
                    Reserved
                  </th>
                  <th scope="col" className={classes.number}>
                    On hand
                  </th>
                  {canRestock && <th scope="col">Restock</th>}
                </tr>
              </thead>
              <tbody>
                {items.map((item) => (
                  <StockRow key={item.sku} item={item} canRestock={canRestock} />
                ))}
              </tbody>
            </table>
          )
        }
      </QueryState>
    </Page>
  )
}

function StockRow({ item, canRestock }: { item: StockItem; canRestock: boolean }) {
  return (
    <tr>
      <th scope="row" className={classes.product}>
        {item.name}
        <Text c="dimmed" className="code">
          {item.sku}
        </Text>
      </th>
      <td className={classes.number} data-label="Available">
        <span className={classes.available}>{item.available}</span>
        {item.available <= LOW_STOCK && (
          <Text span size="sm" c={item.available <= 0 ? 'var(--shop-bad)' : 'var(--shop-pending)'} className={classes.flag}>
            {item.available <= 0 ? 'Sold out' : 'Low'}
          </Text>
        )}
      </td>
      <td className={classes.number} data-label="Reserved">
        {item.reserved}
      </td>
      <td className={classes.number} data-label="On hand">
        {item.onHand}
      </td>
      {canRestock && (
        <td className={classes.restock}>
          <RestockForm item={item} />
        </td>
      )}
    </tr>
  )
}

function RestockForm({ item }: { item: StockItem }) {
  const [quantity, setQuantity] = useState<number | string>(25)
  const restock = useRestock(item.sku)
  const valid = typeof quantity === 'number' && quantity >= 1 && quantity <= 1000

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!valid) return
    restock.mutate(quantity, {
      onSuccess: () => notifications.show({ title: 'Stock added', message: `${quantity} × ${item.name}` }),
      onError: (error) =>
        notifications.show({ color: 'red', title: `${item.name} was not restocked`, message: errorMessage(error) }),
    })
  }

  return (
    <form onSubmit={submit} className={classes.form}>
      <NumberInput
        aria-label={`Units of ${item.name} to add`}
        value={quantity}
        onChange={setQuantity}
        min={1}
        max={1000}
        allowDecimal={false}
        allowNegative={false}
        w={84}
      />
      <Button type="submit" variant="default" disabled={!valid} loading={restock.isPending}>
        Add
      </Button>
    </form>
  )
}
