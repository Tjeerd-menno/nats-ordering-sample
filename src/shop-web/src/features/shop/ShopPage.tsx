import { Button, Text, Title } from '@mantine/core'
import { Link } from 'react-router-dom'
import { Permission, useCan } from '../../auth/access'
import { countOf, formatMoney } from '../../shared/format'
import { LineList } from '../../shared/LineList'
import { Page } from '../../shared/Page'
import { Slip } from '../../shared/Slip'
import { EmptyState, QueryState } from '../../shared/states'
import type { Product } from '../../api/types'
import { toLines, totalOf, unitsIn, useCart } from './cart'
import { QuantityInput } from './QuantityInput'
import classes from './ShopPage.module.css'
import { useCatalog } from './useCatalog'

export function ShopPage() {
  const catalog = useCatalog()
  const canOrder = useCan()(Permission.OrderCreate)
  return (
    <Page title="Shop" intro={canOrder ? 'Fill in how many you need of each.' : 'You can look around, but not place orders.'}>
      <QueryState query={catalog} what="the catalog">
        {(products) =>
          products.length === 0 ? (
            <EmptyState title="Nothing for sale right now">Check back later.</EmptyState>
          ) : (
            <OrderForm products={products} canOrder={canOrder} />
          )
        }
      </QueryState>
    </Page>
  )
}

function OrderForm({ products, canOrder }: { products: Product[]; canOrder: boolean }) {
  const cart = useCart()
  const lines = toLines(cart.items, products)
  const total = totalOf(lines)

  return (
    <div className={canOrder ? classes.columns : undefined}>
      <ul className={classes.products}>
        {products.map((product) => {
          const quantity = cart.items[product.sku] ?? 0
          return (
            <li key={product.sku} className={classes.product} data-chosen={(canOrder && quantity > 0) || undefined}>
              <div className={classes.price}>{formatMoney(product.unitPrice)}</div>
              <div>
                <Title order={2}>{product.name}</Title>
                <Text c="dimmed">{product.description}</Text>
                <Text c="dimmed" className="code">
                  {product.sku}
                </Text>
              </div>
              {canOrder && (
                <QuantityInput
                  name={product.name}
                  value={quantity}
                  onChange={(next) => cart.setQuantity(product.sku, next)}
                />
              )}
            </li>
          )
        })}
      </ul>

      {canOrder && (
        <div className={classes.aside}>
          <Slip label="Cart">
            <Title order={2} mb="xs">
              Your cart
            </Title>
            {lines.length === 0 ? (
              <Text c="dimmed">Nothing in it yet.</Text>
            ) : (
              <>
                <LineList lines={lines} total={total} />
                <Button component={Link} to="/shop/checkout" fullWidth mt="lg">
                  Continue to delivery
                </Button>
              </>
            )}
          </Slip>
        </div>
      )}

      {canOrder && lines.length > 0 && (
        <div className={classes.phoneBar}>
          <div>
            <div className={classes.phoneTotal}>{formatMoney(total)}</div>
            <Text size="sm" c="dimmed">
              {countOf(unitsIn(lines), 'item')}
            </Text>
          </div>
          <Button component={Link} to="/shop/checkout">
            Continue to delivery
          </Button>
        </div>
      )}
    </div>
  )
}
