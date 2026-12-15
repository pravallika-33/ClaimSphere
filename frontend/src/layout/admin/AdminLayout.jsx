import AdjusterLayout from '../adjuster/AdjusterLayout'
import { HomeIcon, ContactCircleIcon, ShieldIcon, DocumentIcon } from '../../components/icons'

const ADMIN_NAV = [
  { label: 'Dashboard', path: '/admin', icon: HomeIcon, end: true },
  { label: 'Employees', path: '/admin/employees', icon: ContactCircleIcon },
  { label: 'Policies', path: '/admin/policies', icon: ShieldIcon },
  { label: 'Loss runs', path: '/admin/loss-runs', icon: DocumentIcon },
]

// The admin pages share the adjusters' frame: header, sidebar and gradient background.
export default function AdminLayout() {
  return <AdjusterLayout navItems={ADMIN_NAV} profilePath={null} />
}
