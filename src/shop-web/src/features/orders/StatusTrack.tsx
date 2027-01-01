import type { OrderStatus } from '../../api/types'
import classes from './StatusTrack.module.css'
import { isStopped, ROUTE } from './status'

/** Status in words above the four stages of the route, filled up to where the order is. */
export function StatusTrack({ status }: { status: OrderStatus }) {
  const stopped = isStopped(status)
  const reached = ROUTE.indexOf(status)
  return (
    <div className={classes.root} data-status={status}>
      <span className={classes.label}>{status}</span>
      <span className={classes.track} aria-hidden="true">
        {ROUTE.map((stage, index) => (
          <span key={stage} data-done={(!stopped && index <= reached) || undefined} />
        ))}
      </span>
    </div>
  )
}
