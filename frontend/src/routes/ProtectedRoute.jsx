import { Navigate, Outlet } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { ROLE_HOME } from './roleHome'

export default function ProtectedRoute({ allowedRoles }) {
  const { user, isLoading } = useAuth()

  // Render nothing (not a redirect) while /api/auth/me is still resolving on
  // mount/refresh — otherwise an already-logged-in user would flash a redirect
  // to /login before the cookie-backed session is confirmed.
  if (isLoading) {
    return null
  }

  if (user === null) {
    return <Navigate to="/login" replace />
  }

  if (!allowedRoles.includes(user.role)) {
    return <Navigate to={ROLE_HOME[user.role] ?? '/login'} replace />
  }

  return <Outlet />
}
