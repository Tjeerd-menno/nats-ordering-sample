import { Button, Text } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { useState } from 'react'
import { errorMessage } from '../../api/problem'
import type { FulfillmentStatus, FulfillmentTask } from '../../api/types'
import { Permission, useCan } from '../../auth/access'
import { FilterBar } from '../../shared/FilterBar'
import { formatMoment, shortId } from '../../shared/format'
import { Page } from '../../shared/Page'
import { EmptyState, QueryState } from '../../shared/states'
import { PackingSlipDialog } from './PackingSlipDialog'
import classes from './QueuePage.module.css'
import { ShipDialog } from './ShipDialog'
import { usePackTask, useTasks } from './useWarehouse'

export function QueuePage() {
  const tasks = useTasks()
  return (
    <Page title="Work queue" intro="Oldest first. The list refreshes by itself.">
      <QueryState query={tasks} what="the work queue">
        {(data) =>
          data.length === 0 ? (
            <EmptyState title="No work yet">Orders appear here as soon as their stock is reserved.</EmptyState>
          ) : (
            <Queue tasks={data} />
          )
        }
      </QueryState>
    </Page>
  )
}

type Stage = 'pack' | 'ship' | 'closed'

const STAGES: { value: Stage; label: string; statuses: FulfillmentStatus[]; empty: string }[] = [
  { value: 'pack', label: 'To pack', statuses: ['ReadyToPack'], empty: 'Nothing to pack.' },
  { value: 'ship', label: 'To ship', statuses: ['Packed'], empty: 'Nothing is waiting for a carrier.' },
  {
    value: 'closed',
    label: 'Closed',
    statuses: ['Shipped', 'Rejected', 'Cancelled'],
    empty: 'Nothing has been shipped, rejected or cancelled yet.',
  },
]

type Dialog = { kind: 'ship' | 'slip'; task: FulfillmentTask }

const PAGE_SIZE = 50

function Queue({ tasks }: { tasks: FulfillmentTask[] }) {
  const [stage, setStage] = useState<Stage>('pack')
  const [limit, setLimit] = useState(PAGE_SIZE)
  const [dialog, setDialog] = useState<Dialog | null>(null)
  const { statuses, empty } = STAGES.find((option) => option.value === stage)!
  const shown = tasks.filter((task) => statuses.includes(task.status))

  return (
    <div>
      <FilterBar
        label="Show work"
        value={stage}
        onChange={(next) => {
          setStage(next)
          setLimit(PAGE_SIZE)
        }}
        options={STAGES.map(({ value, label, statuses }) => ({
          value,
          label,
          count: tasks.filter((task) => statuses.includes(task.status)).length,
        }))}
      />
      {shown.length === 0 ? (
        <Text c="dimmed" py="xl">
          {empty}
        </Text>
      ) : (
        <ul className={classes.list}>
          {shown.slice(0, limit).map((task) => (
            <TaskRow
              key={task.orderId}
              task={task}
              onShip={() => setDialog({ kind: 'ship', task })}
              onShowSlip={() => setDialog({ kind: 'slip', task })}
            />
          ))}
        </ul>
      )}
      {shown.length > limit && (
        <Button variant="default" mt="lg" onClick={() => setLimit(limit + PAGE_SIZE)}>
          Show {Math.min(PAGE_SIZE, shown.length - limit)} more
        </Button>
      )}
      {dialog?.kind === 'ship' && <ShipDialog task={dialog.task} onClose={() => setDialog(null)} />}
      {dialog?.kind === 'slip' && <PackingSlipDialog orderId={dialog.task.orderId} onClose={() => setDialog(null)} />}
    </div>
  )
}

interface TaskRowProps {
  task: FulfillmentTask
  onShip: () => void
  onShowSlip: () => void
}

function TaskRow({ task, onShip, onShowSlip }: TaskRowProps) {
  const canProcess = useCan()(Permission.FulfillmentProcess)
  const pack = usePackTask()
  const reference = shortId(task.orderId)

  const packNow = () =>
    pack.mutate(task.orderId, {
      onError: (error) =>
        notifications.show({ color: 'red', title: `Order ${reference} was not packed`, message: errorMessage(error) }),
    })

  return (
    <li className={classes.row}>
      <div>
        <div className={classes.reference} title={task.orderId}>
          {reference}
        </div>
        <Text size="sm" c="dimmed">
          {formatMoment(task.createdAt)}
        </Text>
      </div>
      <ul className={classes.picks} aria-label={`Items in order ${reference}`}>
        {task.lines.map((line) => (
          <li key={line.sku}>
            <b>{line.quantity}</b>
            <span>{line.name}</span>
            <span className={`code ${classes.sku}`}>{line.sku}</span>
          </li>
        ))}
      </ul>
      <div className="wrap">
        <Text>{task.shipTo.recipient}</Text>
        <Text size="sm" c="dimmed">
          {task.shipTo.city}, {task.shipTo.country}
        </Text>
        <Outcome task={task} />
      </div>
      <div className={classes.actions}>
        {task.status === 'ReadyToPack' && canProcess && (
          <Button onClick={packNow} loading={pack.isPending} aria-label={`Pack order ${reference}`}>
            Pack
          </Button>
        )}
        {task.status === 'Packed' && canProcess && (
          <Button onClick={onShip} aria-label={`Ship order ${reference}`}>
            Ship
          </Button>
        )}
        {(task.status === 'Packed' || task.status === 'Shipped') && (
          <Button variant="default" onClick={onShowSlip} aria-label={`Packing slip of order ${reference}`}>
            Packing slip
          </Button>
        )}
      </div>
    </li>
  )
}

function Outcome({ task }: { task: FulfillmentTask }) {
  if (task.status === 'Shipped') {
    return (
      <Text size="sm">
        Shipped with {task.carrier}, <span className="code">{task.trackingNumber}</span>
      </Text>
    )
  }
  if (task.status === 'Rejected' || task.status === 'Cancelled') {
    return (
      <Text size="sm" c={task.status === 'Rejected' ? 'var(--shop-bad)' : undefined}>
        {task.status}
        {task.reason && `: ${task.reason}`}
      </Text>
    )
  }
  return null
}
