import { useEffect } from 'react'

// The browser tab's title: "Claim CL17 · ClaimSphere", or just "ClaimSphere" with no title.
export default function usePageTitle(title) {
  useEffect(() => {
    document.title = title ? `${title} · ClaimSphere` : 'ClaimSphere'
  }, [title])
}

// For routes whose page has a fixed title: <Titled title="Policies"><Policies /></Titled>.
export function Titled({ title, children }) {
  usePageTitle(title)
  return children
}
