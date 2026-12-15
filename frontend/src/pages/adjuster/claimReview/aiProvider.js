import { useEffect, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'

const PROVIDER_KEY = 'claimsphere.aiProvider'

// The adjuster's last AI choice, remembered per browser. A convenience only: storage can be
// unavailable, and the server accepts only AIs on its allow-list anyway.
export function rememberedProvider() {
  try {
    return localStorage.getItem(PROVIDER_KEY)
  } catch {
    return null
  }
}

export function rememberProvider(name) {
  try {
    localStorage.setItem(PROVIDER_KEY, name)
  } catch {
    // Remembering the choice is a convenience only.
  }
}

// The AIs the server offers for a task, and the adjuster's current choice among them.
export function useAiProviders(task) {
  const [providers, setProviders] = useState(null)
  const [chosen, setChosen] = useState(null)

  useEffect(() => {
    let cancelled = false
    apiFetch(`/ai/providers?task=${task}`)
      .then((available) => {
        if (cancelled) return
        setProviders(available)
        const usable = available.find((p) => p.name === rememberedProvider()) ?? available.find((p) => p.isDefault) ?? available[0]
        setChosen(usable?.name ?? null)
      })
      .catch(() => !cancelled && setProviders([]))
    return () => {
      cancelled = true
    }
  }, [task])

  function choose(name) {
    setChosen(name)
    rememberProvider(name)
  }

  return { providers, chosen, choose }
}
