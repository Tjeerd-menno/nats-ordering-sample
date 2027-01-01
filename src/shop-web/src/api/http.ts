import type { Session } from '../auth/session'
import { ApiError } from './problem'

type TokenSource = Pick<Session, 'accessToken' | 'renew' | 'expire'>

let tokens: TokenSource | null = null

export function setTokenSource(source: TokenSource) {
  tokens = source
}

/**
 * Sends a request with the access token. A 401 renews the token once and repeats the request, which is
 * safe for writes because the API rejected the first attempt before handling it. If that fails too the
 * session ends, so a misconfigured API cannot cause a redirect loop.
 */
export async function authorizedFetch(path: string, init: RequestInit = {}): Promise<Response> {
  if (!tokens) throw new Error('setTokenSource was not called')

  const send = (token: string) =>
    fetch(path, { ...init, headers: { ...init.headers, Authorization: `Bearer ${token}` } })

  const first = tokens.accessToken() ?? (await tokens.renew())
  let response = first ? await send(first) : null

  if (first && response?.status === 401) {
    // Another request may have renewed the token while this one was under way.
    const current = tokens.accessToken()
    const next = current && current !== first ? current : await tokens.renew()
    response = next ? await send(next) : null
  }

  if (!response || response.status === 401) {
    tokens.expire()
    throw new ApiError(401)
  }
  if (!response.ok) throw await ApiError.from(response)
  return response
}

async function sendJson<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await authorizedFetch(path, {
    method,
    signal,
    headers: {
      Accept: 'application/json',
      ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  return (await response.json()) as T
}

export const http = {
  get: <T>(path: string, signal?: AbortSignal) => sendJson<T>('GET', path, undefined, signal),
  post: <T>(path: string, body?: unknown) => sendJson<T>('POST', path, body),
  getText: async (path: string) => (await authorizedFetch(path, { headers: { Accept: 'text/plain' } })).text(),
}
