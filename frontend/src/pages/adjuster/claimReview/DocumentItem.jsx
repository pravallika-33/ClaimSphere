import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import {
  CLAIM_DOCUMENT_TYPE_LABELS,
  DOCUMENT_REVIEW_STATUS,
  DOCUMENT_REVIEW_STATUS_LABELS,
  CLAIM_DOCUMENT_TYPE,
  DOCUMENT_READ_CHECK,
  DOCUMENT_REVIEW_KIND,
  documentTypesFor,
} from '../../../api/enums'
import DocumentReadingsPanel from './DocumentReadingsPanel'

const REVIEW_BADGE = {
  [DOCUMENT_REVIEW_STATUS.PENDING_REVIEW]: 'cs-badge-grey',
  [DOCUMENT_REVIEW_STATUS.REVIEWED]: 'cs-badge-green',
  [DOCUMENT_REVIEW_STATUS.NEEDS_ATTENTION]: 'cs-badge-red',
}

function shortDate(iso) {
  return new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
}

// One supporting document as a table row: type, file, who uploaded it, and whether it was
// reviewed automatically or needs the adjuster, with the reason (B1c). Its two readings open
// side by side under the row; the adjuster can still flag any document.
const REVIEWABLE = [CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE, CLAIM_DOCUMENT_TYPE.POLICE_REPORT, CLAIM_DOCUMENT_TYPE.DAMAGE_PHOTO]

function ReviewState({ doc, state }) {
  if (doc.reviewStatus === DOCUMENT_REVIEW_STATUS.REVIEWED) {
    return doc.reviewedAutomatically ? (
      <span className="dr-state dr-state-auto">✓ Reviewed automatically</span>
    ) : (
      <span className={`cs-badge ${REVIEW_BADGE[doc.reviewStatus]}`} title={doc.reviewedByName ? `Reviewed by ${doc.reviewedByName}` : undefined}>
        {DOCUMENT_REVIEW_STATUS_LABELS[doc.reviewStatus]}
      </span>
    )
  }
  if (doc.reviewStatus === DOCUMENT_REVIEW_STATUS.NEEDS_ATTENTION) {
    return <span className={`cs-badge ${REVIEW_BADGE[doc.reviewStatus]}`}>{DOCUMENT_REVIEW_STATUS_LABELS[doc.reviewStatus]}</span>
  }
  return (
    <>
      <span className="dr-state dr-state-need">Needs your review</span>
      {state?.needsReview && <span className="dr-why">{state.needsReview}</span>}
    </>
  )
}

