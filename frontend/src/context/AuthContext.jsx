import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import { API_BASE_URL, SESSION_EXPIRED_EVENT } from '../api/config'

const AuthContext = createContext(null)

const SERVER_UNREACHABLE = "ClaimSphere can't reach the server right now. Please try again in a moment."

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null)
  const [isLoading, setIsLoading] = useState(true)
  // Why the last session ended on its own ({ reason: 'idle' | 'expired', portal }), so the
  // landing page can reopen the right login window with an explanation. Null otherwise.
  const [signedOut, setSignedOut] = useState(null)
  const userRef = useRef(null)
  useEffect(() => {
    userRef.current = user
  }, [user])

  // Source of truth is the server-validated cookie, not anything stored in JS — this
  // just asks "who does the browser's cookie say I am right now?"
  const fetchMe = useCallback(async () => {
    try {
      const response = await fetch(`${API_BASE_URL}/auth/me`, { credentials: 'include' })
      const data = response.ok ? await response.json() : null
      setUser(data)
      return data
    } catch {
      setUser(null)
      return null
    }
  }, [])

  useEffect(() => {
    // Guards against React StrictMode's double-invoke of effects in development
    // (which would otherwise fire /api/auth/me twice on mount), and against a
    // stale response landing after the component has already unmounted.
    let ignore = false

    fetchMe().finally(() => {
      if (!ignore) {
        setIsLoading(false)
      }
    })

    return () => {
      ignore = true
    }
  }, [fetchMe])

  // Creates a customer account (C1) and signs it in. A rejected form throws an Error carrying
  // the per-field messages (`fieldErrors`) so the window can show each next to its field.
  async function register(fields) {
    let response
    try {
      response = await fetch(`${API_BASE_URL}/auth/register`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'ClaimSphere' },
        body: JSON.stringify(fields),
      })
    } catch {
      throw new Error(SERVER_UNREACHABLE)
    }
    if (!response.ok) {
      if (response.status >= 500) throw new Error(SERVER_UNREACHABLE)
      const body = await response.json().catch(() => ({}))
      const error = new Error(body.message ?? 'Please check the form.')
      error.fieldErrors = body.errors ?? {}
      throw error
    }
    return fetchMe()
  }

  async function login(email, password, rememberMe = false, portal = 'Customer') {
    let response
    try {
      response = await fetch(`${API_BASE_URL}/auth/login`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'ClaimSphere' },
        body: JSON.stringify({ email, password, rememberMe, portal }),
      })
    } catch {
      throw new Error(SERVER_UNREACHABLE)
    }

    if (!response.ok) {
      // 5xx = the server is down or failed (the dev proxy answers 500/502 when the API isn't
      // running) — not a credentials problem, so don't say it is.
      if (response.status >= 500) {
        throw new Error(SERVER_UNREACHABLE)
      }
      // 403 = valid credentials but blocked (inactive account, wrong portal), 423 = locked after
      // too many wrong passwords, 429 = too many attempts from this computer: the backend's
      // specific message is safe to show. 401 (or anything else) stays generic, preserving
      // the "don't reveal which part was wrong" property for actually-wrong credentials.
      if (response.status === 403 || response.status === 423 || response.status === 429) {
        const data = await response.json().catch(() => null)
        throw new Error(data?.message || 'Access denied.')
      }
      throw new Error('Invalid email or password.')
    }

    // The login response only carries { role, displayName }; /me is the single source
    // of truth for the full shape (including customerId/employeeId), so re-fetch it
    // rather than maintain two slightly different response shapes.
    setSignedOut(null)
    return fetchMe()
  }

  async function logout() {
    await fetch(`${API_BASE_URL}/auth/logout`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'X-Requested-With': 'ClaimSphere' },
    })
    setUser(null)
  }

  // Signs out because of inactivity or an expired session (not the Sign Out button).
  const endSession = useCallback(async (reason) => {
    const current = userRef.current
    if (!current) return
    setSignedOut({ reason, portal: current.role === 'Customer' ? 'Customer' : 'Employee' })
    try {
      await fetch(`${API_BASE_URL}/auth/logout`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'X-Requested-With': 'ClaimSphere' },
      })
    } catch {
      // The server session is already gone or unreachable; signing out locally is enough.
    }
    setUser(null)
  }, [])

  // Any API call that finds the session gone (apiClient fires this on a 401).
  useEffect(() => {
    const onExpired = () => endSession('expired')
    window.addEventListener(SESSION_EXPIRED_EVENT, onExpired)
    return () => window.removeEventListener(SESSION_EXPIRED_EVENT, onExpired)
  }, [endSession])

  return (
    <AuthContext.Provider
      value={{ user, isLoading, login, register, logout, refresh: fetchMe, endSession, signedOut, clearSignedOut: () => setSignedOut(null) }}
    >
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth() {
  return useContext(AuthContext)
}
