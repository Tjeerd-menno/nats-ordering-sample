import { Alert, Anchor, Button, Group, Stack, TextInput, Title } from '@mantine/core'
import { useForm } from '@mantine/form'
import { Link, useNavigate } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/problem'
import type { OrderLine, ShippingAddress } from '../../api/types'
import { LineList } from '../../shared/LineList'
import { Page } from '../../shared/Page'
import { Slip } from '../../shared/Slip'
import { EmptyState, QueryState } from '../../shared/states'
import { usePlaceOrder } from '../orders/useOrders'
import { toLines, toOrderRequest, totalOf, useCart } from './cart'
import classes from './CheckoutPage.module.css'
import { useCatalog } from './useCatalog'

export function CheckoutPage() {
  const catalog = useCatalog()
  const cart = useCart()
  return (
    <Page title="Delivery">
      <QueryState query={catalog} what="your cart">
        {(products) => {
          const lines = toLines(cart.items, products)
          return lines.length === 0 ? (
            <EmptyState
              title="Your cart is empty"
              action={
                <Button component={Link} to="/shop" mt="xs">
                  Go to the shop
                </Button>
              }
            >
              Add something before you choose where it goes.
            </EmptyState>
          ) : (
            <Checkout lines={lines} />
          )
        }}
      </QueryState>
    </Page>
  )
}

type AddressField = keyof ShippingAddress

const required = (message: string) => (value: string) => (value.trim() === '' ? message : null)

function Checkout({ lines }: { lines: OrderLine[] }) {
  const cart = useCart()
  const navigate = useNavigate()
  const placeOrder = usePlaceOrder()
  const form = useForm<ShippingAddress>({
    initialValues: { recipient: '', street: '', postalCode: '', city: '', country: '' },
    validate: {
      recipient: required('Enter who receives the parcel'),
      street: required('Enter the street and number'),
      postalCode: required('Enter the postal code'),
      city: required('Enter the city'),
      country: required('Enter the country'),
    },
  })

  const submit = form.onSubmit(
    (address) => {
      placeOrder.mutate(toOrderRequest(lines, address), {
        onSuccess: (order) => {
          void navigate(`/orders/${encodeURIComponent(order.id)}`, { replace: true })
          cart.clear()
        },
        onError: (error) => form.setErrors(addressErrors(error)),
      })
    },
    (errors) => {
      const first = Object.keys(errors)[0]
      if (first) form.getInputNode(first)?.focus()
    },
  )

  const field = (name: AddressField, label: string, autoComplete: string) => (
    <TextInput
      key={form.key(name)}
      label={label}
      autoComplete={autoComplete}
      withAsterisk={false}
      required={false}
      aria-required
      maxLength={200}
      {...form.getInputProps(name)}
    />
  )

  return (
    <form onSubmit={submit} noValidate className={classes.columns}>
      <Stack gap="md" maw={520}>
        <Title order={2}>Where should it go?</Title>
        {field('recipient', 'Recipient', 'shipping name')}
        {field('street', 'Street and number', 'shipping address-line1')}
        <div className={classes.city}>
          {field('postalCode', 'Postal code', 'shipping postal-code')}
          {field('city', 'City', 'shipping address-level2')}
        </div>
        {field('country', 'Country', 'shipping country-name')}
      </Stack>
      <Slip label="Your order">
        <Group justify="space-between" mb="xs">
          <Title order={2}>Your order</Title>
          <Anchor component={Link} to="/shop" size="sm">
            Change
          </Anchor>
        </Group>
        <LineList lines={lines} total={totalOf(lines)} />
        {placeOrder.isError && (
          <Alert color="red" variant="outline" title="Your order was not placed" role="alert" mt="md">
            {errorMessage(placeOrder.error)}
          </Alert>
        )}
        <Button type="submit" fullWidth mt="lg" loading={placeOrder.isPending}>
          Place order
        </Button>
      </Slip>
    </form>
  )
}

/** Puts server-side validation messages, keyed like "ShipTo.PostalCode", next to their fields. */
function addressErrors(error: unknown): Partial<Record<AddressField, string>> {
  if (!(error instanceof ApiError)) return {}
  const fields: AddressField[] = ['recipient', 'street', 'postalCode', 'city', 'country']
  return Object.fromEntries(
    Object.entries(error.errors).flatMap(([path, messages]) => {
      const last = path.split('.').at(-1)?.toLowerCase()
      const field = fields.find((name) => name.toLowerCase() === last)
      return field && messages.length > 0 ? [[field, messages.join(' ')]] : []
    }),
  )
}
