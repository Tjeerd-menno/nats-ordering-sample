import { render } from '@testing-library/react'
import { setTokenSource } from './api/http'
import { App } from './App'
import type { Session, SessionState } from './auth/session'

export function fakeSession(overrides: Partial<Session> = {}): Session {
  let state: SessionState = { status: 'signedIn', subject: 'customer-1', name: 'Carla Customer' }
  const listeners = new Set<() => void>()
  return {
    subscribe: (listener) => {
      listeners.add(listener)
      return () => listeners.delete(listener)
    },
    getState: () => state,
    signIn: async () => {},
    signOut: async () => {},
    accessToken: () => 'opaque-token',
    renew: async () => null,
    expire: () => {
      state = { status: 'signedOut', notice: 'Your session has ended.' }
      listeners.forEach((listener) => listener())
    },
    ...overrides,
  }
}

export function renderApp(path: string, session = fakeSession()) {
  window.history.replaceState(null, '', path)
  setTokenSource(session)
  return render(<App session={session} />)
}
