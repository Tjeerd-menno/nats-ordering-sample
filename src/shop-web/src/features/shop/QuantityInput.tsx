import { ActionIcon } from '@mantine/core'
import { IconMinus, IconPlus } from '@tabler/icons-react'
import { useState } from 'react'
import { MAX_QUANTITY } from './cart'
import classes from './QuantityInput.module.css'

interface QuantityInputProps {
  name: string
  value: number
  onChange: (quantity: number) => void
}

export function QuantityInput({ name, value, onChange }: QuantityInputProps) {
  // Holds what is being typed, so an emptied field does not turn into 0 under the cursor.
  const [draft, setDraft] = useState<string | null>(null)

  const type = (text: string) => {
    const digits = text.replace(/\D/g, '').slice(0, 3)
    setDraft(digits)
    if (digits !== '') onChange(Number(digits))
  }

  return (
    <div className={classes.root} role="group" aria-label={`Quantity of ${name}`}>
      <ActionIcon
        variant="subtle"
        color="gray"
        size={38}
        aria-label={`One ${name} less`}
        aria-disabled={value === 0}
        data-disabled={value === 0 || undefined}
        onClick={() => value > 0 && onChange(value - 1)}
      >
        <IconMinus size={16} aria-hidden />
      </ActionIcon>
      <input
        className={classes.input}
        inputMode="numeric"
        aria-label={`${name}, quantity`}
        data-empty={value === 0 || undefined}
        value={draft ?? value}
        onFocus={(event) => event.target.select()}
        onChange={(event) => type(event.target.value)}
        onBlur={() => setDraft(null)}
      />
      <ActionIcon
        variant="subtle"
        color="gray"
        size={38}
        aria-label={`One ${name} more`}
        disabled={value >= MAX_QUANTITY}
        onClick={() => onChange(value + 1)}
      >
        <IconPlus size={16} aria-hidden />
      </ActionIcon>
    </div>
  )
}