export default function DocumentItem({ doc, canReview, onView, onChanged, onRequestCorrection, reviews, state, canRun, ai, isHome = false }) {
  const [open, setOpen] = useState(false)
  const [running, setRunning] = useState(null) // the reading being run
  const [runError, setRunError] = useState(null)
  const [noteOpen, setNoteOpen] = useState(false)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)

  const uploadedByAdjuster = doc.uploadedByEmployeeId != null

  function post(path, body) {
    setError(null)
    setBusy(true)
    return apiFetch(`/claimdocuments/${doc.id}/${path}`, { method: 'POST', body: JSON.stringify(body) })
      .then(onChanged)
      .catch((err) => {
        setError(err.message)
        throw err
      })
      .finally(() => setBusy(false))
  }

  function submitNeedsAttention(event) {
    event.preventDefault()
    post('review', { status: DOCUMENT_REVIEW_STATUS.NEEDS_ATTENTION, note: note.trim() })
      .then(() => {
        setNoteOpen(false)
        setNote('')
      })
      .catch(() => {})
  }

  // Home claims (LOB Phase 4b) have no document readings yet: the adjuster reviews each document.
  const reviewable = !isHome && REVIEWABLE.includes(doc.documentType)
  const aiName = ai?.providers?.find((p) => p.name === ai.chosen)?.displayName ?? ai?.chosen

  function runReview(kind) {
    setOpen(true)
    setRunning(kind)
    setRunError(null)
    const query = new URLSearchParams({ kind })
    if (kind === DOCUMENT_REVIEW_KIND.AI && ai?.chosen) query.set('provider', ai.chosen)
    apiFetch(`/claimdocuments/${doc.id}/reviews?${query}`, { method: 'POST' })
      .then(onChanged)
      .catch((err) => setRunError(err.message))
      .finally(() => setRunning(null))
  }

  const needsYou = doc.reviewStatus === DOCUMENT_REVIEW_STATUS.PENDING_REVIEW

  return (
    <>
      <tr>
        <td>
          {canReview ? (
            // Fixes a document uploaded under the wrong type (e.g. an estimate sent as "Other").
            <select
              className="cr-doc-type"
              aria-label={`Document type for ${doc.fileName}`}
              value={doc.documentType}
              onChange={(e) => post('type', { documentType: Number(e.target.value) }).catch(() => {})}
              disabled={busy}
            >
              {documentTypesFor(isHome).map(({ value, label }) => (
                <option key={value} value={value}>{label}</option>
              ))}
            </select>
          ) : (
            CLAIM_DOCUMENT_TYPE_LABELS[doc.documentType]
          )}
          {doc.informationRequestId != null && <span className="cs-tag">Requested</span>}
          <span className="cs-second">
            {doc.fileName} · {shortDate(doc.uploadedAt)} · {uploadedByAdjuster ? doc.uploadedByName ?? 'adjuster' : 'customer'}
            {uploadedByAdjuster && !doc.isVisibleToCustomer && ' · internal'}
            {doc.readCheck === DOCUMENT_READ_CHECK.NOT_THIS_KIND && ' · kept as Other: not the kind of document it was sent as'}
          </span>
          {doc.reviewNote && <span className="cs-second cr-doc-note">Note: {doc.reviewNote}</span>}
        </td>
        <td>
          {running != null ? (
            <span className="cs-badge cs-badge-grey"><span className="cs-spinner" /> Reading…</span>
          ) : (
            <ReviewState doc={doc} state={state} />
          )}
        </td>
        <td>
          <div className="cs-actions-row">
            {reviewable && (
              <button type="button" className={`cs-link${open ? ' dr-open' : ''}`} aria-expanded={open} onClick={() => setOpen((v) => !v)}>
                {open ? 'Hide readings' : needsYou ? 'Review' : 'Readings'}
              </button>
            )}
            {canReview && doc.reviewStatus !== DOCUMENT_REVIEW_STATUS.REVIEWED && (
              <button type="button" className="cs-link" onClick={() => post('review', { status: DOCUMENT_REVIEW_STATUS.REVIEWED }).catch(() => {})} disabled={busy}>
                Mark reviewed
              </button>
            )}
            {canReview && doc.reviewStatus === DOCUMENT_REVIEW_STATUS.NEEDS_ATTENTION && !uploadedByAdjuster && onRequestCorrection && (
              // The flag itself is internal; this is how the customer finds out what to send.
              <button type="button" className="cs-link" onClick={onRequestCorrection} disabled={busy}>
                Request a corrected document
              </button>
            )}
            {canReview && doc.reviewStatus !== DOCUMENT_REVIEW_STATUS.NEEDS_ATTENTION && !noteOpen && (
              <button type="button" className="cs-link" onClick={() => setNoteOpen(true)} disabled={busy}>
                Flag
              </button>
            )}
            {uploadedByAdjuster && (
              <button type="button" className="cs-link" onClick={() => post('visibility', { visibleToCustomer: !doc.isVisibleToCustomer }).catch(() => {})} disabled={busy}>
                {doc.isVisibleToCustomer ? 'Hide from customer' : 'Share with customer'}
              </button>
            )}
            <button type="button" className="cs-link" onClick={() => onView(doc.id)}>View</button>
          </div>
        </td>
      </tr>
      {reviewable && open && (
        <DocumentReadingsPanel
          doc={doc}
          state={state}
          reviews={reviews}
          aiName={aiName}
          running={running}
          runError={runError}
          onRun={runReview}
          canRun={canRun}
          onClose={() => setOpen(false)}
          canReview={canReview}
          onChanged={onChanged}
        />
      )}
      {(noteOpen || error) && (
        <tr>
          <td colSpan={3}>
            {noteOpen && (
              <form className="cs-row" onSubmit={submitNeedsAttention}>
                <input
                  className="cs-textarea"
                  style={{ flex: '1 1 280px', minHeight: 0 }}
                  value={note}
                  onChange={(e) => setNote(e.target.value)}
                  aria-label="What needs attention? (internal)"
                  placeholder="What needs attention? (internal)"
                  autoFocus
                />
                <button type="submit" className="cs-btn cs-btn-warn" disabled={busy || !note.trim()}>Flag document</button>
                <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setNoteOpen(false)} disabled={busy}>Cancel</button>
              </form>
            )}
            {error && <p className="error-text">{error}</p>}
          </td>
        </tr>
      )}
    </>
  )
}
