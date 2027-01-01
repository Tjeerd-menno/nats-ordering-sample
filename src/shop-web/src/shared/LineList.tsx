import type { OrderLine } from '../api/types'
import { formatMoney } from './format'
import classes from './LineList.module.css'

/** Order lines as on a receipt, with the total at the bottom. */
export function LineList({ lines, total }: { lines: OrderLine[]; total: number }) {
  return (
    <div>
      <ul className={classes.lines}>
        {lines.map((line) => (
          <li key={line.sku} className={classes.line}>
            <span className={classes.quantity}>{line.quantity} ×</span>
            <span>{line.name}</span>
            <span>{formatMoney(line.quantity * line.unitPrice)}</span>
          </li>
        ))}
      </ul>
      <div className={classes.total}>
        <span>Total</span>
        <span>{formatMoney(total)}</span>
      </div>
    </div>
  )
}
