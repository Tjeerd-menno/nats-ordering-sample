import { Outlet } from 'react-router-dom'
import { useCan, type Permission } from '../auth/access'
import { PageNotAllowed } from './Notices'

export function Require({ permission }: { permission: Permission }) {
  const can = useCan()
  return can(permission) ? <Outlet /> : <PageNotAllowed />
}
