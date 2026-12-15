import { useState } from 'react'
import { useNavigate, Link } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { ROLE_HOME } from '../routes/roleHome'
import { SESSION_IDLE_MINUTES } from '../api/config'
import useEscapeToClose from '../utils/useEscapeToClose'
import './LoginModal.css'

export default function LoginModal({ onClose, portal = 'Customer' }) {
  const { login, signedOut, clearSignedOut } = useAuth()
  const navigate = useNavigate()
  useEscapeToClose(() => {
    clearSignedOut()
    onClose()
  })

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [rememberMe, setRememberMe] = useState(false)
  const [error, setError] = useState(null)
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event) {
    event.preventDefault()
    setError(null)
    setSubmitting(true)

    try {
      const user = await login(email, password, rememberMe, portal)
      navigate(user && ROLE_HOME[user.role] ? ROLE_HOME[user.role] : '/')
    } catch (err) {
      // Keep the modal open and preserve the entered email. The thrown message is
      // already either the generic "invalid credentials" text or a backend-approved
      // specific message (inactive account / wrong portal) — never a raw backend error.
      setError(err.message)
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div
      className="login-modal-backdrop"
      onClick={() => {
        clearSignedOut()
        onClose()
      }}
    >
      <div className="login-modal card" role="dialog" aria-modal="true" aria-labelledby="login-modal-title" onClick={(event) => event.stopPropagation()}>
        <button
          type="button"
          className="login-modal-close"
          onClick={() => {
            clearSignedOut()
            onClose()
          }}
          aria-label="Close"
        >
          &times;
        </button>

        <h2 className="text-h2" id="login-modal-title">{portal === 'Employee' ? 'Employee Login' : 'Customer Login'}</h2>

        {signedOut && (
          <p className="login-modal-notice" role="status">
            {signedOut.reason === 'idle'
              ? `You were signed out after ${SESSION_IDLE_MINUTES} minutes of inactivity. Please sign in again.`
              : 'Your session has expired. Please sign in again.'}
          </p>
        )}

        <form onSubmit={handleSubmit}>
          {error && <p className="error-text">{error}</p>}

          <label>
            Email
            <input
              type="email"
              value={email}
              onChange={(event) => setEmail(event.target.value)}
              autoComplete="username"
              autoFocus
              required
            />
          </label>

          <label>
            Password
            <div className="login-modal-password-row">
              <input
                type={showPassword ? 'text' : 'password'}
                value={password}
                onChange={(event) => setPassword(event.target.value)}
                autoComplete="current-password"
                required
              />
              <button
                type="button"
                className="login-modal-show-password"
                onClick={() => setShowPassword((prev) => !prev)}
              >
                {showPassword ? 'Hide' : 'Show'}
              </button>
            </div>
          </label>

          <div className="login-modal-row">
            <label className="login-modal-remember">
              <input
                type="checkbox"
                checked={rememberMe}
                onChange={(event) => setRememberMe(event.target.checked)}
              />
              Remember Me
            </label>
            <Link to="/forgot-password" className="login-modal-forgot">
              Forgot Password?
            </Link>
          </div>

          <button type="submit" disabled={submitting}>
            {submitting ? 'Signing in...' : 'Login'}
          </button>
        </form>
      </div>
    </div>
  )
}
