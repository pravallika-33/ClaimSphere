import { useCallback, useEffect, useRef, useState } from 'react'
import { useAuth } from '../context/AuthContext'
import { API_BASE_URL, SESSION_IDLE_MINUTES, SESSION_WARNING_SECONDS } from '../api/config'
import './SessionTimeout.css'

const IDLE_MS = SESSION_IDLE_MINUTES * 60 * 1000
const WARNING_MS = SESSION_WARNING_SECONDS * 1000
// While the user is active, refresh the server session at most this often, so long work
// on one screen (e.g. filling in a claim) never outlives the server's login cookie.
const KEEP_ALIVE_MS = 10 * 60 * 1000
const ACTIVITY_EVENTS = ['mousemove', 'mousedown', 'keydown', 'scroll', 'touchstart', 'wheel']
const STORAGE_KEY = 'claimsphere-last-activity'

// localStorage can be unavailable (private mode, blocked storage): fall back to this tab only.
function shareActivity(time) {
  try {
    localStorage.setItem(STORAGE_KEY, String(time))
  } catch {
    // ignore
  }
}

function formatCountdown(ms) {
  const total = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`
}

// Signs a signed-in user out after SESSION_IDLE_MINUTES without activity in any tab, with a
// "Still there?" warning for the last SESSION_WARNING_SECONDS.
export default function SessionTimeout() {
  const { user, endSession, logout } = useAuth()
  // Both are set when the user signs in (effect below).
  const lastActivity = useRef(0)
  const lastKeepAlive = useRef(0)
  const [remaining, setRemaining] = useState(null) // ms left while the warning shows

  const keepAlive = useCallback(() => {
    lastKeepAlive.current = Date.now()
    fetch(`${API_BASE_URL}/auth/me`, { credentials: 'include' })
      .then((response) => {
        if (response.status === 401) endSession('expired')
      })
      .catch(() => {})
  }, [endSession])

  const markActive = useCallback(
    (fromOtherTab) => {
      const now = Date.now()
      lastActivity.current = now
      if (!fromOtherTab) shareActivity(now)
      if (now - lastKeepAlive.current >= KEEP_ALIVE_MS) keepAlive()
    },
    [keepAlive]
  )

  useEffect(() => {
    if (!user) return undefined
    lastActivity.current = Date.now()
    lastKeepAlive.current = Date.now()
    shareActivity(lastActivity.current)

    let lastRecorded = 0
    // Passive activity is ignored once the warning is up: the user answers the dialog.
    const onActivity = () => {
      if (Date.now() - lastActivity.current >= IDLE_MS - WARNING_MS) return
      const now = Date.now()
      if (now - lastRecorded < 1000) return
      lastRecorded = now
      markActive(false)
    }
    const onStorage = (event) => {
      if (event.key === STORAGE_KEY && event.newValue) {
        lastActivity.current = Math.max(lastActivity.current, Number(event.newValue))
        setRemaining(null)
      }
    }

    ACTIVITY_EVENTS.forEach((name) => window.addEventListener(name, onActivity, { passive: true }))
    window.addEventListener('storage', onStorage)

    const timer = setInterval(() => {
      const idle = Date.now() - lastActivity.current
      if (idle >= IDLE_MS) {
        setRemaining(null)
        endSession('idle')
      } else if (idle >= IDLE_MS - WARNING_MS) {
        setRemaining(IDLE_MS - idle)
      } else {
        setRemaining(null)
      }
    }, 1000)

    return () => {
      ACTIVITY_EVENTS.forEach((name) => window.removeEventListener(name, onActivity))
      window.removeEventListener('storage', onStorage)
      clearInterval(timer)
      setRemaining(null)
    }
  }, [user, endSession, markActive])

  if (!user || remaining == null) return null

  function staySignedIn() {
    markActive(false)
    keepAlive()
    setRemaining(null)
  }

  return (
    <div className="session-timeout-backdrop">
      <div className="session-timeout card" role="alertdialog" aria-modal="true" aria-labelledby="session-timeout-title">
        <h2 id="session-timeout-title" className="text-h2">
          Still there?
        </h2>
        <p>
          For your security you&apos;ll be signed out in <b>{formatCountdown(remaining)}</b> because of inactivity.
          {user.role === 'Customer' && ' Your unfinished claim, if any, is saved.'}
        </p>
        <div className="session-timeout-actions">
          <button type="button" onClick={staySignedIn} autoFocus>
            Stay signed in
          </button>
          <button type="button" className="button-secondary" onClick={logout}>
            Sign out
          </button>
        </div>
      </div>
    </div>
  )
}
