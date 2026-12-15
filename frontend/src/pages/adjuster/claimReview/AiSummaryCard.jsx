import { useCallback, useEffect, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { rememberProvider, rememberedProvider } from './aiProvider'
import './aiSummary.css'

// Same order as the backend AiSummaryState enum.
const SUMMARY_STATE = { NONE: 0, CURRENT: 1, OUT_OF_DATE: 2 }

function formatGenerated(value) {
  return new Date(value).toLocaleString('en-US', { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
}

// AI claim summary for the assigned adjuster: one readable paragraph (approved mockup: artifact
// 7d51StoqPvr7tRLm7YA8QK).
// Made automatically the first time the claim is opened, saved on the server, and marked out of
// date when the claim changes. The adjuster picks which configured AI writes it; the server
// accepts only AIs on its allow-list. It summarizes only; it never recommends a decision.
export default function AiSummaryCard({ claim }) {
  const [providers, setProviders] = useState(null)
  const [chosen, setChosen] = useState(rememberedProvider)
  const [summary, setSummary] = useState(null)
  const [generating, setGenerating] = useState(false)
  const [error, setError] = useState(null)

  const generate = useCallback(
    (providerName) => {
      setGenerating(true)
      setError(null)
      const query = providerName ? `?provider=${encodeURIComponent(providerName)}` : ''
      return apiFetch(`/claims/${claim.id}/ai-summary${query}`, { method: 'POST' })
        .then(setSummary)
        .catch((err) => setError(err.message || 'Summary unavailable.'))
        .finally(() => setGenerating(false))
    },
    [claim.id]
  )

  // Re-read on every claim reload so a change marks the saved summary out of date.
  useEffect(() => {
    let cancelled = false
    Promise.all([apiFetch('/ai/providers?task=ClaimSummary'), apiFetch(`/claims/${claim.id}/ai-summary`)])
      .then(([available, saved]) => {
        if (cancelled) return
        setProviders(available)
        setSummary(saved)
        const usable = available.find((p) => p.name === rememberedProvider()) ?? available.find((p) => p.isDefault) ?? available[0]
        setChosen(usable?.name ?? null)
        if (saved.state === SUMMARY_STATE.NONE && usable) {
          generate(usable.name)
        }
      })
      .catch((err) => !cancelled && setError(err.message))
    return () => {
      cancelled = true
    }
  }, [claim, generate])

  function choose(name) {
    setChosen(name)
    rememberProvider(name)
  }

  const displayName = (name) => providers?.find((p) => p.name === name)?.displayName ?? name

  const picker =
    providers && providers.length > 0 ? (
      <label className="ai-pick">
        AI
        <select aria-label="Choose the AI" value={chosen ?? ''} onChange={(e) => choose(e.target.value)} disabled={generating}>
          {providers.map((p) => (
            <option key={p.name} value={p.name}>{p.displayName}</option>
          ))}
        </select>
      </label>
    ) : null

  let body
  let headRight = null

  if (!providers && !error) {
    body = <p className="ai-muted">Loading…</p>
  } else if (providers && providers.length === 0) {
    body = (
      <p className="ai-muted">
        No AI is set up on the server yet, so there is no summary. Everything else on this page works as usual.
      </p>
    )
  } else if (generating) {
    headRight = <span className="ai-pill ai-pill-grey">Generating…</span>
    body = (
      <>
        <div className="ai-shimmer" style={{ width: '92%' }} />
        <div className="ai-shimmer" style={{ width: '80%' }} />
        <div className="ai-shimmer" style={{ width: '64%' }} />
        <p className="ai-foot">Summarizing this claim with {displayName(chosen)}. The rest of the page is ready to use.</p>
      </>
    )
  } else if (error && (!summary || summary.state === SUMMARY_STATE.NONE)) {
    headRight = (
      <span className="ai-row">
        {picker}
        <button type="button" className="ai-link" onClick={() => generate(chosen)}>Try again</button>
      </span>
    )
    body = (
      <p className="ai-muted">
        <b>Summary unavailable.</b> {error.replace(/^Summary unavailable\.\s*/, '')} Try again, or choose another AI. Nothing about
        the claim has changed.
      </p>
    )
  } else if (summary && summary.state !== SUMMARY_STATE.NONE) {
    const outOfDate = summary.state === SUMMARY_STATE.OUT_OF_DATE
    headRight = outOfDate ? (
      <span className="ai-pill ai-pill-amber">Out of date</span>
    ) : (
      <span className="ai-row">
        {picker}
        <button type="button" className="ai-link" onClick={() => generate(chosen)}>Refresh</button>
      </span>
    )
    body = (
      <>
        {outOfDate && (
          <div className="ai-stale">
            <span>The claim changed after this summary was made.</span>
            {picker}
            <button type="button" className="ai-link" onClick={() => generate(chosen)}>Refresh summary</button>
          </div>
        )}
        {error && <p className="error-text">{error}</p>}
        <p className="ai-text">{summary.text}</p>
        <p className="ai-foot">
          Generated {formatGenerated(summary.generatedAt)} · {displayName(summary.provider)} · {summary.model}. AI can make mistakes:
          check the details below. It never recommends a decision.
        </p>
      </>
    )
  } else {
    body = <p className="ai-muted">{error ?? 'Loading…'}</p>
  }

  return (
    <section className="ai-card" aria-live="polite" aria-label="AI summary">
      <div className="ai-head">
        <span className="ai-title">✦ AI summary</span>
        {headRight}
      </div>
      {body}
    </section>
  )
}
