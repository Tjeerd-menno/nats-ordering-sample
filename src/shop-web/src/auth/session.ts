import { UserManager, WebStorageStateStore, type User } from 'oidc-client-ts'
import { config } from '../config'

export const CALLBACK_PATH = '/auth/callback'
export const SILENT_CALLBACK_PATH = '/auth/silent-callback'

export type SessionState =
  | { status: 'loading' }
  | { status: 'signedOut'; notice: string | null }
  | { status: 'signedIn'; subject: string; name: string }

/** The signed-in session. Access tokens are opaque: they are only ever passed on to the API. */
export interface Session {
  subscribe(listener: () => void): () => void
  getState(): SessionState
  signIn(returnTo: string): Promise<void>
  signOut(): Promise<void>
  accessToken(): string | null
  /** Gets a new access token through the hidden iframe. Null when the issuer wants the user to sign in. */
  renew(): Promise<string | null>
  /** The API no longer accepts the session. */
  expire(): void
}

export function createUserManager(automaticSilentRenew: boolean): UserManager {
  const origin = window.location.origin
  return new UserManager({
    authority: config.oidcAuthority,
    client_id: 'shop-web',
    redirect_uri: origin + CALLBACK_PATH,
    silent_redirect_uri: origin + SILENT_CALLBACK_PATH,
    post_logout_redirect_uri: `${origin}/`,
    response_type: 'code',
    scope: 'openid profile email shop.api',
    automaticSilentRenew,
    userStore: new WebStorageStateStore({ store: window.sessionStorage }),
  })
}

/** Only paths within this app are valid places to return to after signing in. */
export function safeReturnPath(value: unknown): string {
  return typeof value === 'string' && /^\/(?![/\\])/.test(value) && !value.startsWith('/auth/') ? value : '/'
}

const UNREACHABLE = `Could not reach the sign-in service at ${config.oidcAuthority}. Check that it is running and try again.`
const EXPIRED = 'Your session has ended. Sign in again to continue where you left off.'

export function createSession(manager: UserManager): Session {
  const listeners = new Set<() => void>()
  let state: SessionState = { status: 'loading' }
  let user: User | null = null
  let renewal: Promise<string | null> | null = null

  function publish(next: SessionState) {
    state = next
    for (const listener of listeners) listener()
  }

  function adopt(next: User) {
    user = next
    const { sub, name, preferred_username, email } = next.profile
    const displayName = name || preferred_username || email || 'Signed in'
    // A renewed token for the same person changes nothing on screen.
    if (state.status === 'signedIn' && state.subject === sub && state.name === displayName) return
    publish({ status: 'signedIn', subject: sub, name: displayName })
  }

  function close(notice: string | null) {
    user = null
    publish({ status: 'signedOut', notice })
  }

  function accessToken() {
    return user && !user.expired ? user.access_token : null
  }

  function renew() {
    renewal ??= manager
      .signinSilent()
      .then((renewed) => {
        if (!renewed) return null
        adopt(renewed)
        return renewed.access_token
      })
      .catch(() => null)
      .finally(() => {
        renewal = null
      })
    return renewal
  }

  function expire() {
    if (state.status === 'signedOut') return
    close(EXPIRED)
    void manager.removeUser()
  }

  async function start() {
    if (window.location.pathname === CALLBACK_PATH) {
      try {
        const signedIn = await manager.signinRedirectCallback()
        window.history.replaceState(null, '', safeReturnPath(signedIn.state))
        adopt(signedIn)
      } catch {
        window.history.replaceState(null, '', '/')
        close('Sign-in did not complete. Try again.')
      }
      return
    }

    const stored = await manager.getUser()
    if (!stored) close(null)
    else if (!stored.expired) adopt(stored)
    else if (!(await renew())) expire()
  }

  // Renewals are followed only once the start-up state is known: completing a sign-in also raises
  // "user loaded", and adopting it then would show the app before the callback URL is replaced.
  void start()
    .catch(() => close(null))
    .then(() => {
      manager.events.addUserLoaded(adopt)
      manager.events.addAccessTokenExpired(() => {
        void renew().then((token) => {
          if (!token) expire()
        })
      })
    })

  return {
    subscribe(listener) {
      listeners.add(listener)
      return () => listeners.delete(listener)
    },
    getState: () => state,
    async signIn(returnTo) {
      try {
        await manager.signinRedirect({ state: returnTo })
      } catch {
        close(UNREACHABLE)
      }
    },
    async signOut() {
      try {
        await manager.signoutRedirect()
      } catch {
        await manager.removeUser()
        close('You are signed out here, but the sign-in service could not be reached to end your session there.')
      }
    },
    accessToken,
    renew,
    expire,
  }
}
