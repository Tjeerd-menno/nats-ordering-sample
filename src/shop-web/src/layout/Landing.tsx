import { Alert, Button, Text, Title } from '@mantine/core'
import { useState } from 'react'
import { useLocation } from 'react-router-dom'
import { useSession } from '../auth/session-context'
import { Brand } from './Brand'
import classes from './Landing.module.css'

export function Landing({ notice }: { notice: string | null }) {
  const session = useSession()
  const location = useLocation()
  const [busy, setBusy] = useState(false)

  const signIn = async () => {
    setBusy(true)
    await session.signIn(location.pathname + location.search)
    setBusy(false)
  }

  return (
    <div className={classes.page}>
      <main className={classes.intro}>
        <Brand />
        <div className={classes.copy}>
          <Title order={1} className={classes.title}>
            Goods for the desk and the road
          </Title>
          <Text size="lg" c="dimmed" maw="34rem">
            Place an order and follow it from our shelves to your door. Warehouse staff sign in here too.
          </Text>
          {notice && (
            <Alert variant="outline" color="pine" role="status" maw="34rem">
              {notice}
            </Alert>
          )}
          <Button size="md" onClick={() => void signIn()} loading={busy}>
            Sign in
          </Button>
        </div>
      </main>
      <div className={classes.scene} aria-hidden="true">
        <div className={classes.label}>
          <div className={classes.from}>
            <span>Dockside</span>
            <span>Bay 4</span>
          </div>
          <div className={classes.to}>
            <small>Ship to</small>
            You
          </div>
          <ol className={classes.route}>
            <li>Placed</li>
            <li>Accepted</li>
            <li>Packed</li>
            <li>Shipped</li>
          </ol>
          <div className={classes.bars} />
        </div>
      </div>
    </div>
  )
}
