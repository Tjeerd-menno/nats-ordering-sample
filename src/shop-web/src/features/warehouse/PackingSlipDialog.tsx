import { Modal } from '@mantine/core'
import { shortId } from '../../shared/format'
import { QueryState } from '../../shared/states'
import classes from './PackingSlipDialog.module.css'
import { usePackingSlip } from './useWarehouse'

export function PackingSlipDialog({ orderId, onClose }: { orderId: string; onClose: () => void }) {
  const slip = usePackingSlip(orderId)
  return (
    <Modal opened onClose={onClose} title={`Packing slip of order ${shortId(orderId)}`} centered size="lg">
      <QueryState query={slip} what="the packing slip">
        {(text) => (
          <pre className={classes.slip} tabIndex={0}>
            {text}
          </pre>
        )}
      </QueryState>
    </Modal>
  )
}
