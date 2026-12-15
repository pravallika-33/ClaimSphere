import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { CLAIM_STATUS, DOCUMENT_READ_CHECK } from '../../../api/enums'
import { PENDING_DOCUMENT_TITLES, dueDay, isOutstanding, pendingDocumentName } from '../../../api/pendingDocuments'
import { formatEventDate } from '../../../utils/formatDate'
import './promisedDocuments.css'

const MIN_REASON = 10
const OPEN_STATUSES = [CLAIM_STATUS.NEW, CLAIM_STATUS.UNDER_REVIEW, CLAIM_STATUS.MORE_INFO_REQUIRED]

function daysLate(iso) {
  return Math.max(1, Math.floor((Date.now() - new Date(iso).getTime()) / 86_400_000))
}

// Documents the customer said they would send later. Approval waits for each one until it
// arrives or the adjuster waives it with an internal reason (POST .../waive, logged).
export default function PromisedDocumentsPanel({ claim, documents = [], onChanged, onRequestAgain }) {
  const [waivingId, setWaivingId] = useState(null)
  const [reason, setReason] = useState('')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState(null)

  const promised = claim.pendingDocuments ?? []
  if (promised.length === 0) return null
  const canAct = OPEN_STATUSES.includes(claim.status)

  async function waive(pending) {
    setSaving(true)
    setError(null)
    try {
      await apiFetch(`/claims/${claim.id}/pending-documents/${pending.id}/waive`, {
        method: 'POST',
        body: JSON.stringify({ reason: reason.trim() }),
      })
      setWaivingId(null)
      setReason('')
      await onChanged()
    } catch (err) {
      setError(err.message)
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="cs-panel">
      <div className="cs-panel-section">
        <p className="cs-label">
          <span>Promised documents</span>
          <span className="cs-label-meta">The customer said they would send these later</span>
        </p>
        {promised.map((p) => {
          const outstanding = isOutstanding(p)
          const title = PENDING_DOCUMENT_TITLES[p.documentType] ?? 'Document'
          const received = documents.find((d) => d.id === p.receivedDocumentId)
          const rejected = documents.find((d) => d.id === p.rejectedDocumentId)
          return (
            <div key={p.id} className="pd-item">
              <div className="pd-head">
                <span>
                  <b>{title}</b>
                  <span className="cs-second">
                    Promised {dueDay(p.promisedAt)} · due {dueDay(p.dueAt)}
                  </span>
                </span>
                {p.receivedAt && received?.readCheck === DOCUMENT_READ_CHECK.NOT_CHECKED ? (
                  <span className="cs-badge cs-badge-amber">Received · not checked</span>
                ) : p.receivedAt ? (
                  <span className="cs-badge cs-badge-green">Received {dueDay(p.receivedAt)}</span>
                ) : p.waivedAt ? (
                  <span className="cs-badge cs-badge-grey">Waived</span>
                ) : p.isOverdue ? (
                  <span className="cs-badge cs-badge-red">Overdue · due {dueDay(p.dueAt)}</span>
                ) : (
                  <span className="cs-badge cs-badge-amber">Pending · due {dueDay(p.dueAt)}</span>
                )}
              </div>

              {p.waivedAt && (
                <div className="pd-note">
                  <b>{p.waivedByEmployee ? `${p.waivedByEmployee.firstName} ${p.waivedByEmployee.lastName}` : 'Adjuster'}</b>
                  <small> · waived {formatEventDate(p.waivedAt)}</small>
                  <div>{p.waivedReason}</div>
                  <p className="cs-hint">Internal: the customer only sees &quot;No longer needed&quot;.</p>
                </div>
              )}
              {p.receivedAt && received?.readCheck === DOCUMENT_READ_CHECK.CONFIRMED && (
                <p className="ev-line-ok">
                  ✓ Checked: it is a {pendingDocumentName(p.documentType)} (read by {received.readBy ?? 'ClaimSphere'})
                  {received.comparison?.length > 0 ? '. See "Compared with the claim" below.' : '.'}
                </p>
              )}
              {p.receivedAt && received?.readCheck === DOCUMENT_READ_CHECK.NOT_CHECKED && (
                <p className="cs-hint">
                  Uploaded {formatEventDate(p.receivedAt)}, but it couldn&apos;t be read automatically. It counts as received so the customer
                  isn&apos;t held up; open it and review it yourself.
                </p>
              )}
              {p.receivedAt && received?.readCheck == null && (
                <p className="cs-hint">
                  Received {formatEventDate(p.receivedAt)}
                  {new Date(p.receivedAt) > new Date(p.dueAt) ? ', after its due date' : ''}. It&apos;s listed under Documents below.
                </p>
              )}
              {outstanding && rejected && (
                <p className="ev-line-bad">
                  The customer uploaded {rejected.fileName} as a {pendingDocumentName(p.documentType)}, but it doesn&apos;t look like one, so it
                  still counts as pending. It&apos;s kept as &quot;Other&quot;.
                </p>
              )}

              {outstanding && waivingId !== p.id && (
                <>
                  <p className="cs-hint">
                    {p.isOverdue
                      ? `The customer promised it on ${dueDay(p.promisedAt)} and it's ${daysLate(p.dueAt)} day${daysLate(p.dueAt) === 1 ? '' : 's'} late. Approval waits for it.`
                      : 'The customer said they would send it later. Approval waits until it arrives.'}
                  </p>
                  {canAct && (
                    <div className="cs-row">
                      <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setWaivingId(p.id)}>
                        Waive: not needed for this claim
                      </button>
                      {claim.status === CLAIM_STATUS.UNDER_REVIEW && (
                        <button type="button" className="cs-btn cs-btn-ghost" onClick={() => onRequestAgain(p.documentType)}>
                          Request it again
                        </button>
                      )}
                    </div>
                  )}
                </>
              )}

              {outstanding && waivingId === p.id && (
                <div className="pd-waive">
                  <label className="ev-field" htmlFor={`waive-${p.id}`}>
                    Why isn&apos;t the {pendingDocumentName(p.documentType)} needed?
                    <span className="cs-hint">Internal, at least {MIN_REASON} characters; logged in Activity.</span>
                  </label>
                  <textarea id={`waive-${p.id}`} rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
                  {error && <p className="error-text">{error}</p>}
                  <div className="cs-row">
                    <button type="button" className="cs-btn" onClick={() => waive(p)} disabled={saving || reason.trim().length < MIN_REASON}>
                      {saving ? 'Saving...' : `Waive ${pendingDocumentName(p.documentType)}`}
                    </button>
                    <button
                      type="button"
                      className="cs-btn cs-btn-ghost"
                      onClick={() => {
                        setWaivingId(null)
                        setError(null)
                      }}
                      disabled={saving}
                    >
                      Cancel
                    </button>
                  </div>
                </div>
              )}
            </div>
          )
        })}
      </div>
    </div>
  )
}
