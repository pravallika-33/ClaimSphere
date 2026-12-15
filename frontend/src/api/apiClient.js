import { API_BASE_URL, SESSION_EXPIRED_EVENT } from './config'

// Sent on every non-GET request; a matching server-side check (Program.cs) rejects
// anything missing it, as defense-in-depth against CSRF alongside the SameSite=Strict
// auth cookie — a cross-site form/script can't set a custom header on its request.
function csrfHeaders(method) {
  return method && method.toUpperCase() !== 'GET' ? { 'X-Requested-With': 'ClaimSphere' } : {}
}

const SESSION_EXPIRED_MESSAGE = 'Your session has expired. Please sign in again.'

const UNREACHABLE_MESSAGE = "We can't reach ClaimSphere right now. Please check your connection and try again in a minute."

// A 401 means the login cookie is gone (expired, server restarted, signed out in another
// tab). Tell AuthContext to sign out cleanly instead of failing with "Request failed".
async function failedResponse(response) {
  if (response.status === 401) {
    window.dispatchEvent(new Event(SESSION_EXPIRED_EVENT))
    return new Error(SESSION_EXPIRED_MESSAGE)
  }
  const message = (await response.text()).trim()
  // A form's errors come back as { message, errors: { field: message } }: keep both.
  if (message.startsWith('{')) {
    try {
      const body = JSON.parse(message)
      if (typeof body.message === 'string') {
        const error = new Error(body.message)
        error.fieldErrors = body.errors ?? {}
        return error
      }
    } catch {
      // Not JSON after all.
    }
    // JSON without a plain message (e.g. the framework's own error format): never show it raw.
    return new Error(plainMessageFor(response.status))
  }
  // The API's own messages are plain sentences; an empty body or a web page is replaced by a plain one.
  if (!message || message.startsWith('<')) {
    return new Error(plainMessageFor(response.status))
  }
  return new Error(message)
}

function plainMessageFor(status) {
  if (status === 400) return 'Please check the details and try again.'
  if (status === 403) return "You don't have access to this."
  if (status === 404) return "We couldn't find that. It may have been removed."
  if (status === 409) return 'This was changed in the meantime. Please refresh the page and try again.'
  if (status === 413) return 'That file is too large.'
  if (status === 502 || status === 503 || status === 504) return UNREACHABLE_MESSAGE
  if (status >= 500) return 'Something went wrong on our side. Please try again in a minute.'
  return 'Something went wrong. Please try again.'
}

// fetch itself fails (server down, no network) with the browser's own words ("Failed to fetch"): say it plainly.
async function send(path, options) {
  try {
    return await fetch(`${API_BASE_URL}${path}`, { ...options, credentials: 'include' })
  } catch (err) {
    if (err?.name === 'AbortError') throw err
    throw new Error(UNREACHABLE_MESSAGE)
  }
}

export async function apiFetch(path, options = {}) {
  const headers = { ...csrfHeaders(options.method), ...(options.headers || {}) }

  if (options.body && !(options.body instanceof FormData)) {
    headers['Content-Type'] = 'application/json'
  }

  const response = await send(path, { ...options, headers })

  if (!response.ok) {
    throw await failedResponse(response)
  }

  if (response.status === 204) {
    return null
  }

  return response.json()
}

export async function apiFetchBlob(path, options = {}) {
  const headers = { ...csrfHeaders(options.method), ...(options.headers || {}) }

  const response = await send(path, { ...options, headers })

  if (!response.ok) {
    throw await failedResponse(response)
  }

  return response.blob()
}
