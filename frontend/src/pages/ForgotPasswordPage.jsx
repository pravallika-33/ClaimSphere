import { useState } from 'react'
import { Link } from 'react-router-dom'
import { API_BASE_URL } from '../api/config'
import './ForgotPasswordPage.css'

export default function ForgotPasswordPage() {
  const [email, setEmail] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [resetLink, setResetLink] = useState(null)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState(null)

  async function sendResetLink(event) {
    event?.preventDefault()
    setError(null)
    setSubmitting(true)

    try {
      const response = await fetch(`${API_BASE_URL}/auth/forgot-password`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'ClaimSphere' },
        body: JSON.stringify({ email }),
      })

      if (!response.ok) {
        throw new Error()
      }

      const data = await response.json()
      setResetLink(data.resetLink ?? null)
      setSubmitted(true)
    } catch {
      setError('Something went wrong. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="auth-flow-page">
      <div className="card auth-flow-card">
        {!submitted ? (
          <>
            <h1 className="text-h2">Reset your password</h1>
            <form onSubmit={sendResetLink}>
              {error && <p className="error-text">{error}</p>}
              <label>
                Enter your email
                <input
                  type="email"
                  value={email}
                  onChange={(event) => setEmail(event.target.value)}
                  autoFocus
                  required
                />
              </label>
              <button type="submit" disabled={submitting}>
                {submitting ? 'Sending...' : 'Send Reset Link'}
              </button>
            </form>
          </>
        ) : (
          <>
            <h1 className="text-h2">Check your email</h1>
            <p className="page-subtext">If that email exists, a reset link has been sent.</p>

            {resetLink && (
              <div className="auth-flow-dev-note">
                <p className="text-small">
                  <strong>DEV ONLY</strong> — no email service is configured yet, so here&apos;s the link
                  directly:
                </p>
                <Link to={resetLink}>{resetLink}</Link>
              </div>
            )}

            <button type="button" className="button-secondary" onClick={sendResetLink} disabled={submitting}>
              {submitting ? 'Resending...' : "Didn't receive it? Resend Link"}
            </button>
          </>
        )}

        <Link to="/" state={{ openLogin: true }} className="auth-flow-back">
          &larr; Back to Login
        </Link>
      </div>
    </div>
  )
}
