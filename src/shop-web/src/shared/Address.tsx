import type { ShippingAddress } from '../api/types'

export function Address({ value }: { value: ShippingAddress }) {
  return (
    <address style={{ fontStyle: 'normal' }} className="wrap">
      {value.recipient}
      <br />
      {value.street}
      <br />
      {value.postalCode} {value.city}
      <br />
      {value.country}
    </address>
  )
}
