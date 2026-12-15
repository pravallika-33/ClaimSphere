import { useNavigate, Link } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { BellIcon, ClaimSphereLogoIcon } from '../../components/icons'
import { useUnreadMessages } from '../../api/messages'
import './CustomerHeader.css'

export default function CustomerHeader() {
  const { user, logout } = useAuth()
  const navigate = useNavigate()

  async function handleSignOut() {
    await logout()
    navigate('/login')
  }

  const unread = useUnreadMessages()
  const firstName = user?.displayName?.split(' ')[0] ?? ''
  const initial = firstName ? firstName[0].toUpperCase() : '?'

  return (
    <header className="customer-header">
      <div className="customer-header-brand">
        <ClaimSphereLogoIcon className="customer-header-logo" />
        <div>
          <span className="customer-header-title">ClaimSphere</span>
          <p className="customer-header-tagline">Claims. People. Progress.</p>
        </div>
      </div>

      <div className="customer-header-actions">
        {user && (
          <div className="customer-header-greeting">
            <span className="customer-header-hello">Hello, {firstName}!</span>
            <Link to="/customer/messages" className="customer-header-bell" aria-label={unread ? `Messages, ${unread} unread` : 'Messages'}>
              <BellIcon />
              {unread > 0 && <span className="customer-header-count">{unread > 99 ? '99+' : unread}</span>}
            </Link>
            <Link to="/customer/profile" className="customer-header-avatar" aria-label="Profile / Account">
              {initial}
            </Link>
          </div>
        )}
        <button type="button" className="customer-header-signout" onClick={handleSignOut}>
          Sign Out
        </button>
      </div>
    </header>
  )
}
