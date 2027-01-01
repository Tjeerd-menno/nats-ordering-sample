import { Text } from '@mantine/core'
import type { Order } from '../../api/types'
import { formatMoment } from '../../shared/format'
import { isStopped, ROUTE, STATUS_TEXT } from './status'
import classes from './Timeline.module.css'

/** What happened so far, followed by the stages that are still to come. */
export function Timeline({ order }: { order: Order }) {
  const ahead = isStopped(order.status) ? [] : ROUTE.slice(ROUTE.indexOf(order.status) + 1)
  return (
    <ol className={classes.timeline} aria-label="Progress">
      {order.history.map((entry, index) => (
        <li
          key={`${entry.status}-${entry.at}`}
          className={classes.step}
          data-state={isStopped(entry.status) ? 'stopped' : 'done'}
          aria-current={index === order.history.length - 1 ? 'step' : undefined}
        >
          <Text span fw={600}>
            {entry.status}
          </Text>
          <Text span c="dimmed" size="sm">
            {formatMoment(entry.at)}
          </Text>
          {entry.note && (
            <Text span size="sm" className={`${classes.note} wrap`}>
              {entry.note}
            </Text>
          )}
        </li>
      ))}
      {ahead.map((status, index) => (
        <li key={status} className={classes.step} data-state="ahead">
          <Text span c="dimmed">
            {status}
          </Text>
          {index === 0 && (
            <Text span c="dimmed" size="sm" className={classes.note}>
              {STATUS_TEXT[order.status]}
            </Text>
          )}
        </li>
      ))}
    </ol>
  )
}
