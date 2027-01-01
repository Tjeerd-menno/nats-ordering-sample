import { Group, Stack, Text, Title } from '@mantine/core'
import { useDocumentTitle } from '@mantine/hooks'
import type { ReactNode } from 'react'

interface PageProps {
  title: string
  intro?: ReactNode
  aside?: ReactNode
  children: ReactNode
}

export function Page({ title, intro, aside, children }: PageProps) {
  useDocumentTitle(`${title} - Dockside`)
  return (
    <Stack gap="xl">
      <Group justify="space-between" align="flex-end" gap="md">
        <Stack gap={4}>
          <Title order={1}>{title}</Title>
          {intro && (
            <Text c="dimmed" component="div">
              {intro}
            </Text>
          )}
        </Stack>
        {aside}
      </Group>
      {children}
    </Stack>
  )
}
