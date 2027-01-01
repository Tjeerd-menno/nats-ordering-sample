import { Button, Text } from '@mantine/core'
import { Link } from 'react-router-dom'
import { useSession } from '../auth/session-context'
import { Page } from '../shared/Page'

const home = (
  <div>
    <Button component={Link} to="/" variant="default">
      Go to the start page
    </Button>
  </div>
)

export function NoAccess() {
  const session = useSession()
  return (
    <Page title="No access to the shop">
      <Text maw={560}>
        You are signed in, but your account has no shop role. Ask an administrator to assign one in OpenIdentityStack, then
        sign in again.
      </Text>
      <div>
        <Button onClick={() => void session.signOut()}>Sign out</Button>
      </div>
    </Page>
  )
}

export function PageNotAllowed() {
  return (
    <Page title="You cannot open this page">
      <Text maw={560}>Your role does not include it.</Text>
      {home}
    </Page>
  )
}

export function NotFound() {
  return (
    <Page title="Page not found">
      <Text maw={560}>There is nothing at this address.</Text>
      {home}
    </Page>
  )
}
