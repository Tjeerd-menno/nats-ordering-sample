import { createSession, createUserManager, SILENT_CALLBACK_PATH } from './auth/session'

if (window.location.pathname === SILENT_CALLBACK_PATH) {
  // Runs inside the hidden renewal iframe: hand the response to the parent window and render nothing.
  createUserManager(false)
    .signinSilentCallback()
    .catch((error: unknown) => console.error('Silent sign-in failed', error))
} else {
  const session = createSession(createUserManager(true))
  void import('./start').then(({ start }) => start(session))
}
