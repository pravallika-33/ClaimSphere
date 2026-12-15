import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { CLAIM_STATUS, INVESTIGATION_OUTCOME, RISK_LEVEL, RISK_LEVEL_LABELS } from '../../../api/enums'
import { formatEventDate } from '../../../utils/formatDate'
import './riskLevel.css'

const PILL = { [RISK_LEVEL.LOW]: 'rl-low', [RISK_LEVEL.MEDIUM]: 'rl-medium', [RISK_LEVEL.HIGH]: 'rl-high' }
const MIN_TEXT = 10
const OPEN_STATUSES = [CLAIM_STATUS.NEW, CLAIM_STATUS.UNDER_REVIEW, CLAIM_STATUS.MORE_INFO_REQUIRED]

// The risk pill in the claim header (B2b). Opens the reasons and how the level is worked out.
export function RiskPill({ risk, open, onToggle }) {
  if (!risk) return null
  return (
    <>
      <button type="button" className={`rl-pill ${PILL[risk.level]}`} aria-expanded={open} onClick={onToggle}>
        {RISK_LEVEL_LABELS[risk.level]} · {risk.score} point{risk.score === 1 ? '' : 's'} ▾
      </button>
      {risk.underInvestigation && <span className="rl-pill rl-investigation">Under investigation</span>}
    </>
  )
}

// Under the header: the reasons (when opened), referring for investigation, and the open
// investigation with its close form. The customer is never told.
export function RiskPanel({ claim, risk, showReasons, referring, onReferring, onChanged, onFraudConfirmed }) {
  const [text, setText] = useState('')
  const [closing, setClosing] = useState(false)
  const [outcome, setOutcome] = useState(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)

  if (!risk) return null

  async function post(path, body) {
    setBusy(true)
    setError(null)
    try {
      onChanged(await apiFetch(`/claims/${claim.id}/${path}`, { method: 'POST', body: JSON.stringify(body) }))
      setText('')
      return true
    } catch (err) {
      setError(err.message)
      return false
    } finally {
      setBusy(false)
    }
  }

  async function refer() {
    if (await post('investigation', { reason: text.trim() })) onReferring(false)
  }

  async function close() {
    const fraud = outcome === INVESTIGATION_OUTCOME.FRAUD_CONFIRMED
    if (await post('investigation/close', { outcome, findings: text.trim() })) {
      setClosing(false)
      setOutcome(null)
      if (fraud) onFraudConfirmed()
    }
  }

  const inv = risk.openInvestigation
  return (
    <>
      {showReasons && (
        <div className="rl-reasons">
          <b>Why {RISK_LEVEL_LABELS[risk.level]}</b>
          {risk.reasons.length === 0 ? (
            <p className="cs-hint">Nothing in the evidence check or the risk signals adds to the risk.</p>
          ) : (
            <ol>
              {risk.reasons.map((r, i) => (
                <li key={i}>
                  <b>{r.kind}:</b> {r.text} <span className="rl-points">+{r.points}</span>
                </li>
              ))}
            </ol>
          )}
          <p className="cs-hint">
            High signal +3, Medium +2, Low +1 (at most +2 in total), open evidence finding +2 (+3 with money at stake). 0–2 Low, 3–5
            Medium, 6+ High. Updated whenever a document or finding changes. A High-risk New claim goes to a senior adjuster; the level
            never decides a claim.
          </p>
        </div>
      )}

      {referring && (
        <div className="rl-form">
          <b>Refer for investigation</b>
          <span className="cs-hint">
            For serious cases: staged accidents, fake shops, copied estimates. Approval and automatic approval are blocked until you close
            it. The customer isn&apos;t told.
          </span>
          <label className="cs-hint" htmlFor="rl-refer">
            <b>Why?</b> At least {MIN_TEXT} characters. Internal; goes to the activity log.
          </label>
          <textarea id="rl-refer" className="cs-textarea" value={text} onChange={(e) => setText(e.target.value)}
            placeholder="e.g. Same VIN on another customer's claim, and an edited estimate from a shop that can't be found." />
          <div className="cs-row">
            <button type="button" className="cs-btn" disabled={busy || text.trim().length < MIN_TEXT} onClick={refer}>
              Refer for investigation
            </button>
            <button type="button" className="cs-link" onClick={() => onReferring(false)}>Cancel</button>
          </div>
          {error && <p className="error-text">{error}</p>}
        </div>
      )}

      {inv && (
        <div className="rl-banner">
          <b>Under investigation since {formatEventDate(inv.openedAt)}, referred by {inv.openedByName}</b>
          <small>“{inv.reason}”</small>
          {OPEN_STATUSES.includes(claim.status) &&
            (closing ? (
              <div className="rl-form rl-form-light">
                <b>Close the investigation</b>
                <div className="rl-options" role="radiogroup" aria-label="Outcome">
                  <button type="button" role="radio" aria-checked={outcome === INVESTIGATION_OUTCOME.CLEARED} className="rl-option"
                    onClick={() => setOutcome(INVESTIGATION_OUTCOME.CLEARED)}>
                    <b>Cleared</b>Nothing fraudulent found. Review continues as normal.
                  </button>
                  <button type="button" role="radio" aria-checked={outcome === INVESTIGATION_OUTCOME.FRAUD_CONFIRMED} className="rl-option"
                    onClick={() => setOutcome(INVESTIGATION_OUTCOME.FRAUD_CONFIRMED)}>
                    <b>Fraud confirmed</b>Goes to the Decision tab with Denial selected.
                  </button>
                </div>
                <label className="cs-hint" htmlFor="rl-findings">
                  <b>What did the investigation find?</b> At least {MIN_TEXT} characters, internal.
                </label>
                <textarea id="rl-findings" className="cs-textarea" value={text} onChange={(e) => setText(e.target.value)} />
                <div className="cs-row">
                  <button type="button" className="cs-btn" disabled={busy || outcome == null || text.trim().length < MIN_TEXT} onClick={close}>
                    Close investigation
                  </button>
                  <button type="button" className="cs-link" onClick={() => setClosing(false)}>Cancel</button>
                </div>
                {error && <p className="error-text">{error}</p>}
              </div>
            ) : (
              <div className="cs-row">
                <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setClosing(true)}>
                  Close the investigation
                </button>
              </div>
            ))}
        </div>
      )}
    </>
  )
}
