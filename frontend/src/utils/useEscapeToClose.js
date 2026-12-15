import { useEffect, useRef } from 'react'

// Esc does what the window's × button does. Off (enabled = false) on screens where the person must choose.
export default function useEscapeToClose(onClose, enabled = true) {
  const latest = useRef(onClose)
  useEffect(() => {
    latest.current = onClose
  })

  useEffect(() => {
    if (!enabled) return undefined
    function onKeyDown(event) {
      if (event.key === 'Escape') latest.current?.()
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [enabled])
}
