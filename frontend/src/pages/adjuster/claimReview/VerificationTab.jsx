import { useEffect, useState } from 'react'
import { apiFetch, apiFetchBlob } from '../../../api/apiClient'
import {
  CLAIM_DOCUMENT_TYPE_LABELS,
  CLAIM_STATUS,
  DOCUMENT_REVIEW_STATUS,
  INFORMATION_REQUEST_STATUS,
  isHomeClaim,
  parseRequestedDocumentTypes,
} from '../../../api/enums'
import { formatEventDate } from '../../../utils/formatDate'
import { pendingDocumentName } from '../../../api/pendingDocuments'
import DocumentItem from './DocumentItem'
import DocumentUploadForm from './DocumentUploadForm'
import ReportedComponents from './ReportedComponents'
import PromisedDocumentsPanel from './PromisedDocumentsPanel'
import AiPicker from './AiPicker'
import IncidentTypeCorrection from './IncidentTypeCorrection'
import { evidenceChecklistLine, riskChecklistLine } from './evidenceCheck'
import { useAiProviders } from './aiProvider'

// Adjusters may attach files while the claim is open; review happens during Under Review.
const UPLOAD_STATUSES = [CLAIM_STATUS.NEW, CLAIM_STATUS.UNDER_REVIEW, CLAIM_STATUS.MORE_INFO_REQUIRED]

