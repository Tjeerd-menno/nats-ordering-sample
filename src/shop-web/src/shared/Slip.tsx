import { Box, type BoxProps } from '@mantine/core'
import type { ReactNode } from 'react'
import classes from './Slip.module.css'

export function Slip({ children, label, ...box }: BoxProps & { children: ReactNode; label?: string }) {
  return (
    <Box component="section" aria-label={label} className={classes.slip} {...box}>
      {children}
    </Box>
  )
}
