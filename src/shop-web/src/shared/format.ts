// The contracts carry no currency; the sample shop sells in euros.
const money = new Intl.NumberFormat('en-IE', { style: 'currency', currency: 'EUR' })
const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' })
const dayAndTime = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
})

export const formatMoney = (amount: number) => money.format(amount)

/** Time only for today, otherwise with the day. */
export function formatMoment(value: string): string {
  const date = new Date(value)
  return date.toDateString() === new Date().toDateString() ? time.format(date) : dayAndTime.format(date)
}

/** Short reference for long generated ids. The end is used because time-ordered ids share their start. */
export function shortId(id: string): string {
  const compact = id.replaceAll('-', '')
  return compact.length > 12 ? compact.slice(-8).toUpperCase() : id
}

export const countOf = (count: number, singular: string, plural = `${singular}s`) =>
  `${count} ${count === 1 ? singular : plural}`
