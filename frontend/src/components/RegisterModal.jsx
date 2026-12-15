import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { GENDER_LABELS } from '../api/enums'
import useEscapeToClose from '../utils/useEscapeToClose'
import './LoginModal.css'

const EMPTY = { firstName: '', lastName: '', email: '', dateOfBirth: '', gender: '', password: '', confirmPassword: '' }

// Create a customer account (C1): no policy number needed. The customer adds their policy later
// from the dashboard. Signed in straight away on success.
export default function RegisterModal({ onClose, onSignIn }) {
  const { register } = useAuth()
  const navigate = useNavigate()
  const [form, setForm] = useState(EMPTY)
  const [showPassword, setShowPassword] = useState(false)
  const [errors, setErrors] = useState({})
  const [error, setError] = useState(null)
  const [submitting, setSubmitting] = useState(false)

  const set = (key) => (event) => setForm((f) => ({ ...f, [key]: event.target.value }))

  async function handleSubmit(event) {
    event.preventDefault()
    setError(null)
    setErrors({})
    setSubmitting(true)
    try {
      // Signing in sends the landing page on to the dashboard, taking this state with it, so the
      // dashboard says "Account created."
      navigate('.', { replace: true, state: { welcome: true } })
      await register({ ...form, gender: form.gender === '' ? null : Number(form.gender), dateOfBirth: form.dateOfBirth || null })
    } catch (err) {
      setErrors(err.fieldErrors ?? {})
      if (!err.fieldErrors || Object.keys(err.fieldErrors).length === 0) setError(err.message)
    } finally {
      setSubmitting(false)
    }
  }

  const fieldError = (key) => errors[key] && <span className="register-error">{errors[key]}</span>
  useEscapeToClose(onClose)

  return (
    <div className="login-modal-backdrop" onClick={onClose}>
      <div className="card login-modal register-modal" role="dialog" aria-modal="true" aria-labelledby="register-title" onClick={(e) => e.stopPropagation()}>
        <button type="button" className="login-modal-close" onClick={onClose} aria-label="Close">
          ×
        </button>
        <h2 id="register-title">Create your account</h2>
        <p className="register-sub">No policy number needed. You can add your policy once you have it.</p>

        <form onSubmit={handleSubmit} noValidate>
          {error && <p className="error-text">{error}</p>}
          <div className="register-row">
            <label>
              First name
              <input value={form.firstName} onChange={set('firstName')} autoComplete="given-name" autoFocus required />
              {fieldError('firstName')}
            </label>
            <label>
              Last name
              <input value={form.lastName} onChange={set('lastName')} autoComplete="family-name" required />
              {fieldError('lastName')}
            </label>
          </div>
          <label>
            Email
            <input type="email" value={form.email} onChange={set('email')} autoComplete="email" required />
            {fieldError('email')}
          </label>
          <div className="register-row">
            <label>
              Date of birth
              <input type="date" value={form.dateOfBirth} onChange={set('dateOfBirth')} autoComplete="bday" required />
              {fieldError('dateOfBirth')}
            </label>
            <label>
              Gender
              <select value={form.gender} onChange={set('gender')} required>
                <option value="">Choose…</option>
                {GENDER_LABELS.map((label, value) => (
                  <option key={label} value={value}>
                    {label}
                  </option>
                ))}
              </select>
              {fieldError('gender')}
            </label>
          </div>
          <label>
            Password
            <div className="login-modal-password-row">
              <input type={showPassword ? 'text' : 'password'} value={form.password} onChange={set('password')} autoComplete="new-password" required />
              <button type="button" className="login-modal-show-password" onClick={() => setShowPassword((v) => !v)}>
                {showPassword ? 'Hide' : 'Show'}
              </button>
            </div>
            {fieldError('password')}
          </label>
          <label>
            Confirm password
            <input type={showPassword ? 'text' : 'password'} value={form.confirmPassword} onChange={set('confirmPassword')} autoComplete="new-password" required />
            {fieldError('confirmPassword')}
          </label>
          <p className="register-hint">At least 8 characters, with an uppercase letter, a number and a symbol.</p>
          <button type="submit" disabled={submitting}>
            {submitting ? 'Creating your account...' : 'Create account'}
          </button>
          <p className="register-switch">
            Already have an account?{' '}
            <button type="button" className="register-link" onClick={onSignIn}>
              Sign in
            </button>
          </p>
        </form>
      </div>
    </div>
  )
}
