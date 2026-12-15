import { useState } from 'react'
import { useNavigate, useSearchParams, Link } from 'react-router-dom'
import { API_BASE_URL } from '../api/config'
import './ForgotPasswordPage.css'

export default function ResetPasswordPage() {
  const [searchParams] = useSearchParams()
  const navigate = useNavigate()
  const email = searchParams.get('email') ?? ''
  const token = searchParams.get('token') ?? ''

  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [error, setError] = useState(null)
  const [submitting, setSubmitting] = useState(false)
  const [success, setSuccess] = useState(false)

  async function handleSubmit(event) {
    event.preventDefault()
    setError(null)

    if (newPassword !== confirmPassword) {
      setError('Passwords do not match.')
      return
    }

    setSubmitting(true)

    try {
      const response = await fetch(`${API_BASE_URL}/auth/reset-password`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'ClaimSphere' },
        body: JSON.stringify({ email, token, newPassword }),
      })

      const data = await response.json()

      if (!response.ok) {
        setError(data.message || 'This reset link is invalid or has expired.')
        return
      }

      setSuccess(true)
    } catch {
      setError('Something went wrong. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  if (!email || !token) {
    return (
      <div className="auth-flow-page">
        <div className="card auth-flow-card">
          <h1 className="text-h2">Invalid link</h1>
          <p className="page-subtext">This password reset link is missing information.</p>
          <Link to="/" state={{ openLogin: true }} className="auth-flow-back">
            &larr; Back to Login
          </Link>
        </div>
      </div>
    )
  }

  if (success) {
    return (
      <div className="auth-flow-page">
        <div className="card auth-flow-card">
          <h1 className="text-h2">Password Reset Successful</h1>
          <p className="page-subtext">You can now sign in with your new password.</p>
          <button type="button" onClick={() => navigate('/', { state: { openLogin: true } })}>
            Sign In
          </button>
        </div>
      </div>
    )
  }

  return (
    <div className="auth-flow-page">
      <div className="card auth-flow-card">
        <h1 className="text-h2">Reset Password</h1>
        <form onSubmit={handleSubmit}>
          {error && <p className="error-text">{error}</p>}

          <label>
            New Password
            <div className="auth-flow-password-row">
              <input
                type={showPassword ? 'text' : 'password'}
                value={newPassword}
                onChange={(event) => setNewPassword(event.target.value)}
                autoFocus
                required
              />
              <button
                type="button"
                className="auth-flow-show-password"
                onClick={() => setShowPassword((prev) => !prev)}
              >
                {showPassword ? 'Hide' : 'Show'}
              </button>
            </div>
          </label>

          <label>
            Confirm Password
            <input
              type={showPassword ? 'text' : 'password'}
              value={confirmPassword}
              onChange={(event) => setConfirmPassword(event.target.value)}
              required
            />
          </label>

          <button type="submit" disabled={submitting}>
            {submitting ? 'Resetting...' : 'Reset Password'}
          </button>
        </form>
      </div>
    </div>
  )
}
