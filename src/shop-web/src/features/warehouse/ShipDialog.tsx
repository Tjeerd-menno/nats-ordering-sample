import { Alert, Button, Group, Modal, Radio, Stack, Text } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { useState, type FormEvent } from 'react'
import { errorMessage } from '../../api/problem'
import type { FulfillmentTask } from '../../api/types'
import { shortId } from '../../shared/format'
import { useShipTask } from './useWarehouse'

const CARRIERS = ['DHL', 'DPD', 'PostNL', 'UPS']

export function ShipDialog({ task, onClose }: { task: FulfillmentTask; onClose: () => void }) {
  const [carrier, setCarrier] = useState(CARRIERS[0]!)
  const ship = useShipTask()
  const reference = shortId(task.orderId)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    ship.mutate(
      { orderId: task.orderId, carrier },
      {
        onSuccess: (shipped) => {
          onClose()
          notifications.show({
            title: `Order ${reference} shipped`,
            message: `${shipped.carrier}, tracking number ${shipped.trackingNumber}`,
          })
        },
      },
    )
  }

  return (
    <Modal opened onClose={onClose} title={`Ship order ${reference}`} centered>
      <form onSubmit={submit}>
        <Stack gap="lg">
          <Text>
            To {task.shipTo.recipient} in {task.shipTo.city}, {task.shipTo.country}.
          </Text>
          <Radio.Group label="Carrier" value={carrier} onChange={setCarrier}>
            <Stack gap="xs" mt="xs">
              {CARRIERS.map((name) => (
                <Radio key={name} value={name} label={name} />
              ))}
            </Stack>
          </Radio.Group>
          {ship.isError && (
            <Alert color="red" variant="outline" title="The order was not shipped" role="alert">
              {errorMessage(ship.error)}
            </Alert>
          )}
          <Group justify="flex-end">
            <Button variant="default" onClick={onClose}>
              Not yet
            </Button>
            <Button type="submit" loading={ship.isPending}>
              Ship order
            </Button>
          </Group>
        </Stack>
      </form>
    </Modal>
  )
}
