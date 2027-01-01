import { authorizedFetch } from '../api/http'
import { ApiError } from '../api/problem'
import type { Order } from '../api/types'
import { createSseParser } from './sse'

export type LiveStatus = 'connecting' | 'live' | 'reconnecting' | 'off'

interface OrderStreamOptions {
  signal: AbortSignal
  onStatus: (status: LiveStatus) => void
  /** The stream is open. Anything that happened before this moment has to be read over HTTP. */
  onOpen: () => void
  onOrder: (order: Order) => void
}

// The API sends a keep-alive every 15 s, so this much silence means the connection is dead.
const SILENCE_LIMIT_MS = 40_000
const MAX_DELAY_MS = 15_000
const STABLE_AFTER_MS = 10_000

/** Follows the live order stream until the signal aborts, reconnecting with exponential backoff. */
export async function followOrders({ signal, onStatus, onOpen, onOrder }: OrderStreamOptions): Promise<void> {
  let failures = 0
  onStatus('connecting')

  while (!signal.aborted) {
    let openedAt = Infinity
    try {
      await readStream(signal, onOrder, () => {
        openedAt = Date.now()
        onStatus('live')
        onOpen()
      })
    } catch (error) {
      if (signal.aborted) return
      if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
        onStatus('off')
        return
      }
    }
    if (signal.aborted) return
    if (Date.now() - openedAt > STABLE_AFTER_MS) failures = 0
    onStatus('reconnecting')
    await pause(Math.min(MAX_DELAY_MS, 1000 * 2 ** failures) * (0.75 + Math.random() / 2), signal)
    failures += 1
  }
}

async function readStream(signal: AbortSignal, onOrder: (order: Order) => void, onOpen: () => void) {
  const silence = new AbortController()
  let timer: ReturnType<typeof setTimeout> | undefined
  const heard = () => {
    clearTimeout(timer)
    timer = setTimeout(() => silence.abort(), SILENCE_LIMIT_MS)
  }

  heard()
  try {
    const response = await authorizedFetch('/api/ordering/orders/live', {
      signal: AbortSignal.any([signal, silence.signal]),
      headers: { Accept: 'text/event-stream' },
      cache: 'no-store',
    })
    if (!response.body) return
    onOpen()

    const parse = createSseParser((data) => onOrder(JSON.parse(data) as Order))
    const decoder = new TextDecoder()
    const reader = response.body.getReader()
    for (;;) {
      const { done, value } = await reader.read()
      if (done) return
      heard()
      parse(decoder.decode(value, { stream: true }))
    }
  } finally {
    clearTimeout(timer)
  }
}

function pause(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve) => {
    const finish = () => {
      clearTimeout(timer)
      signal.removeEventListener('abort', finish)
      resolve()
    }
    const timer = setTimeout(finish, ms)
    signal.addEventListener('abort', finish)
  })
}
