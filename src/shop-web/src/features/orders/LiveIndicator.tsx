import type { LiveStatus } from '../../live/orderStream'
import classes from './LiveIndicator.module.css'

const TEXT: Record<LiveStatus, string> = {
  connecting: 'Connecting',
  live: 'Live',
  reconnecting: 'Reconnecting',
  off: 'Not live',
}

export function LiveIndicator({ status }: { status: LiveStatus }) {
  return (
    <span className={classes.root} data-status={status} role="status">
      <span className={classes.dot} aria-hidden="true" />
      {TEXT[status]}
    </span>
  )
}
