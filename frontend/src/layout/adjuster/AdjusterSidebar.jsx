import { NavLink } from 'react-router-dom'
import { HomeIcon, DocumentIcon } from '../../components/icons'
import './AdjusterSidebar.css'

const NAV_ITEMS = [
  { label: 'Dashboard', path: '/adjuster', icon: HomeIcon, end: true },
  { label: 'Claims', path: '/adjuster/claims', icon: DocumentIcon },
]

// The same sidebar serves the admin, with its own items.
export default function AdjusterSidebar({ items = NAV_ITEMS }) {
  return (
    <aside className="adjuster-sidebar">
      <nav className="adjuster-sidebar-nav">
        {items.map(({ label, path, icon: Icon, end }) => (
          <NavLink
            key={path}
            to={path}
            end={end}
            className={({ isActive }) =>
              isActive ? 'adjuster-sidebar-link adjuster-sidebar-link-active' : 'adjuster-sidebar-link'
            }
          >
            <Icon />
            {label}
          </NavLink>
        ))}
      </nav>

      <div className="adjuster-sidebar-footer">
        <p>ClaimSphere</p>
        <p>Insurance Claims</p>
        <p>© {new Date().getFullYear()}</p>
      </div>
    </aside>
  )
}
