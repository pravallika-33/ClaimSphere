import { useNavigate, Link } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { ClaimSphereLogoIcon } from '../../components/icons'
import './AdjusterHeader.css'

// The same header serves the admin, who has no profile page (profilePath null).
export default function AdjusterHeader({ profilePath = '/adjuster/profile' }) {
  const { user, logout } = useAuth()
  const navigate = useNavigate()

  async function handleSignOut() {
    await logout()
    navigate('/login')
  }

  const firstName = user?.displayName?.split(' ')[0] ?? ''
  const initials = user?.displayName
    ? user.displayName
        .split(' ')
        .map((part) => part[0])
        .join('')
        .slice(0, 2)
        .toUpperCase()
    : '?'

  return (
    <header className="adjuster-header">
      <div className="adjuster-header-brand">
        <ClaimSphereLogoIcon className="adjuster-header-logo" />
        <div>
          <span className="adjuster-header-title">ClaimSphere</span>
          <span className="adjuster-header-tagline">Claims. People. Progress.</span>
        </div>
      </div>

      <div className="adjuster-header-actions">
        {user && <span className="adjuster-header-greeting">Hi, {firstName}!</span>}

        {profilePath ? (
          <Link to={profilePath} className="adjuster-header-profile-link">
            <span className="adjuster-header-avatar">{initials}</span>
            <span>Profile</span>
          </Link>
        ) : (
          <span className="adjuster-header-avatar">{initials}</span>
        )}

        <button type="button" className="adjuster-header-signout" onClick={handleSignOut}>
          Sign Out
        </button>
      </div>
    </header>
  )
}
