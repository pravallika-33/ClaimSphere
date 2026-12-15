import { useEffect, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { INCIDENT_TYPE_LABELS } from '../../../api/enums'

// Collision, theft, weather, vandalism: the causes an own-car claim can be corrected between.
const TYPES = [0, 1, 2, 3]
const MIN_REASON = 10

// Correcting the kind of incident the customer reported (B1). Shows what backs each version
// (independent or the customer's own documents), what changes in coverage and money, and needs
// a reason. ClaimSphere keeps the original answer and logs the change with its money difference.
export default function IncidentTypeCorrection({ claim, onDone, onCancel }) {
  const choices = TYPES.filter((t) => t !== claim.incidentType)
  const [to, setTo] = useState(choices[0])
  const [preview, setPreview] = useState(null)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)

  useEffect(() => {
    let current = true
    apiFetch(`/claims/${claim.id}/incident-type/preview?to=${to}`)
      .then((p) => current && setPreview(p))
      .catch((err) => current && setError(err.message))
    return () => {
      current = false
    }
  }, [claim.id, to])

  async function save() {
    setBusy(true)
    setError(null)
    try {
      await onDone(
        await apiFetch(`/claims/${claim.id}/incident-type`, {
          method: 'POST',
          body: JSON.stringify({ incidentType: to, reason: reason.trim() }),
        }),
      )
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  const list = (items) =>
    items.length === 0 ? (
      <p className="cs-hint">Nothing in the evidence.</p>
    ) : (
      <ul>
        {items.map((s) => (
          <li key={s.source}>
            {s.text}{' '}
            <span className={s.independent ? 'itc-independent' : 'itc-own'}>{s.independent ? 'independent' : 'from the customer'}</span>
          </li>
        ))}
      </ul>
    )

  return (
    <div className="itc">
      <b>Correct the incident type</b>
      <span className="cs-hint">
        Go with the version independent evidence supports. ClaimSphere recalculates the coverage, keeps the original answer, and logs the
        change with its money difference.
      </span>
      <label className="cs-hint" htmlFor="itc-type">
        <b>What really happened</b>
      </label>
      <select id="itc-type" value={to} onChange={(e) => setTo(Number(e.target.value))}>
        {choices.map((t) => (
          <option key={t} value={t}>
            {INCIDENT_TYPE_LABELS[t]}
          </option>
        ))}
      </select>

      {preview && (
        <>
          <div className="itc-support">
            <div>
              <b>Supports {preview.fromLabel}</b>
              {list(preview.supportFrom)}
            </div>
            <div>
              <b>Supports {preview.toLabel}</b>
              {list(preview.supportTo)}
            </div>
          </div>
          <div className="itc-ba">
            <span className="itc-k" />
            <b>Now</b>
            <span />
            <b>After the correction</b>
            <span className="itc-k">Incident type</span>
            <span>{preview.fromLabel}</span>
            <span>→</span>
            <b>{preview.toLabel}</b>
            <span className="itc-k">Coverage</span>
            <span>{preview.fromCoverage}</span>
            <span>→</span>
            <b>{preview.toCoverage}</b>
          </div>
          <p className="cs-hint">{preview.moneyText}</p>
          {preview.warning && <div className="cs-notice cs-notice-warn">{preview.warning}</div>}
          {preview.blocker && <div className="cs-notice cs-notice-bad">{preview.blocker}</div>}
        </>
      )}

      <label className="cs-hint" htmlFor="itc-reason">
        <b>Why?</b> At least {MIN_REASON} characters. Internal; goes to the activity log.
      </label>
      <textarea
        id="itc-reason"
        className="cs-textarea"
        value={reason}
        onChange={(e) => setReason(e.target.value)}
        placeholder="e.g. Photos show hail damage across the hood and roof; a storm was recorded that afternoon."
      />
      {error && <p className="error-text">{error}</p>}
      <div className="cs-row">
        <button
          type="button"
          className="cs-btn"
          disabled={busy || !preview || preview.blocker || reason.trim().length < MIN_REASON}
          onClick={save}
        >
          Correct to {INCIDENT_TYPE_LABELS[to]}
        </button>
        <button type="button" className="cs-link" onClick={onCancel}>
          Cancel
        </button>
      </div>
      <span className="cs-hint">
        Only while the claim is under review, before an evaluation is started. The customer sees the corrected type on their claim, not the
        reason.
      </span>
    </div>
  )
}
