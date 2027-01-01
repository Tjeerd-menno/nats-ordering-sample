import { Menu, UnstyledButton, useMantineColorScheme, type MantineColorScheme } from '@mantine/core'
import { IconCheck, IconChevronDown, IconExternalLink } from '@tabler/icons-react'
import { useEffect, useRef, type ReactNode } from 'react'
import { Link, NavLink, useLocation, useNavigationType } from 'react-router-dom'
import { Permission, useCan } from '../auth/access'
import { useSession } from '../auth/session-context'
import { config } from '../config'
import classes from './AppLayout.module.css'
import { Brand } from './Brand'

const PAGES = [
  { to: '/shop', label: 'Shop', permission: Permission.OrderRead },
  { to: '/orders', label: 'Orders', permission: Permission.OrderRead },
  { to: '/warehouse/queue', label: 'Queue', permission: Permission.FulfillmentRead },
  { to: '/warehouse/stock', label: 'Stock', permission: Permission.InventoryRead },
]

export function AppLayout({ name, children }: { name: string; children: ReactNode }) {
  const can = useCan()
  const pages = PAGES.filter((page) => can(page.permission))
  const main = useFocusOnNavigation()

  return (
    <>
      <a href="#main" className={classes.skip}>
        Skip to content
      </a>
      <header className={classes.header}>
        <div className={classes.bar}>
          <Link to="/" className={classes.brand}>
            <Brand />
          </Link>
          {pages.length > 0 ? (
            <nav className={classes.nav} aria-label="Main">
              {pages.map((page) => (
                <NavLink key={page.to} to={page.to} className={classes.link}>
                  {page.label}
                </NavLink>
              ))}
            </nav>
          ) : (
            <span className={classes.spacer} />
          )}
          <a href={config.natsManagerUrl} className={classes.external}>
            NATS Manager
            <IconExternalLink size={14} aria-hidden />
          </a>
          <UserMenu name={name} />
        </div>
      </header>
      <main id="main" ref={main} tabIndex={-1} className={classes.main}>
        {children}
      </main>
    </>
  )
}

const SCHEMES: { value: MantineColorScheme; label: string }[] = [
  { value: 'light', label: 'Light' },
  { value: 'dark', label: 'Dark' },
  { value: 'auto', label: 'Same as device' },
]

function UserMenu({ name }: { name: string }) {
  const session = useSession()
  const { colorScheme, setColorScheme } = useMantineColorScheme()
  return (
    <Menu position="bottom-end" width={200}>
      <Menu.Target>
        <UnstyledButton className={classes.user}>
          <span className={classes.userName}>{name}</span>
          <IconChevronDown size={16} aria-hidden />
        </UnstyledButton>
      </Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>Appearance</Menu.Label>
        {SCHEMES.map((scheme) => (
          <Menu.Item
            key={scheme.value}
            role="menuitemradio"
            aria-checked={colorScheme === scheme.value}
            rightSection={colorScheme === scheme.value && <IconCheck size={16} aria-hidden />}
            onClick={() => setColorScheme(scheme.value)}
          >
            {scheme.label}
          </Menu.Item>
        ))}
        <Menu.Divider />
        <Menu.Item component="a" href={config.natsManagerUrl} hiddenFrom="sm">
          NATS Manager
        </Menu.Item>
        <Menu.Item onClick={() => void session.signOut()}>Sign out</Menu.Item>
      </Menu.Dropdown>
    </Menu>
  )
}

/** Moves focus to the new page after a navigation, so keyboard and screen reader users start there. */
function useFocusOnNavigation() {
  const { pathname } = useLocation()
  const type = useNavigationType()
  const main = useRef<HTMLElement>(null)
  const previous = useRef(pathname)

  useEffect(() => {
    if (previous.current === pathname) return
    previous.current = pathname
    main.current?.focus({ preventScroll: true })
    if (type !== 'POP') window.scrollTo(0, 0)
  }, [pathname, type])

  return main
}
