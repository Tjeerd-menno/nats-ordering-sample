import { Alert, Anchor, Button, Group, Modal, Stack, Text, Title } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import { Link, useParams } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/problem'
import type { Order } from '../../api/types'
import { Permission, useCan } from '../../auth/access'
import { Address } from '../../shared/Address'
import { formatMoment, shortId } from '../../shared/format'
import { LineList } from '../../shared/LineList'
import { Page } from '../../shared/Page'
import { Slip } from '../../shared/Slip'
import { EmptyState, QueryState } from '../../shared/states'
import { LiveIndicator } from './LiveIndicator'
import classes from './OrderPage.module.css'
import { useLiveStatus } from './OrdersLayout'
import { isCancellable } from './status'
import { Timeline } from './Timeline'
import { useCancelOrder, useOrder } from './useOrders'

export function OrderPage() {
  const { id = '' } = useParams()
  const order = useOrder(id)
  const live = useLiveStatus()
  const missing = order.error instanceof ApiError && order.error.status === 404

  return (
    <Stack gap="md">
      <Anchor component={Link} to="/orders" size="sm">
        Back to orders
      </Anchor>
      <Page
        title={`Order ${shortId(id)}`}
        intro={order.data && `Placed ${formatMoment(order.data.placedAt)}`}
        aside={<LiveIndicator status={live} />}
      >
        {missing ? (
          <EmptyState title="This order does not exist">
            It may belong to another account, or the link is incomplete.
          </EmptyState>
        ) : (
          <QueryState query={order} what="this order">
            {(data) => <OrderDetails key={data.id} order={data} />}
          </QueryState>
        )}
      </Page>
    </Stack>
  )
}

function OrderDetails({ order }: { order: Order }) {
  const can = useCan()
  const cancel = useCancelOrder(order.id)
  return (
    <div className={classes.columns}>
      <Stack gap="lg" align="flex-start">
        {order.status === 'Rejected' && (
          <Alert color="red" variant="outline" title="We could not fulfil this order" w="100%">
            {order.statusReason ?? 'No reason was given.'}
          </Alert>
        )}
        {cancel.isError && (
          <Alert color="red" variant="outline" title="The order was not cancelled" role="alert" w="100%">
            {errorMessage(cancel.error)}
          </Alert>
        )}
        {order.trackingNumber && (
          <div>
            <Text c="dimmed">Tracking number</Text>
            <div className={`${classes.tracking} wrap`}>{order.trackingNumber}</div>
          </div>
        )}
        <Title order={2}>Progress</Title>
        <Timeline order={order} />
        {isCancellable(order.status) && can(Permission.OrderCancel) && (
          <CancelAction pending={cancel.isPending} onConfirm={() => cancel.mutate()} />
        )}
      </Stack>
      <Slip label="Order contents">
        <Title order={2} mb="xs">
          Contents
        </Title>
        <LineList lines={order.lines} total={order.total} />
        <Title order={3} mt="xl" mb={4}>
          Ship to
        </Title>
        <Address value={order.shipTo} />
        {can(Permission.OrderManage) && (
          <>
            <Title order={3} mt="lg" mb={4}>
              Customer
            </Title>
            <Text className="code wrap">{order.customerId}</Text>
          </>
        )}
        <Title order={3} mt="lg" mb={4}>
          Full order number
        </Title>
        <Text className="code wrap">{order.id}</Text>
      </Slip>
    </div>
  )
}

function CancelAction({ pending, onConfirm }: { pending: boolean; onConfirm: () => void }) {
  const [opened, { open, close }] = useDisclosure(false)
  return (
    <>
      <Button variant="default" onClick={open} loading={pending}>
        Cancel order
      </Button>
      <Modal opened={opened} onClose={close} title="Cancel this order?" centered>
        <Text>Nothing will be shipped. You cannot undo this.</Text>
        <Group justify="flex-end" mt="lg">
          <Button variant="default" onClick={close}>
            Keep order
          </Button>
          <Button
            color="red"
            onClick={() => {
              close()
              onConfirm()
            }}
          >
            Cancel order
          </Button>
        </Group>
      </Modal>
    </>
  )
}
