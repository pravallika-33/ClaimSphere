import { useEffect, useState } from 'react'
import { useLocation } from 'react-router-dom'
import { apiFetch } from './apiClient'

// Fired after messages are read, so the bell and sidebar counts update straight away.
export const MESSAGES_CHANGED_EVENT = 'claimsphere:messages-changed'

export const MESSAGE_KIND_LABELS = ['Account', 'Policies', 'Cars', 'Claims']

export function messagesChanged() {
  window.dispatchEvent(new Event(MESSAGES_CHANGED_EVENT))
}

// The signed-in customer's unread messages: checked on every page change, every minute, and
// whenever messages are read.
export function useUnreadMessages() {
  const location = useLocation()
  const [count, setCount] = useState(0)

  useEffect(() => {
    let current = true
    const load = () =>
      apiFetch('/customer/messages/unread-count')
        .then((r) => current && setCount(r.count))
        .catch(() => {})
    load()
    const timer = window.setInterval(load, 60000)
    window.addEventListener(MESSAGES_CHANGED_EVENT, load)
    return () => {
      current = false
      window.clearInterval(timer)
      window.removeEventListener(MESSAGES_CHANGED_EVENT, load)
    }
  }, [location.pathname])

  return count
}
