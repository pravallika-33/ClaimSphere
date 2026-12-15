import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { ANALYSIS_REVIEW_OUTCOME, CLAIM_DOCUMENT_TYPE, DOCUMENT_REVIEW_KIND } from '../../../api/enums'
import './documentReview.css'

const NOUN = {
  [CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE]: 'estimate',
  [CLAIM_DOCUMENT_TYPE.POLICE_REPORT]: 'police report',
  [CLAIM_DOCUMENT_TYPE.DAMAGE_PHOTO]: 'photo',
}

// One document's two readings side by side (B1c): ClaimSphere's rules (layout rules, or a photo's
// camera data) and the AI, field by field. A disagreement is settled by choosing the right
// reading; the evidence check then uses it. How the document fits the story is in the evidence
// check, not here.
export default function DocumentReadingsPanel({ doc, state, reviews, aiName, canRun, canReview, onChanged, onClose, onRun, running, runError }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)
  const noun = NOUN[doc.documentType]
  const isPhoto = doc.documentType === CLAIM_DOCUMENT_TYPE.DAMAGE_PHOTO
  const rows = state?.readings ?? []
  const disagree = rows.some((r) => r.agree === false)
  const confirmed = [reviews?.claimSphere, reviews?.ai].find((r) => r?.reviewOutcome === ANALYSIS_REVIEW_OUTCOME.CONFIRMED)

  function chooseReading(reviewId) {
    setBusy(true)
    setError(null)
    apiFetch(`/documentanalyses/${reviewId}/review`, { method: 'POST', body: JSON.stringify({ outcome: ANALYSIS_REVIEW_OUTCOME.CONFIRMED }) })
      .then(onChanged)
      .catch((err) => setError(`${err.message} Mark the ${noun} reviewed instead, or flag it.`))
      .finally(() => setBusy(false))
  }

  function tag(row) {
    if (row.claimSphere == null) return <span className="dr-ag dr-ag-one">AI only</span>
    if (row.ai == null) return <span className="dr-ag dr-ag-one">ClaimSphere only</span>
    if (row.agree == null) return <span className="dr-ag dr-ag-one">Both, worded differently</span>
    return row.agree ? <span className="dr-ag dr-ag-yes">Agree</span> : <span className="dr-ag dr-ag-no">Disagree</span>
  }

  return (
    <tr className="dr-panel">
      <td colSpan={3}>
        <div className="dr-head">
          <b>Readings of {doc.fileName}</b>
          <button type="button" className="cs-link" onClick={onClose} aria-label={`Close the readings of ${doc.fileName}`}>
            ✕ Close
          </button>
        </div>

        {running != null ? (
          <p className="dr-empty" aria-live="polite">
            <span>
              <span className="cs-spinner" />{' '}
              <b>{running === DOCUMENT_REVIEW_KIND.AI ? `${aiName ?? 'The AI'} is reading ${doc.fileName}…` : `ClaimSphere is reading ${doc.fileName}…`}</b>
            </span>
          </p>
        ) : rows.length === 0 ? (
          <p className="dr-empty">Nothing has been read from this {noun} yet.</p>
        ) : (
          <div className="dr-cmp" role="table" aria-label={`Readings of ${doc.fileName}`}>
            <span className="dr-h" role="columnheader">{isPhoto ? 'What was read' : 'Field'}</span>
            <span className="dr-h" role="columnheader">{isPhoto ? 'Camera data' : 'ClaimSphere’s rules'}</span>
            <span className="dr-h" role="columnheader">✦ AI{reviews?.ai ? ` · ${reviews.ai.provider}` : ''}</span>
            <span className="dr-h" role="columnheader" />
            {rows.map((row) => (
              <div key={row.field} role="row" style={{ display: 'contents' }}>
                <span className="dr-k">{row.field}</span>
                <span className={row.agree === false ? 'dr-diff' : undefined}>{row.claimSphere ?? '—'}</span>
                <span className={row.agree === false ? 'dr-diff' : undefined}>{row.ai ?? '—'}</span>
                {tag(row)}
              </div>
            ))}
          </div>
        )}
        {runError && <div className="cs-notice cs-notice-warn" style={{ marginTop: 10 }}><div>{runError}</div></div>}

        <div className="dr-actions">
          {confirmed && (
            <p className="cs-line-ok">
              ✓ {confirmed.kind === DOCUMENT_REVIEW_KIND.AI ? 'The AI’s' : 'ClaimSphere’s'} reading is used
              {confirmed.reviewedByName ? `, chosen by ${confirmed.reviewedByName}` : ' automatically: the readings agree'}.
            </p>
          )}
          {!confirmed && disagree && canReview && (
            <>
              <button type="button" className="cs-btn" disabled={busy} onClick={() => chooseReading(state.claimSphereReviewId)}>
                Use ClaimSphere’s reading
              </button>
              <button type="button" className="cs-btn cs-btn-ghost" disabled={busy} onClick={() => chooseReading(state.aiReviewId)}>
                Use the AI’s reading
              </button>
            </>
          )}
          {!confirmed && disagree && !canReview && <p className="cs-hint">Start review to choose the right reading.</p>}
          {canRun && running == null && !isPhoto && !state?.claimSphereReviewId && (
            <button type="button" className="cs-btn cs-btn-ghost" onClick={() => onRun(DOCUMENT_REVIEW_KIND.CLAIMSPHERE)}>
              Read with ClaimSphere’s rules
            </button>
          )}
          {canRun && running == null && (
            <button type="button" className="cs-link" onClick={() => onRun(DOCUMENT_REVIEW_KIND.AI)}>
              ✦ {state?.aiReviewId ? 'Read again' : 'Read'} with {aiName ?? 'the AI'}
            </button>
          )}
        </div>
        {error && <p className="error-text">{error}</p>}
      </td>
    </tr>
  )
}
