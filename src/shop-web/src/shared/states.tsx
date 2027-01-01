import { Alert, Button, Center, Group, Loader, Skeleton, Stack, Text, Title, VisuallyHidden } from '@mantine/core'
import type { UseQueryResult } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { errorMessage } from '../api/problem'

export function PageLoader({ label }: { label: string }) {
  return (
    <Center mih="60vh" role="status">
      <Group gap="sm">
        <Loader size="sm" />
        <Text c="dimmed">{label}</Text>
      </Group>
    </Center>
  )
}

interface LoadErrorProps {
  error: unknown
  onRetry: () => void
  /** What could not be loaded, as in "Could not load {what}". */
  what: string
}

export function LoadError({ error, onRetry, what }: LoadErrorProps) {
  return (
    <Alert color="red" variant="outline" title={`Could not load ${what}`} role="alert" maw={560}>
      <Stack align="flex-start" gap="sm">
        <Text size="sm">{errorMessage(error)}</Text>
        <Button size="xs" variant="default" onClick={onRetry}>
          Try again
        </Button>
      </Stack>
    </Alert>
  )
}

export function EmptyState({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <Stack align="flex-start" gap="xs" py="xl" maw={480}>
      <Title order={2}>{title}</Title>
      {children && <Text c="dimmed">{children}</Text>}
      {action}
    </Stack>
  )
}

interface QueryStateProps<T> {
  query: UseQueryResult<T>
  what: string
  children: (data: T) => ReactNode
}

/** Loading, error and stale handling around data that is on screen. */
export function QueryState<T>({ query, what, children }: QueryStateProps<T>) {
  const retry = () => void query.refetch()
  if (query.isPending) {
    return (
      <Stack gap="md" role="status">
        <VisuallyHidden>Loading {what}</VisuallyHidden>
        {[0, 1, 2, 3].map((row) => (
          <Skeleton key={row} height={56} />
        ))}
      </Stack>
    )
  }
  if (query.data === undefined) return <LoadError error={query.error} onRetry={retry} what={what} />
  return (
    <>
      {query.isError && (
        <Text size="sm" c="var(--shop-pending)" role="status" mb="sm">
          Could not refresh {what}. This is the last known state. {errorMessage(query.error)}
        </Text>
      )}
      {children(query.data)}
    </>
  )
}
