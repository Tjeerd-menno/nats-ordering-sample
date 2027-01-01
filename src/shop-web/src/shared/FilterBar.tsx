import { UnstyledButton } from '@mantine/core'
import classes from './FilterBar.module.css'

interface FilterBarProps<T extends string> {
  label: string
  options: { value: T; label: string; count: number }[]
  value: T
  onChange: (value: T) => void
}

export function FilterBar<T extends string>({ label, options, value, onChange }: FilterBarProps<T>) {
  return (
    <div role="group" aria-label={label} className={classes.bar}>
      {options.map((option) => (
        <UnstyledButton
          key={option.value}
          className={classes.option}
          aria-pressed={option.value === value}
          onClick={() => onChange(option.value)}
        >
          {option.label}
          <span className={classes.count}>{option.count}</span>
        </UnstyledButton>
      ))}
    </div>
  )
}
