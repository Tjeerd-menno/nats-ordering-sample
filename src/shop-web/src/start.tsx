import '@mantine/core/styles.css'
import '@mantine/notifications/styles.css'
import './styles.css'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { setTokenSource } from './api/http'
import { App } from './App'
import type { Session } from './auth/session'

export function start(session: Session) {
  setTokenSource(session)
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <App session={session} />
    </StrictMode>,
  )
}
