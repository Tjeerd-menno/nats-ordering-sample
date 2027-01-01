import { Group, Text } from '@mantine/core'

export function Brand() {
  return (
    <Group gap={10} wrap="nowrap">
      <svg width="26" height="26" viewBox="0 0 32 32" aria-hidden="true">
        <rect width="32" height="32" rx="5" fill="#1f634c" />
        <path d="M7 10h11v3H7zM7 16h18v3H7zM7 22h8v3H7z" fill="#fff" />
        <circle cx="23" cy="11.5" r="2.5" fill="#e2b35a" />
      </svg>
      <Text span ff="var(--shop-label-font)" fw={600} fz={21} lh={1}>
        Dockside
      </Text>
    </Group>
  )
}
