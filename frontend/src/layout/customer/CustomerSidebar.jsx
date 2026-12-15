import { NavLink } from 'react-router-dom'
import { useUnreadMessages } from '../../api/messages'
import './CustomerSidebar.css'

const NAV_ITEMS = [
  { label: 'Dashboard', path: '/customer' },
  { label: 'Messages', path: '/customer/messages', counted: true },
  { label: 'Profile', path: '/customer/profile' },
]

export default function CustomerSidebar() {
  const unread = useUnreadMessages()
  return (
    <aside className="customer-sidebar">
      <nav className="customer-sidebar-links">
        {NAV_ITEMS.map((item) => (
          <NavLink
            key={item.path}
            to={item.path}
            end={item.path === '/customer'}
            className={({ isActive }) =>
              isActive ? 'customer-sidebar-link customer-sidebar-link-active' : 'customer-sidebar-link'
            }
          >
            {item.label}
            {item.counted && unread > 0 && <span className="customer-sidebar-count">{unread}</span>}
          </NavLink>
        ))}
      </nav>

      <div className="customer-sidebar-footer">
        <p className="customer-sidebar-footer-title">ClaimSphere</p>
        <p className="customer-sidebar-footer-subtext">Insurance Claims</p>
        <p className="customer-sidebar-footer-subtext">&copy; {new Date().getFullYear()}</p>
      </div>
    </aside>
  )
}
