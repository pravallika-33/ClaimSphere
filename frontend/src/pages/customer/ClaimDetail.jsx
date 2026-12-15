import { useCallback, useEffect, useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { API_BASE_URL } from '../../api/config'
import { PENDING_DOCUMENT_TITLES, dueDay } from '../../api/pendingDocuments'
import { useAuth } from '../../context/AuthContext'
import {
  CLAIM_STATUS,
  CLAIM_STATUS_LABELS,
  CLAIM_STATUS_BADGE,
  CLAIM_DOCUMENT_TYPE,
  DOCUMENT_READ_CHECK,
  CLAIM_DOCUMENT_TYPE_LABELS,
  INFORMATION_REQUEST_STATUS,
  COVERAGE_TYPE_LABELS,
  parseRequestedDocumentTypes,
  formatCoverageAmounts,
  formatVehicle,
  INCIDENT_FACTS,
  HOME_FACTS,
  SETTLEMENT_STATUS,
  formatCurrency,
  formatLoss,
  documentTypesFor,
  LIABILITY_ALLEGATION_LABELS,
  WORK_INJURY_LABELS,
} from '../../api/enums'
import { formatIncidentDate, formatIncidentTime, formatEventDate } from '../../utils/formatDate'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import {
  ArrowRightIcon,
  PlusIcon,
  DocumentIcon,
  ShieldIcon,
  CarIcon,
  HomeIcon,
  ContactCircleIcon,
  ClockIcon,
} from '../../components/icons'
import { ClaimTimeline } from './ClaimProgress'
import { isDenied } from './progressSteps'
import usePageTitle from '../../utils/usePageTitle'
import './ClaimDetail.css'

function UploadForm({ claimId, informationRequestId, lockedDocumentType, isHome = false, onUploaded }) {
  const [documentType, setDocumentType] = useState(lockedDocumentType ?? 3)
  const [file, setFile] = useState(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState(null)

  function handleSubmit(event) {
    event.preventDefault()
    if (!file) {
      setError('Please choose a file.')
      return
    }

    setError(null)
    setUploading(true)

    const formData = new FormData()
    formData.append('ClaimId', claimId)
    formData.append('DocumentType', documentType)
    if (informationRequestId != null) {
      formData.append('InformationRequestId', informationRequestId)
    }
    formData.append('File', file)

    apiFetch('/claimdocuments', { method: 'POST', body: formData })
      .then(() => {
        setFile(null)
        onUploaded()
      })
      .catch((err) => setError(err.message))
      .finally(() => setUploading(false))
  }

  return (
    <form className="claim-detail-upload-form" onSubmit={handleSubmit}>
      {error && <p className="error-text">{error}</p>}
      <label>
        Document Type
        <select
          value={documentType}
          onChange={(e) => setDocumentType(Number(e.target.value))}
          disabled={lockedDocumentType != null}
        >
          {documentTypesFor(isHome || lockedDocumentType === CLAIM_DOCUMENT_TYPE.FIRE_REPORT).map(({ value, label }) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </select>
      </label>
      <label>
        File (.jpg, .jpeg, .png, .pdf — up to 5 MB)
        <input
          type="file"
          accept=".jpg,.jpeg,.png,.pdf"
          onChange={(e) => setFile(e.target.files[0] ?? null)}
        />
      </label>
      <button type="submit" className="button-secondary" disabled={uploading}>
        {uploading ? 'Uploading...' : 'Upload Document'}
      </button>
    </form>
  )
}

function DocumentTypeUpload({ claimId, informationRequestId, documentType, onUploaded }) {
  const [file, setFile] = useState(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState(null)

  function handleUpload() {
    if (!file) {
      setError('Choose a file first.')
      return
    }

    setError(null)
    setUploading(true)

    const formData = new FormData()
    formData.append('ClaimId', claimId)
    formData.append('DocumentType', documentType)
    if (informationRequestId != null) {
      formData.append('InformationRequestId', informationRequestId)
    }
    formData.append('File', file)

    apiFetch('/claimdocuments', { method: 'POST', body: formData })
      .then((doc) => {
        setFile(null)
        onUploaded(doc)
      })
      .catch((err) => setError(err.message))
      .finally(() => setUploading(false))
  }

  return (
    <span className="claim-detail-doctype-upload">
      {error && <span className="error-text">{error}</span>}
      <input
        type="file"
        accept=".jpg,.jpeg,.png,.pdf"
        onChange={(e) => setFile(e.target.files[0] ?? null)}
      />
      <button type="button" className="button-secondary" onClick={handleUpload} disabled={uploading}>
        {uploading ? 'Uploading and checking…' : 'Upload'}
      </button>
    </span>
  )
}

// Coverage & Decision's status word + one-sentence explanation, derived purely from the
// real claim status. No approved amount / covered-items text here — the backend has no
// full decision-detail model yet (unbuilt "Step 4"), so nothing beyond the adjuster's own
// decision note (claim.decisionReason) is invented.
function coverageStatus(claim) {
  const note = claim.decisionReason ? ` ${claim.decisionReason}` : ''

  switch (claim.status) {
    case CLAIM_STATUS.APPROVED:
      return { badge: 'badge-success', label: 'Approved', sentence: `This claim has been approved.${note}` }
    case CLAIM_STATUS.DENIED:
      return {
        badge: 'badge-error',
        label: 'Denied',
        sentence: claim.decisionReason
          ? `This claim was denied. Reason: ${claim.decisionReason}`
          : 'This claim was denied.',
      }
    case CLAIM_STATUS.SETTLEMENT_IN_PROGRESS:
      return {
        badge: 'badge-success',
        label: 'Approved',
        sentence: `This claim has been approved. Settlement is currently in progress.${note}`,
      }
    case CLAIM_STATUS.CLOSED:
      if (isDenied(claim)) {
        return {
          badge: 'badge-error',
          label: 'Denied',
          sentence: claim.decisionReason
            ? `This claim was denied and is now closed. Reason: ${claim.decisionReason}`
            : 'This claim was denied and is now closed.',
        }
      }
      return {
        badge: 'badge-success',
        label: 'Approved',
        sentence: `This claim has been approved and settled.${note}`,
      }
    default:
      return {
        badge: 'badge-warning',
        label: 'Coverage Review — In Review',
        sentence: 'Your claim is currently being reviewed for coverage.',
      }
  }
}

// A customer-safe activity list built entirely from timestamps already shown elsewhere on
// this page (claim/info-request/document dates) — never the internal-only audit log.
function buildActivity(claim, infoRequests, documents, settlement) {
  const events = [{ date: claim.createdAt, text: 'Claim submitted' }]

  infoRequests.forEach((req) => {
    events.push({ date: req.createdAt, text: req.message })
    if (req.resolvedAt) {
      events.push({ date: req.resolvedAt, text: 'Requested information provided' })
    }
    if (req.status === INFORMATION_REQUEST_STATUS.WITHDRAWN && req.withdrawnAt) {
      events.push({ date: req.withdrawnAt, text: 'Request withdrawn: no longer needed' })
    }
  })

  if (settlement?.status === SETTLEMENT_STATUS.SETTLED) {
    events.push({ date: settlement.settledAt, text: `Settlement of ${formatCurrency(settlement.settlementAmount)} recorded` })
  }

  documents.forEach((doc) => {
    events.push({ date: doc.uploadedAt, text: `${doc.fileName} uploaded` })
  })

  if (claim.closedAt) {
    events.push({ date: claim.closedAt, text: 'Claim closed' })
  }

  return events.sort((a, b) => new Date(a.date) - new Date(b.date))
}

// Documents-table rows: every uploaded document ("Received"), one row per document the
// customer promised to send later ("Still to come · due …", "Overdue" or "No longer needed"),
// plus one synthesized row per still-open, specifically-requested document type that hasn't
// been provided yet ("Requested") — built entirely from real claim data, nothing invented.
// A Liability or Workers' Comp claim in plain sentences (stage 5).
function businessSummary(business) {
  if (business.injuredEmployeeName) {
    const injury = `${WORK_INJURY_LABELS[business.injury] ?? 'Injury'}${business.bodyPart ? ` (${business.bodyPart.toLowerCase()})` : ''}`
    const lost = business.lostTimeDays ? ` ${business.lostTimeDays} days off work.` : ''
    const back = business.backToWorkOn ? ` Back to work ${formatIncidentDate(business.backToWorkOn)}.` : ''
    return `Injured employee: ${business.injuredEmployeeName}. ${injury}.${lost}${back}`
  }
  const alleged = LIABILITY_ALLEGATION_LABELS[business.allegation]?.toLowerCase() ?? 'a claim'
  return `${business.claimantName ?? 'Someone'} claims ${alleged}.${business.lawsuitFiled ? ' A lawsuit was filed.' : ''}`
}

// What was damaged, as the customer reads it back (one item can itself contain commas).
const DAMAGED_WORDS = { houseDamaged: 'the house', otherStructuresDamaged: 'a garage, fence or shed', belongingsDamaged: 'your belongings' }

// A home claim's answers in plain sentences (LOB Phase 4b).
function homeSummary(home) {
  const damaged = Object.keys(DAMAGED_WORDS).filter((field) => home[field]).map((field) => DAMAGED_WORDS[field])
  const sentences = []
  if (damaged.length > 0) sentences.push(`Damaged: ${damaged.join('; ')}.`)
  if (home.stayedElsewhere)
    sentences.push(`You're staying somewhere else${home.stayedElsewhereSince ? ` since ${formatIncidentDate(home.stayedElsewhereSince)}` : ''}.`)
  if (home.safeToLiveIn != null) sentences.push(`Safe to live in now: ${home.safeToLiveIn ? 'yes' : 'no'}.`)
  sentences.push(
    home.fireDepartmentCalled
      ? `The fire department was called${home.fireReportNumber ? ` (report ${home.fireReportNumber})` : ''}.`
      : 'The fire department was not called.',
  )
  return sentences.join(' ')
}

// Home claims (LOB Phase 4c): what is paid now, what after the repair, and each payment. The proof due
// date shows with the documents still to come.
function HomePayments({ home, settlement }) {
  const heldBack = settlement?.heldBack
  const paid = settlement?.status === SETTLEMENT_STATUS.SETTLED
  return (
    <div className="claim-detail-payments" data-testid="home-payments">
      <div className="claim-detail-coverage-row">
        <span className="claim-detail-coverage-name">Approved now</span>
        <span className="claim-detail-coverage-amounts">{formatCurrency(home.approvedNow)}</span>
      </div>
      {home.afterRepairUpTo > 0 && (
        <div className="claim-detail-coverage-row">
          <span className="claim-detail-coverage-name">After the repair (up to)</span>
          <span className="claim-detail-coverage-amounts">{formatCurrency(home.afterRepairUpTo)}</span>
        </div>
      )}
      {paid && (
        <div className="claim-detail-coverage-row">
          <span className="claim-detail-coverage-name">
            Paid {formatEventDate(settlement.settledAt)}
            {settlement.reference ? ` · ${settlement.reference}` : ''}
          </span>
          <span className="claim-detail-coverage-amounts"><b>{formatCurrency(settlement.settlementAmount)}</b></span>
        </div>
      )}
      {heldBack?.secondPaidAt && (
        <div className="claim-detail-coverage-row">
          <span className="claim-detail-coverage-name">
            Paid {formatEventDate(heldBack.secondPaidAt)} after the repair
            {heldBack.secondPaymentReference ? ` · ${heldBack.secondPaymentReference}` : ''}
          </span>
          <span className="claim-detail-coverage-amounts"><b>{formatCurrency(heldBack.secondPaymentAmount)}</b></span>
        </div>
      )}
      {heldBack?.notPaid && (
        <div className="claim-detail-coverage-row">
          <span className="claim-detail-coverage-name">After the repair: not paid (no final invoice by {formatEventDate(heldBack.proofDueAt)})</span>
          <span className="claim-detail-coverage-amounts">$0</span>
        </div>
      )}
      {paid && heldBack && !heldBack.secondPaidAt && !heldBack.notPaid && (
        <p className="claim-detail-prose">
          <b>Send your final repair invoice by {formatEventDate(heldBack.proofDueAt)}</b> to receive up to {formatCurrency(heldBack.amount)} more.
          Upload the contractor&apos;s final invoice, and receipts for the belongings you replace, under Documents.
        </p>
      )}
      <p className="page-subtext">
        The amount now is what the damaged items are worth today, less your deductible. The rest is the wear on those items, paid once they
        are repaired or replaced.
      </p>
    </div>
  )
}

function buildDocumentRows(documents, openRequests, pendingDocuments = []) {
  const receivedRows = documents.map((doc) => ({
    key: `doc-${doc.id}`,
    kind: 'received',
    name: doc.fileName,
    typeLabel: CLAIM_DOCUMENT_TYPE_LABELS[doc.documentType],
    uploadedAt: doc.uploadedAt,
    documentId: doc.id,
  }))

  const promisedRows = pendingDocuments
    .filter((p) => !p.receivedAt)
    .map((p) => ({
      key: `promised-${p.id}`,
      kind: p.noLongerNeeded ? 'waived' : 'promised',
      name: PENDING_DOCUMENT_TITLES[p.documentType] ?? CLAIM_DOCUMENT_TYPE_LABELS[p.documentType],
      typeLabel: CLAIM_DOCUMENT_TYPE_LABELS[p.documentType],
      documentType: p.documentType,
      dueAt: p.dueAt,
      overdue: p.isOverdue,
    }))
  const promisedTypes = promisedRows.filter((r) => r.kind === 'promised').map((r) => r.documentType)

  const requestedRows = []
  openRequests.forEach((req) => {
    const requestedTypes = parseRequestedDocumentTypes(req.requestedDocumentTypes)
    const suppliedTypes = documents
      .filter((d) => d.informationRequestId === req.id)
      .map((d) => d.documentType)

    requestedTypes
      .filter((type) => !suppliedTypes.includes(type) && !promisedTypes.includes(type))
      .forEach((type) => {
        requestedRows.push({
          key: `req-${req.id}-${type}`,
          kind: 'requested',
          name: CLAIM_DOCUMENT_TYPE_LABELS[type],
          typeLabel: CLAIM_DOCUMENT_TYPE_LABELS[type],
          informationRequestId: req.id,
          documentType: type,
        })
      })
  })

  return [...receivedRows, ...promisedRows, ...requestedRows]
}

export default function ClaimDetail() {
  const { id } = useParams()
  const claimId = Number(id)
  const { user } = useAuth()

  const [claim, setClaim] = useState(null)
  usePageTitle(claim ? `Claim ${claim.claimNumber}` : 'Claim')
  const [infoRequests, setInfoRequests] = useState([])
  const [documents, setDocuments] = useState([])
  const [components, setComponents] = useState([])
  const [settlement, setSettlement] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  const [showAddDocument, setShowAddDocument] = useState(false)
  const [uploadingRowKey, setUploadingRowKey] = useState(null)
  // After sending a promised document: whether it was the kind of document expected.
  const [uploadNotice, setUploadNotice] = useState(null)
  const [showAllActivity, setShowAllActivity] = useState(false)

  const load = useCallback(() => {
    return Promise.all([
      apiFetch('/claims'),
      apiFetch('/informationrequests'),
      apiFetch('/claimdocuments'),
      apiFetch(`/claims/${claimId}/coverage-components`),
      // 404 until the adjuster starts settlement — nothing to show yet.
      apiFetch(`/claims/${claimId}/settlement`).catch(() => null),
    ]).then(([claims, allInfoRequests, allDocuments, claimComponents, claimSettlement]) => {
      const found = claims.find((c) => c.id === claimId)
      if (!found) {
        throw new Error(`Claim ${claimId} not found.`)
      }
      setClaim(found)
      setInfoRequests(allInfoRequests.filter((r) => r.claimId === claimId))
      setDocuments(allDocuments.filter((d) => d.claimId === claimId))
      setComponents(claimComponents)
      setSettlement(claimSettlement)
    })
  }, [claimId])

  useEffect(() => {
    if (user?.customerId == null) {
      return
    }

    setLoading(true)
    setError(null)
    load()
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }, [load, user?.customerId])

  if (loading) {
    return <LoadingState label="Loading claim..." />
  }

  if (error) {
    return (
      <div>
        <ErrorState message={error} onRetry={load} />
        <Link to="/customer" className="claim-detail-back">
          &larr; Back to Dashboard
        </Link>
      </div>
    )
  }

  const openRequests = infoRequests.filter((r) => r.status === INFORMATION_REQUEST_STATUS.OPEN)
  const openRequestsWithoutType = openRequests.filter(
    (r) => parseRequestedDocumentTypes(r.requestedDocumentTypes).length === 0,
  )
  const needsPoliceReport = claim.status === CLAIM_STATUS.WAITING_FOR_DOCUMENTS
  const hasActionRequired = needsPoliceReport || openRequests.length > 0
  const coverage = coverageStatus(claim)
  // A home claim's answers (LOB Phase 4b); null for a car claim.
  const home = claim.home ?? null
  // A Liability or Workers' Comp claim's facts (stage 5).
  const business = claim.business ?? null
  const activity = buildActivity(claim, infoRequests, documents, settlement)
  const activityDesc = [...activity].reverse()
  const visibleActivity = showAllActivity ? activityDesc : activityDesc.slice(0, 3)
  const documentRows = buildDocumentRows(documents, openRequests, claim.pendingDocuments)

  return (
    <div className="claim-detail-page">
      <Link to="/customer" className="claim-detail-back">
        &larr; Back to Dashboard
      </Link>

      <div className="claim-detail-titleblock">
        <div className="claim-detail-titleblock-top">
          <div>
            <h1 className="claim-detail-title">Claim {claim.claimNumber}</h1>
            <p className="claim-detail-subtitle">
              {claim.incidentTypeLabel} &bull; {formatIncidentDate(claim.incidentDate)}
            </p>
          </div>
          {claim.status === CLAIM_STATUS.CLOSED && isDenied(claim) ? (
            <span className="badge badge-error">Denied · Closed</span>
          ) : (
            <span className={`badge ${CLAIM_STATUS_BADGE[claim.status]}`}>{CLAIM_STATUS_LABELS[claim.status]}</span>
          )}
        </div>
        <ClaimTimeline claim={claim} settlement={settlement} />
      </div>

      {hasActionRequired && (
        <div className="claim-detail-block claim-detail-action-required">
          <h4>Action Required</h4>

          {needsPoliceReport && (
            <div className="claim-detail-action-item">
              <p className="claim-detail-action-message">
                This claim is on hold until the police report is provided.
              </p>
              <UploadForm
                claimId={claimId}
                informationRequestId={null}
                lockedDocumentType={0}
                onUploaded={load}
              />
            </div>
          )}

          {openRequestsWithoutType.map((req) => (
            <div className="claim-detail-action-item" key={req.id}>
              <p className="claim-detail-action-message">{req.message}</p>
              <UploadForm
                claimId={claimId}
                informationRequestId={req.id}
                lockedDocumentType={null}
                isHome={home != null}
                onUploaded={load}
              />
            </div>
          ))}

          {openRequests
            .filter((req) => parseRequestedDocumentTypes(req.requestedDocumentTypes).length > 0)
            .map((req) => (
              <div className="claim-detail-action-item" key={req.id}>
                <p className="claim-detail-action-message">{req.message}</p>
                <p className="page-subtext">See Documents below to upload what's needed.</p>
              </div>
            ))}
        </div>
      )}

      <div className="claim-detail-body">
        <div className="claim-detail-main">
          <div className="claim-detail-block claim-detail-block-plain">
            <h4>
              <DocumentIcon className="claim-detail-heading-icon" />
              Incident Details
            </h4>
            <p className="claim-detail-prose">
              {claim.incidentTypeLabel} on {formatIncidentDate(claim.incidentDate)} at{' '}
              {formatIncidentTime(claim.incidentTime)} {home ? 'at your home' : `near ${claim.incidentLocation}`}.{' '}
              {claim.incidentDescription} Estimated loss: {formatLoss(claim.estimatedLossAmount)}.
            </p>
            {home && <p className="claim-detail-prose">{homeSummary(home)}</p>}
            {business && <p className="claim-detail-prose">{businessSummary(business)}</p>}
          </div>

          <div className="claim-detail-block claim-detail-block-highlight">
            <h4>
              <ShieldIcon className="claim-detail-heading-icon" />
              Coverage &amp; Decision
            </h4>
            <span className={`badge ${coverage.badge}`}>{coverage.label}</span>
            <p className="claim-detail-prose">{coverage.sentence}</p>
            {home?.approvedNow != null && <HomePayments home={home} settlement={settlement} />}
            {!home?.approvedNow && settlement?.status === SETTLEMENT_STATUS.SETTLED && (
              <p className="claim-detail-settlement">
                <strong>Settled: {formatCurrency(settlement.settlementAmount)}</strong> on {formatEventDate(settlement.settledAt)}
                {settlement.reference && <span>Reference {settlement.reference}</span>}
              </p>
            )}

            {claim.claimCoverages?.length > 0 && (
              <ul className="claim-detail-coverage-list">
                {claim.claimCoverages.map((cc) => (
                  <li className="claim-detail-coverage-row" key={cc.id}>
                    <span className="claim-detail-coverage-name">
                      {COVERAGE_TYPE_LABELS[cc.policyCoverage.coverageType]}
                    </span>
                    <span className="claim-detail-coverage-amounts">
                      {formatCoverageAmounts(cc.policyCoverage)}
                    </span>
                  </li>
                ))}
              </ul>
            )}

            {/* Reported parts this claim can't pay, in plain words. */}
            {components.filter((c) => !c.isIncluded).map((c) => (
              <p className="claim-detail-prose" key={c.fact}>
                <b>{[...INCIDENT_FACTS, ...HOME_FACTS].find((f) => f.fact === c.fact)?.label}:</b>{' '}
                {c.coverageType == null
                  ? 'your adjuster will determine which coverage applies.'
                  : `${COVERAGE_TYPE_LABELS[c.coverageType]} isn't included on your policy, so this part can't be paid. We've recorded it for your adjuster.`}
              </p>
            ))}
          </div>

          <div className="claim-detail-block claim-detail-block-plain">
            <div className="claim-detail-block-heading-row">
              <h4>
                <DocumentIcon className="claim-detail-heading-icon" />
                Documents
              </h4>
              <button
                type="button"
                className="claim-detail-add-doc-btn"
                onClick={() => setShowAddDocument((prev) => !prev)}
              >
                <PlusIcon />
                {showAddDocument ? 'Cancel' : 'Add Document'}
              </button>
            </div>

            {documentRows.length === 0 ? (
              <p className="page-subtext">No documents uploaded yet.</p>
            ) : (
              <table className="claim-detail-document-table">
                <thead>
                  <tr>
                    <th>Document</th>
                    <th>Type</th>
                    <th>Status</th>
                    <th>Uploaded On</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {documentRows.map((row) => (
                    <tr key={row.key}>
                      <td>{row.name}</td>
                      <td>{row.typeLabel}</td>
                      <td>
                        {row.kind === 'received' ? (
                          <span className="badge badge-success">Received</span>
                        ) : row.kind === 'promised' ? (
                          <span className={`badge ${row.overdue ? 'badge-error' : 'badge-warning'}`}>
                            {row.overdue ? `Overdue · was due ${dueDay(row.dueAt)}` : `Still to come · due ${dueDay(row.dueAt)}`}
                          </span>
                        ) : row.kind === 'waived' ? (
                          <span className="badge">No longer needed</span>
                        ) : (
                          <span className="badge badge-warning">Requested</span>
                        )}
                      </td>
                      <td>{row.kind === 'received' ? formatEventDate(row.uploadedAt) : '—'}</td>
                      <td>
                        {row.kind === 'received' ? (
                          <a
                            className="claim-detail-document-view"
                            href={`${API_BASE_URL}/claimdocuments/${row.documentId}/file`}
                            target="_blank"
                            rel="noreferrer"
                          >
                            View
                          </a>
                        ) : row.kind === 'waived' ? null : uploadingRowKey === row.key ? (
                          <DocumentTypeUpload
                            claimId={claimId}
                            informationRequestId={row.informationRequestId}
                            documentType={row.documentType}
                            onUploaded={(doc) => {
                              load()
                              setUploadingRowKey(null)
                              if (row.kind === 'promised') {
                                const what = row.name.toLowerCase()
                                setUploadNotice(
                                  doc?.readCheck === DOCUMENT_READ_CHECK.NOT_THIS_KIND
                                    ? { bad: true, text: `${doc.fileName} doesn't look like a ${what}. It's saved with your documents, but your ${what} is still needed. Please upload the ${what} itself.` }
                                    : { bad: false, text: `Thanks, your ${what} is received.` },
                                )
                              }
                            }}
                          />
                        ) : (
                          <button
                            type="button"
                            className="claim-detail-document-upload-btn"
                            onClick={() => setUploadingRowKey(row.key)}
                          >
                            Upload
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}

            {uploadNotice && (
              <p className={uploadNotice.bad ? 'error-text' : 'page-subtext'} role="status">
                {uploadNotice.text}
              </p>
            )}

            {documentRows.some((row) => row.kind === 'promised' && row.documentType === CLAIM_DOCUMENT_TYPE.POLICE_REPORT) && (
              <p className="page-subtext">The police department usually sends the report within 3 to 10 business days.</p>
            )}

            {showAddDocument && (
              <UploadForm
                claimId={claimId}
                informationRequestId={null}
                lockedDocumentType={null}
                isHome={home != null}
                onUploaded={() => {
                  load()
                  setShowAddDocument(false)
                }}
              />
            )}
          </div>
        </div>

        <div className="claim-detail-sidebar">
          <div className="claim-detail-fact-block">
            {business ? (
              <h4>
                <ShieldIcon className="claim-detail-heading-icon" />
                Business &amp; Policy
              </h4>
            ) : home ? (
              <h4>
                <HomeIcon className="claim-detail-heading-icon" />
                Home &amp; Policy
              </h4>
            ) : (
              <h4>
                <CarIcon className="claim-detail-heading-icon" />
                Vehicle &amp; Policy
              </h4>
            )}
            <p className="claim-detail-fact-title">
              {business ? business.businessName : home ? `⌂ ${home.address}` : formatVehicle(claim.vehicle)}
            </p>
            <p className="claim-detail-fact-sub">Policy #{claim.policy?.policyNumber}</p>
          </div>

          <div className="claim-detail-fact-block">
            <h4>
              <ContactCircleIcon className="claim-detail-heading-icon" />
              Claim Representative
            </h4>
            {claim.assignedEmployee ? (
              <>
                <p className="claim-detail-fact-title">
                  {claim.assignedEmployee.firstName} {claim.assignedEmployee.lastName}
                </p>
                <p className="claim-detail-fact-sub">Adjuster</p>
                {claim.assignedEmployee.email && (
                  <p className="claim-detail-fact-sub">{claim.assignedEmployee.email}</p>
                )}
              </>
            ) : (
              <p className="claim-detail-fact-sub">Not yet assigned</p>
            )}
          </div>
        </div>
      </div>

      <div className="claim-detail-block claim-detail-block-plain claim-detail-updates">
        <h4>
          <ClockIcon className="claim-detail-heading-icon" />
          Recent Updates
        </h4>
        <ul className="claim-activity-list">
          {visibleActivity.map((event, index) => (
            <li className="claim-activity-item" key={index}>
              <span className="claim-activity-dot" />
              <span className="claim-activity-text">
                {event.text}
                <span className="claim-activity-date">{formatEventDate(event.date)}</span>
              </span>
            </li>
          ))}
        </ul>
        {activityDesc.length > 3 && (
          <button
            type="button"
            className="claim-detail-view-all-btn"
            onClick={() => setShowAllActivity((prev) => !prev)}
          >
            {showAllActivity ? 'Show Less' : 'View All Activity'}
            <ArrowRightIcon />
          </button>
        )}
      </div>
    </div>
  )
}