// Verification: coverage (C# rules), documents with their ClaimSphere review and AI review, and
// one checklist in the rail. Request information lives in the page header.
export default function VerificationTab({ claim, documents, infoRequests, runAction, actionLoading, onContinue, onRequestCorrection, reload }) {
  const [verification, setVerification] = useState(null)
  const [reviews, setReviews] = useState([])
  const [evidence, setEvidence] = useState(null)
  const [correctingType, setCorrectingType] = useState(false)
  const [risk, setRisk] = useState(null)
  const [states, setStates] = useState([])
  const [loadError, setLoadError] = useState(null)
  const [localError, setLocalError] = useState(null)
  const [showUpload, setShowUpload] = useState(false)
  // The open request whose "Withdraw" reason box is showing, and that reason.
  const [withdrawingId, setWithdrawingId] = useState(null)
  const [withdrawReason, setWithdrawReason] = useState('')
  const [withdrawBusy, setWithdrawBusy] = useState(false)
  const ai = useAiProviders('DocumentReading')
  // Home claims (LOB Phase 4b): no automatic document reviews, evidence check or risk signals yet.
  const isHome = isHomeClaim(claim)

  // Refetch whenever something the verification depends on changes. `documents` and
  // `infoRequests` are new arrays after every reload, so a review or upload re-runs this.
  useEffect(() => {
    if (isHome) {
      Promise.all([apiFetch(`/claims/${claim.id}/verification`), apiFetch(`/claims/${claim.id}/document-reviews`)])
        .then(([v, r]) => {
          setVerification(v)
          setReviews(r)
        })
        .catch((err) => setLoadError(err.message))
      return
    }
    // Documents are reviewed automatically first (B1c), so the checklist counts them.
    apiFetch(`/claims/${claim.id}/document-states`)
      .then((st) => {
        setStates(st)
        // The automatic review may have just changed some documents: show their new status. Once
        // the list matches, this doesn't fire again.
        const changed = st.some((x) => {
          const doc = documents.find((d) => d.id === x.claimDocumentId)
          return doc && (x.reviewedAutomatically !== (doc.reviewStatus === DOCUMENT_REVIEW_STATUS.REVIEWED && Boolean(doc.reviewedAutomatically)))
        })
        if (changed) reload()
        return Promise.all([
          apiFetch(`/claims/${claim.id}/verification`),
          apiFetch(`/claims/${claim.id}/document-reviews`),
          apiFetch(`/claims/${claim.id}/evidence-check`),
        ])
      })
      .then(([v, r, e]) => {
        setVerification(v)
        setReviews(r)
        setEvidence(e)
      })
      .catch((err) => setLoadError(err.message))
  }, [claim.id, claim.status, claim.verificationCompletedAt, documents, infoRequests, reload, isHome])

  // Risk signals look across all claims (and may look a shop up on the map), so they load on
  // their own and never hold up the rest of the tab.
  useEffect(() => {
    if (isHome) return
    let current = true
    apiFetch(`/claims/${claim.id}/risk-signals`)
      .then((r) => current && setRisk(r))
      .catch(() => current && setRisk({ signals: [], checks: [] }))
    return () => {
      current = false
    }
  }, [claim.id, claim.status, documents, isHome])

  // Withdrawing the last open request also puts the claim back to Under review (server rule).
  function withdraw(requestId) {
    setLocalError(null)
    setWithdrawBusy(true)
    apiFetch(`/informationrequests/${requestId}/withdraw`, {
      method: 'POST',
      body: JSON.stringify({ reason: withdrawReason.trim() }),
    })
      .then(() => {
        setWithdrawingId(null)
        setWithdrawReason('')
        return reload()
      })
      .catch((err) => setLocalError(err.message))
      .finally(() => setWithdrawBusy(false))
  }

  function withdrawnBy(req) {
    const adjuster = claim.assignedEmployee
    return adjuster && adjuster.id === req.withdrawnByEmployeeId ? ` by ${adjuster.firstName} ${adjuster.lastName}` : ''
  }

  function handleViewDocument(documentId) {
    setLocalError(null)
    apiFetchBlob(`/claimdocuments/${documentId}/file`)
      .then((blob) => window.open(URL.createObjectURL(blob), '_blank', 'noopener'))
      .catch((err) => setLocalError(err.message))
  }

  function handleComplete() {
    runAction('complete-verification')
      .then(onContinue)
      .catch(() => {})
  }

  if (loadError) {
    return <p className="error-text">{loadError}</p>
  }
  if (!verification) {
    return <p className="cs-hint">Loading verification...</p>
  }

  const completed = verification.verificationCompletedAt != null
  const underReview = claim.status === CLAIM_STATUS.UNDER_REVIEW
  const canUpload = UPLOAD_STATUSES.includes(claim.status)
  const isNew = claim.status === CLAIM_STATUS.NEW
  const reviewsFor = (doc) => reviews.find((r) => r.claimDocumentId === doc.id)
  // For the adjuster's attention, never a block. Each document's own differences with the claim
  // stay in its review; the evidence check sums up the story as a whole.
  const evidenceLine = evidenceChecklistLine(evidence)
  const riskLine = riskChecklistLine(risk)
  // Own-car claims can move between collision, theft, weather and vandalism while under review.
  const canCorrectType =
    (claim.status === CLAIM_STATUS.UNDER_REVIEW || claim.status === CLAIM_STATUS.MORE_INFO_REQUIRED) && [0, 1, 2, 3].includes(claim.incidentType)
  const stateFor = (doc) => states.find((st) => st.claimDocumentId === doc.id)
  const autoCount = documents.filter((d) => stateFor(d)?.reviewedAutomatically && d.reviewStatus === DOCUMENT_REVIEW_STATUS.REVIEWED).length

  // Starting values for asking the customer to replace a flagged document. The message is
  // written for the customer and stays editable; the internal flag note is never sent.
  function correctionRequest(doc) {
    const label = CLAIM_DOCUMENT_TYPE_LABELS[doc.documentType].toLowerCase()
    return {
      message: `Please upload a corrected ${label}. The one we received (${doc.fileName}) can't be accepted as it is.`,
      documentTypes: [doc.documentType],
    }
  }

  const reviewed = verification.reviewedDocumentCount
  const total = verification.documentCount

  return (
    <div className="cs-with-rail">
      <div className="ev-main">
        <PromisedDocumentsPanel
          claim={claim}
          documents={documents}
          onChanged={reload}
          onRequestAgain={(documentType) =>
            onRequestCorrection({
              message: `Please upload the ${pendingDocumentName(documentType)} you said you would send.`,
              documentTypes: [documentType],
            })
          }
        />
        <div>
          <p className="cs-label">
            <span>{isHome ? 'What was damaged → coverage' : 'What happened → coverage'}</span>
            {canCorrectType && !correctingType && (
              <button type="button" className="cs-link" onClick={() => setCorrectingType(true)}>
                Correct the incident type
              </button>
            )}
          </p>
          <ReportedComponents components={verification.components} coverages={verification.coverages} />
          {correctingType && (
            <IncidentTypeCorrection
              claim={claim}
              onCancel={() => setCorrectingType(false)}
              onDone={async (next) => {
                setEvidence(next)
                setCorrectingType(false)
                await reload()
              }}
            />
          )}
        </div>

        {isNew && !isHome && documents.length > 0 && (
          <div className="cs-notice cs-notice-info">
            <div>
              You can already open every document&apos;s readings. <b>Start review</b> to choose a reading, flag a document or mark it
              reviewed.
            </div>
          </div>
        )}
        <div>
          <p className="cs-label">
            Documents
            <span className="cs-row">
              {(isNew || underReview) && !isHome && <AiPicker providers={ai.providers} chosen={ai.chosen} onChoose={ai.choose} />}
              {canUpload && !showUpload && (
                <button type="button" className="cs-link" onClick={() => setShowUpload(true)}>Upload</button>
              )}
            </span>
          </p>
          {showUpload && (
            <DocumentUploadForm
              claimId={claim.id}
              isHome={isHome}
              onUploaded={() => {
                setShowUpload(false)
                return reload()
              }}
              onCancel={() => setShowUpload(false)}
            />
          )}
          {documents.length === 0 ? (
            <p className="cs-hint">No documents received. Request them from the header if the evidence is insufficient.</p>
          ) : (
            <div className="cs-table-wrap">
              <table className="cs-table">
                <tbody>
                  {documents.map((doc) => (
                    <DocumentItem
                      key={doc.id}
                      doc={doc}
                      canReview={underReview}
                      onView={handleViewDocument}
                      onChanged={reload}
                      onRequestCorrection={() => onRequestCorrection(correctionRequest(doc))}
                      reviews={reviewsFor(doc)}
                      state={stateFor(doc)}
                      canRun={isNew || underReview}
                      ai={ai}
                      isHome={isHome}
                    />
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {documents.length > 0 && isHome && (
            <p className="cs-hint">Automatic document reviews are built for car documents, so review each home document yourself.</p>
          )}
          {documents.length > 0 && !isHome && (
            <p className="cs-hint">
              Each document is read twice: by <b>ClaimSphere&apos;s rules</b> (exact, but only for layouts it knows, and a photo&apos;s camera data)
              and by the <b>✦ AI</b> (any layout, and what a photo shows). When both readings agree and nothing points at the document, it&apos;s
              reviewed automatically. How the documents fit the story is in the evidence check on the Risk tab.
            </p>
          )}
          {localError && <p className="error-text">{localError}</p>}
        </div>

        {infoRequests.length > 0 && (
          <div>
            <p className="cs-label">Information requests</p>
            <div className="cs-table-wrap">
              <table className="cs-table">
                <tbody>
                  {infoRequests.map((req) => {
                    const types = parseRequestedDocumentTypes(req.requestedDocumentTypes)
                    const open = req.status === INFORMATION_REQUEST_STATUS.OPEN
                    const withdrawn = req.status === INFORMATION_REQUEST_STATUS.WITHDRAWN
                    const askingReason = withdrawingId === req.id
                    return (
                      <tr key={req.id}>
                        <td>
                          <span className={withdrawn ? 'vt-withdrawn' : undefined}>{req.message}</span>
                          <span className="cs-second">
                            {withdrawn
                              ? `Withdrawn${withdrawnBy(req)}, ${formatEventDate(req.withdrawnAt)} · ${req.withdrawalReason}`
                              : `Sent ${formatEventDate(req.createdAt)}${
                                  types.length > 0 ? ` · requested: ${types.map((t) => CLAIM_DOCUMENT_TYPE_LABELS[t]).join(', ')}` : ''
                                }`}
                          </span>
                          {askingReason && (
                            <div className="vt-withdraw-form">
                              <label className="ev-field">
                                Why are you withdrawing it? (internal)
                                <input
                                  type="text"
                                  value={withdrawReason}
                                  onChange={(e) => setWithdrawReason(e.target.value)}
                                  placeholder="e.g. Photos already came in with the estimate"
                                  autoFocus
                                />
                              </label>
                              <div className="vt-withdraw-actions">
                                <button
                                  type="button"
                                  className="cs-btn cs-btn-warn"
                                  onClick={() => withdraw(req.id)}
                                  disabled={!withdrawReason.trim() || withdrawBusy}
                                >
                                  {withdrawBusy ? 'Withdrawing...' : 'Withdraw request'}
                                </button>
                                <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setWithdrawingId(null)} disabled={withdrawBusy}>
                                  Cancel
                                </button>
                              </div>
                            </div>
                          )}
                        </td>
                        <td className="cs-actions">
                          <span className={`cs-badge ${open ? 'cs-badge-amber' : withdrawn ? 'cs-badge-grey' : 'cs-badge-green'}`}>
                            {open ? 'Open' : withdrawn ? 'Withdrawn' : 'Provided'}
                          </span>
                          {open && !askingReason && (
                            <button
                              type="button"
                              className="cs-btn cs-btn-ghost"
                              onClick={() => {
                                setWithdrawingId(req.id)
                                setWithdrawReason('')
                              }}
                            >
                              Withdraw
                            </button>
                          )}
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </div>

      <aside className="cs-panel cs-rail">
        <div className="cs-panel-section">
          <p className="cs-label">Verification</p>
          <ul className="cs-checklist">
            {verification.checks.map((check) => (
              <li key={check.label}>
                <span className={check.passed ? 'cs-ok' : 'cs-no'}>{check.passed ? '✓' : '!'}</span>
                <span>
                  {check.label}
                  {check.message && <small>{check.message}</small>}
                </span>
              </li>
            ))}
            {evidenceLine && (
              <li>
                <span className={evidenceLine.ok ? 'cs-ok' : 'cs-no'}>{evidenceLine.ok ? '✓' : '!'}</span>
                <span>
                  {evidenceLine.text}
                  <small>Information only; doesn&apos;t block verification{evidenceLine.extra}</small>
                </span>
              </li>
            )}
            {riskLine && (
              <li>
                <span className={riskLine.ok ? 'cs-ok' : 'cs-no'}>{riskLine.ok ? '✓' : '!'}</span>
                <span>
                  {riskLine.text}
                  <small>Information only; doesn&apos;t block verification</small>
                </span>
              </li>
            )}
            <li>
              <span className={total > 0 && reviewed === total ? 'cs-ok' : 'cs-no'}>{total > 0 && reviewed === total ? '✓' : '!'}</span>
              <span>
                {total === 0 ? 'No documents received' : `Documents reviewed: ${reviewed} of ${total}`}
                {total > 0 && (autoCount > 0 || reviewed < total) && (
                  <small>
                    {autoCount} automatically{reviewed < total ? ` · ${total - reviewed} need${total - reviewed === 1 ? 's' : ''} you` : ''}
                  </small>
                )}
              </span>
            </li>
            <li>
              <span className={verification.openInformationRequestCount ? 'cs-no' : 'cs-ok'}>{verification.openInformationRequestCount ? '!' : '✓'}</span>
              <span>
                {verification.openInformationRequestCount
                  ? `${verification.openInformationRequestCount} open information request(s)`
                  : 'No open information requests'}
              </span>
            </li>
          </ul>

          {completed ? (
            <>
              <p className="cs-line-ok">✓ Verification completed {formatEventDate(verification.verificationCompletedAt)}.</p>
              <button type="button" className="cs-btn cs-btn-full" onClick={onContinue}>Continue to evaluation</button>
            </>
          ) : (
            <>
              {!verification.canComplete &&
                verification.blockingReasons.map((reason) => (
                  <p key={reason} className="cs-line-bad">{reason}</p>
                ))}
              <button
                type="button"
                className="cs-btn cs-btn-full"
                onClick={handleComplete}
                disabled={!verification.canComplete || actionLoading}
              >
                Complete verification
              </button>
            </>
          )}
        </div>
      </aside>
    </div>
  )
}
