import { useEffect, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import { VEHICLE_REQUEST_KIND, VEHICLE_REQUEST_STATUS,
  CLAIM_DOCUMENT_TYPE_LABELS,
  CLAIM_STATUS,
  COVERAGE_TYPE,
  INFORMATION_REQUEST_STATUS,
  formatCurrency,
  formatVehicle,
  parseRequestedDocumentTypes,
  policyVehicles,
  claimSubject,
  familyOf,
  PRODUCT_FAMILY,
  PRODUCT_LINE_LABELS,
  currentTermCoverages,
} from '../../api/enums'
import { formatIncidentDate } from '../../utils/formatDate'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import ReportClaimModal from './reportClaim/ReportClaimModal'
import { AddPolicyModal, AddVehicleModal, RemoveVehicleModal } from './PolicyModals'
import { useUnreadMessages } from '../../api/messages'
import UnfinishedClaimRow from './UnfinishedClaimRow'
import { dueDay, outstandingDocuments, pendingDocumentName } from '../../api/pendingDocuments'
import { ClaimTimeline } from './ClaimProgress'
import './CustomerDashboard.css'

const CLAIMS_PER_PAGE = 5

// The customer's view of where each claim stands. Every claim is in exactly one stage.
const STAGES = [
  { id: 'submitted', label: 'Submitted', color: '#c9b8e6', pill: 'cd-pill-grey' },
  { id: 'review', label: 'In review', color: '#8e6cc8', pill: 'cd-pill-purple' },
  { id: 'waiting', label: 'Waiting on you', color: '#d9822b', pill: 'cd-pill-pink' },
  { id: 'decided', label: 'Decided', color: '#5b3f8f', pill: 'cd-pill-purple' },
  { id: 'closed', label: 'Closed', color: '#2f1d55', pill: 'cd-pill-green' },
]

function claimStage(claim) {
  switch (claim.status) {
    case CLAIM_STATUS.WAITING_FOR_DOCUMENTS:
    case CLAIM_STATUS.MORE_INFO_REQUIRED:
      return 'waiting'
    case CLAIM_STATUS.UNDER_REVIEW:
      return 'review'
    case CLAIM_STATUS.APPROVED:
    case CLAIM_STATUS.DENIED:
    case CLAIM_STATUS.SETTLEMENT_IN_PROGRESS:
      return 'decided'
    case CLAIM_STATUS.CLOSED:
      return 'closed'
    default:
      return 'submitted'
  }
}

const stageOf = (claim) => STAGES.find((s) => s.id === claimStage(claim))

function adjusterName(claim) {
  return claim.assignedEmployee ? `${claim.assignedEmployee.firstName} ${claim.assignedEmployee.lastName}` : null
}

// One plain sentence about what happens next, for the tracker.
function nextStep(claim) {
  const adjuster = adjusterName(claim) ?? 'An adjuster'
  switch (claim.status) {
    case CLAIM_STATUS.WAITING_FOR_DOCUMENTS:
      return 'Upload the police report so the review can start'
    case CLAIM_STATUS.MORE_INFO_REQUIRED:
      return 'Upload the documents your adjuster asked for'
    case CLAIM_STATUS.NEW:
      return `${adjuster} will start the review soon`
    case CLAIM_STATUS.UNDER_REVIEW:
      return claim.reviewCompleted ? `${adjuster} is preparing the decision` : `${adjuster} is reviewing your claim`
    case CLAIM_STATUS.APPROVED:
      return 'Your settlement will start soon'
    case CLAIM_STATUS.SETTLEMENT_IN_PROGRESS:
      return 'Your settlement is being processed'
    case CLAIM_STATUS.DENIED:
      return 'See the explanation on the claim page'
    default:
      return 'Nothing more to do'
  }
}

// "$1,000 (Collision, Comprehensive)" from the policy's included physical-damage coverages.
function deductibleSummary(policy) {
  const coverages = currentTermCoverages(policy)
  const home = coverages.find((c) => c.isIncluded && c.deductible != null && c.coverageType === COVERAGE_TYPE.DWELLING)
  if (home) return `${formatCurrency(home.deductible)} (per claim)`
  const physical = coverages.filter(
    (c) =>
      c.isIncluded &&
      c.deductible != null &&
      (c.coverageType === COVERAGE_TYPE.COLLISION || c.coverageType === COVERAGE_TYPE.COMPREHENSIVE)
  )
  if (physical.length === 0) return '—'
  const amounts = [...new Set(physical.map((c) => c.deductible))]
  const names = physical.map((c) => (c.coverageType === COVERAGE_TYPE.COLLISION ? 'Collision' : 'Comprehensive'))
  return `${amounts.map(formatCurrency).join(' / ')} (${names.join(', ')})`
}

export default function CustomerDashboard() {
  const { user } = useAuth()
  const [claims, setClaims] = useState([])
  const [informationRequests, setInformationRequests] = useState([])
  const [policies, setPolicies] = useState([])
  const [draft, setDraft] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  // null (closed), 'new' or 'resume' (opened from the Unfinished claim row).
  const [reportMode, setReportMode] = useState(null)
  // C1/C2: add a policy, add or remove a car ({ kind, policy, link }), and the confirmation line.
  const location = useLocation()
  // "Add this policy" in a message lands here with ?addPolicy=PA06 (older emails: POL-xxxx).
  const [policyModal, setPolicyModal] = useState(() => {
    const number = new URLSearchParams(location.search).get('addPolicy')
    return number ? { kind: 'policy', number } : null
  })
  const unreadMessages = useUnreadMessages()
  const [vehicleRequests, setVehicleRequests] = useState([])
  const navigate = useNavigate()
  const [notice, setNotice] = useState(location.state?.welcome ? { title: 'Account created.', text: 'Welcome to ClaimSphere.' } : null)

  // Panels
  const [claimsOpen, setClaimsOpen] = useState(false)
  const [policiesOpen, setPoliciesOpen] = useState(false)
  const [trackOpen, setTrackOpen] = useState(false)
  const [tab, setTab] = useState('open')
  const [stageFilter, setStageFilter] = useState(null)
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [trackedId, setTrackedId] = useState('')
  const [trackedSettlement, setTrackedSettlement] = useState(null)

  function load() {
    if (user?.customerId == null) {
      return
    }

    setLoading(true)
    setError(null)
    Promise.all([
      apiFetch('/claims'),
      apiFetch('/informationrequests'),
      apiFetch('/policies'),
      apiFetch('/claimdrafts/mine').catch(() => null),
      apiFetch('/customer/vehicle-requests').catch(() => []),
    ])
      .then(([claimsData, requestsData, policiesData, draftData, vehicleData]) => {
        setClaims(claimsData)
        setInformationRequests(requestsData)
        setPolicies(policiesData)
        setDraft(draftData)
        setVehicleRequests(vehicleData)
      })
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(load, [user?.customerId])

  // The tracker's Settlement step needs the claim's settlement (404 until it starts).
  useEffect(() => {
    if (!trackedId) return
    let cancelled = false
    apiFetch(`/claims/${trackedId}/settlement`)
      .then((s) => !cancelled && setTrackedSettlement(s))
      .catch(() => !cancelled && setTrackedSettlement(null))
    return () => {
      cancelled = true
    }
  }, [trackedId])

  // No draft is a 404, which just means there's nothing unfinished.
  function refreshDraft() {
    apiFetch('/claimdrafts/mine')
      .then(setDraft)
      .catch(() => setDraft(null))
  }

  // A submitted claim changes the claims list too, so reload everything; otherwise only
  // the unfinished-claim row can have changed.
  function closeReportClaim({ submitted = false } = {}) {
    setReportMode(null)
    if (submitted) {
      load()
    } else {
      refreshDraft()
    }
  }

  if (loading) {
    return <LoadingState label="Loading dashboard..." />
  }

  if (error) {
    return <ErrorState message={error} onRetry={load} />
  }

  const firstName = user?.displayName?.split(' ')[0] ?? ''
  const claimsById = new Map(claims.map((claim) => [claim.id, claim]))

  // Needs your action: open information requests, documents the customer promised to send later
  // (overdue ones in red), and older claims still on hold for the police report.
  const actions = [
    ...informationRequests
      .filter((r) => r.status === INFORMATION_REQUEST_STATUS.OPEN && claimsById.has(r.claimId))
      .map((r) => {
        const types = parseRequestedDocumentTypes(r.requestedDocumentTypes)
        return {
          key: `req-${r.id}`,
          claim: claimsById.get(r.claimId),
          detail: types.length > 0 ? types.map((t) => CLAIM_DOCUMENT_TYPE_LABELS[t]).join(', ') : r.message,
        }
      }),
    ...claims.flatMap((c) =>
      outstandingDocuments(c).map((p) => ({
        key: `promised-${p.id}`,
        claim: c,
        overdue: p.isOverdue,
        detail: p.isOverdue
          ? `Your ${pendingDocumentName(p.documentType)} was due ${dueDay(p.dueAt)}. Please upload it, or contact your adjuster if it's delayed.`
          : `Upload your ${pendingDocumentName(p.documentType)} by ${dueDay(p.dueAt)}. Your claim can't be decided until it arrives.`,
      })),
    ),
    ...claims
      .filter((c) => c.status === CLAIM_STATUS.WAITING_FOR_DOCUMENTS && (c.pendingDocuments ?? []).length === 0)
      .map((c) => ({ key: `police-${c.id}`, claim: c, detail: 'Police report needed before review can start' })),
  ]

  const counts = STAGES.map((s) => ({ ...s, count: claims.filter((c) => claimStage(c) === s.id).length }))
  const maxCount = Math.max(1, ...counts.map((c) => c.count))
  const openCount = claims.filter((c) => claimStage(c) !== 'closed').length
  const closedCount = claims.length - openCount
  const waitingCount = counts.find((c) => c.id === 'waiting').count

  // My claims panel: Open/Closed tab, optional stage filter from the glance bars, search, pages.
  const query = search.trim().toLowerCase()
  const listed = claims
    .filter((c) => (tab === 'closed' ? claimStage(c) === 'closed' : claimStage(c) !== 'closed'))
    .filter((c) => !stageFilter || claimStage(c) === stageFilter)
    .filter(
      (c) => !query || c.claimNumber.toLowerCase().includes(query) || c.incidentTypeLabel.toLowerCase().includes(query)
    )
    .sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt))
  const totalPages = Math.max(1, Math.ceil(listed.length / CLAIMS_PER_PAGE))
  const currentPage = Math.min(page, totalPages)
  const pageClaims = listed.slice((currentPage - 1) * CLAIMS_PER_PAGE, currentPage * CLAIMS_PER_PAGE)

  function filterByStage(stageId) {
    setClaimsOpen(true)
    setStageFilter(stageId)
    setTab(stageId === 'closed' ? 'closed' : 'open')
    setSearch('')
    setPage(1)
  }

  // Track a claim: open claims first, newest first.
  const trackable = [...claims].sort(
    (a, b) =>
      (claimStage(a) === 'closed') - (claimStage(b) === 'closed') || new Date(b.createdAt) - new Date(a.createdAt)
  )
  const tracked = claims.find((c) => String(c.id) === trackedId)
  const activePolicies = policies.filter((p) => p.isActive).length
  const vehicleCount = policies.reduce((n, p) => n + policyVehicles(p).length, 0)
  const homeCount = policies.filter((p) => p.isActive && p.insuredProperty).length
  // A claim needs a policy with a car on it (C1, C2).
  const canReport = policies.some((p) => p.canReportClaims && (policyVehicles(p).length > 0 || p.insuredProperty))
  const isWelcome = location.state?.welcome && policies.length === 0
  const shortDay = (d) => new Date(`${d}T00:00:00`).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
  const todayIso = new Date().toISOString().slice(0, 10)

  function closeNotice() {
    setNotice(null)
    if (location.state?.welcome) navigate(location.pathname, { replace: true, state: null })
  }

  return (
    <div className="customer-dashboard">
      <h1 className="cd-title">
        {isWelcome ? 'Welcome' : 'Welcome back'}
        {firstName && `, ${firstName}`}
      </h1>

      {notice && (
        <div className="cd-notice" role="status">
          <span>
            <b>✓ {notice.title}</b> {notice.text}
          </span>
          <button type="button" className="cd-notice-close" onClick={closeNotice} aria-label="Dismiss">
            ×
          </button>
        </div>
      )}

      {unreadMessages > 0 && (
        <Link to="/customer/messages" className="cd-messages">
          You have {unreadMessages} new {unreadMessages === 1 ? 'message' : 'messages'}. <b>Open Messages →</b>
        </Link>
      )}

      <section className="cd-banner">
        <div>
          <b>Something happened to your vehicle?</b>
          <span>
            {canReport
              ? 'Report a claim in a few minutes. Your progress is saved, so you can finish later.'
              : policies.length === 0
                ? 'Add your policy first, then you can report a claim.'
                : 'Add a vehicle to your policy first, then you can report a claim.'}
          </span>
        </div>
        <button type="button" onClick={() => setReportMode('new')} disabled={!canReport}>
          + Submit a New Claim
        </button>
      </section>

      {policies.length === 0 && (
        <section className="cd-add-policy">
          <b>Add your policy</b>
          <span>Got a policy with us? Add it with its policy number and you&apos;re ready to report claims. You can add more policies any time.</span>
          <button type="button" className="cd-btn" onClick={() => setPolicyModal({ kind: 'policy' })}>
            + Add a policy
          </button>
        </section>
      )}

      <div className="cd-row-2">
        <section className="cd-panel cd-glance">
          <div className="cd-panel-top">
            <p className="cd-label">My claims at a glance</p>
            <span className="cd-muted">
              <b className="cd-big">{claims.length}</b> {claims.length === 1 ? 'claim' : 'claims'}
            </span>
          </div>
          <div className="cd-bars">
            {counts.map((c) => (
              <button
                type="button"
                key={c.id}
                className="cd-bar"
                onClick={() => filterByStage(c.id)}
                title={`${c.label}: ${c.count} ${c.count === 1 ? 'claim' : 'claims'}`}
              >
                <span className="cd-bar-name">{c.label}</span>
                <span className="cd-bar-track">
                  {c.count > 0 && (
                    <span className="cd-bar-fill" style={{ width: `${(c.count / maxCount) * 100}%`, background: c.color }} />
                  )}
                </span>
                <b className="cd-bar-count">{c.count}</b>
              </button>
            ))}
          </div>
          <span className="cd-muted cd-small">Click a row to open those claims in My claims below.</span>
        </section>

        <div className="cd-stack">
          {draft && (
            <UnfinishedClaimRow
              draft={draft}
              policies={policies}
              onResume={() => setReportMode('resume')}
              onDiscarded={() => setDraft(null)}
            />
          )}
          {actions.map((a) => (
            <div className={`cd-action${a.overdue ? ' cd-action-late' : ''}`} key={a.key}>
              <span className={`cd-tag ${a.overdue ? 'cd-tag-red' : 'cd-tag-pink'}`}>{a.overdue ? 'Overdue' : 'Needs your action'}</span>
              <div className="cd-action-body">
                <div>
                  <b>
                    {a.claim.claimNumber} · {a.claim.incidentTypeLabel}
                  </b>
                  <span>{a.detail}</span>
                </div>
                <Link className="cd-btn" to={`/customer/claims/${a.claim.id}`}>
                  Upload
                </Link>
              </div>
            </div>
          ))}
          {!draft && actions.length === 0 && (
            <div className="cd-allset">
              <b>You're all set.</b>
              <span>No actions are required right now.</span>
            </div>
          )}
        </div>
      </div>

      <div className="cd-row-3">
        <section className="cd-panel cd-collapsible" data-testid="my-claims-panel">
          <button type="button" className="cd-panel-head" onClick={() => setClaimsOpen(!claimsOpen)} aria-expanded={claimsOpen}>
            <span>
              <span className="cd-label">My claims</span>
              <b>
                {openCount} open{waitingCount > 0 && <span className="cd-pink"> · {waitingCount} needs you</span>} ·{' '}
                {closedCount} closed
              </b>
            </span>
            <span className="cd-arrow">{claimsOpen ? '▴' : '▾'}</span>
          </button>
          {claimsOpen && (
            <div className="cd-panel-body">
              <div className="cd-tools">
                <button
                  type="button"
                  className={`cd-chip${tab === 'open' ? ' cd-chip-on' : ''}`}
                  onClick={() => {
                    setTab('open')
                    setStageFilter(null)
                    setPage(1)
                  }}
                >
                  Open · {openCount}
                </button>
                <button
                  type="button"
                  className={`cd-chip${tab === 'closed' ? ' cd-chip-on' : ''}`}
                  onClick={() => {
                    setTab('closed')
                    setStageFilter(null)
                    setPage(1)
                  }}
                >
                  Closed · {closedCount}
                </button>
                <input
                  type="search"
                  className="cd-search"
                  placeholder="Claim number"
                  aria-label="Search claims"
                  value={search}
                  onChange={(e) => {
                    setSearch(e.target.value)
                    setPage(1)
                  }}
                />
              </div>
              {stageFilter && (
                <div className="cd-filter">
                  Showing: <span className="cd-pill cd-pill-purple">{STAGES.find((s) => s.id === stageFilter).label}</span>
                  <button type="button" onClick={() => setStageFilter(null)}>
                    clear
                  </button>
                </div>
              )}
              {pageClaims.length === 0 ? (
                <p className="cd-muted cd-empty">
                  {claims.length === 0 ? "You don't have any claims yet." : 'No claims match.'}
                </p>
              ) : (
                <ul className="cd-list">
                  {pageClaims.map((claim) => {
                    const stage = stageOf(claim)
                    return (
                      <li key={claim.id} className="cd-item">
                        <b>{claim.claimNumber}</b>
                        <span className={`cd-pill ${stage.pill}`}>{stage.label}</span>
                        <span className="cd-item-sub">
                          {claim.incidentTypeLabel} · {claimSubject(claim)} · {formatIncidentDate(claim.incidentDate)}
                        </span>
                        <Link to={`/customer/claims/${claim.id}`} className="cd-link">
                          See more details →
                        </Link>
                      </li>
                    )
                  })}
                </ul>
              )}
              <div className="cd-pages">
                <span>
                  {listed.length === 0
                    ? 'Showing 0 claims'
                    : `Showing ${(currentPage - 1) * CLAIMS_PER_PAGE + 1}–${Math.min(currentPage * CLAIMS_PER_PAGE, listed.length)} of ${listed.length}`}
                </span>
                {totalPages > 1 && (
                  <span className="cd-page-buttons">
                    <button type="button" disabled={currentPage === 1} onClick={() => setPage(currentPage - 1)}>
                      ‹ Prev
                    </button>
                    <button type="button" disabled={currentPage === totalPages} onClick={() => setPage(currentPage + 1)}>
                      Next ›
                    </button>
                  </span>
                )}
              </div>
            </div>
          )}
        </section>

        <section className="cd-panel cd-collapsible">
          <button type="button" className="cd-panel-head" onClick={() => setPoliciesOpen(!policiesOpen)} aria-expanded={policiesOpen}>
            <span>
              <span className="cd-label">My policies</span>
              <b>
                {activePolicies} active · {vehicleCount} {vehicleCount === 1 ? 'vehicle' : 'vehicles'}
                {homeCount > 0 && ` · ${homeCount} ${homeCount === 1 ? 'home' : 'homes'}`}
              </b>
            </span>
            <span className="cd-arrow">{policiesOpen ? '▴' : '▾'}</span>
          </button>
          {policiesOpen && (
            <div className="cd-panel-body">
              {policies.length === 0 ? (
                <p className="cd-muted cd-empty">You don't have any policies yet.</p>
              ) : (
                <ul className="cd-list">
                  {policies.map((policy) => (
                    <li key={policy.id} className="cd-policy">
                      <div className="cd-policy-top">
                        <b>{policy.policyNumber}</b>
                        <span className={`cd-pill ${policy.isActive ? 'cd-pill-green' : 'cd-pill-grey'}`}>
                          {policy.isActive ? 'Active' : 'Inactive'}
                        </span>
                      </div>
                      <dl className="cd-kv">
                        {familyOf(policy.productLine) !== PRODUCT_FAMILY.AUTO && policy.insuredBusiness ? (
                          <>
                            <dt>Business</dt>
                            <dd>
                              {policy.insuredBusiness.legalName}
                              <span className="cd-muted"> · {PRODUCT_LINE_LABELS[policy.productLine]}</span>
                            </dd>
                          </>
                        ) : policy.insuredProperty ? (
                          <>
                            <dt>Home</dt>
                            <dd>
                              {policy.insuredProperty.street}, {policy.insuredProperty.city}, {policy.insuredProperty.state} {policy.insuredProperty.zip}
                            </dd>
                          </>
                        ) : (
                          <>
                        <dt>Vehicles</dt>
                        <dd className="cd-cars">
                          {(policy.policyVehicles ?? [])
                            .filter((pv) => pv.vehicle && (!pv.coveredUntil || pv.coveredUntil >= todayIso))
                            .map((pv) => (
                              <span key={pv.id} className="cd-car">
                                {formatVehicle(pv.vehicle)}
                                {pv.coveredFrom && pv.coveredFrom > todayIso && <span className="cd-pill cd-pill-amber">from {shortDay(pv.coveredFrom)}</span>}
                                {pv.coveredUntil && <span className="cd-pill cd-pill-grey">until {shortDay(pv.coveredUntil)}</span>}
                                {!pv.coveredUntil && (
                                  <button type="button" className="cd-mini-link" onClick={() => setPolicyModal({ kind: 'remove', policy, link: pv })}>
                                    Remove
                                  </button>
                                )}
                              </span>
                            ))}
                          {vehicleRequests
                            .filter((r) => r.policyNumber === policy.policyNumber && r.status === VEHICLE_REQUEST_STATUS.NEEDS_REVIEW)
                            .map((r) => (
                              <span key={`r${r.id}`} className="cd-car">
                                {r.vehicle} <span className="cd-pill cd-pill-amber">{r.kind === VEHICLE_REQUEST_KIND.ADD ? 'being checked' : 'removal being checked'}</span>
                              </span>
                            ))}
                          {vehicleRequests
                            .filter((r) => r.policyNumber === policy.policyNumber && r.status === VEHICLE_REQUEST_STATUS.DECLINED)
                            .slice(0, 1)
                            .map((r) => (
                              <span key={`d${r.id}`} className="cd-car cd-declined">
                                {r.vehicle}: not added. {r.decisionReason}
                              </span>
                            ))}
                          {policyVehicles(policy).length === 0 && !vehicleRequests.some((r) => r.policyNumber === policy.policyNumber && r.status === VEHICLE_REQUEST_STATUS.NEEDS_REVIEW) && (
                            <i>No vehicles yet</i>
                          )}
                        </dd>
                          </>
                        )}
                        <dt>Period</dt>
                        <dd>
                          {formatIncidentDate(policy.effectiveDate)} – {formatIncidentDate(policy.expirationDate)}
                        </dd>
                        <dt>Deductible</dt>
                        <dd>{deductibleSummary(policy)}</dd>
                      </dl>
                      <span className="cd-policy-actions">
                        {policy.isActive && familyOf(policy.productLine) === PRODUCT_FAMILY.AUTO && (
                          <button type="button" className="cd-mini-link" onClick={() => setPolicyModal({ kind: 'vehicle', policy })}>
                            + Add a vehicle
                          </button>
                        )}
                        <Link to={`/customer/policies/${policy.id}`} className="cd-link">
                          See more details →
                        </Link>
                      </span>
                    </li>
                  ))}
                </ul>
              )}
              <button type="button" className="cd-mini-link cd-add-another" onClick={() => setPolicyModal({ kind: 'policy' })}>
                {policies.length === 0 ? '+ Add a policy' : '+ Add another policy'}
              </button>
            </div>
          )}
        </section>

        <section className="cd-panel cd-collapsible">
          <button type="button" className="cd-panel-head" onClick={() => setTrackOpen(!trackOpen)} aria-expanded={trackOpen}>
            <span>
              <span className="cd-label">Track a claim</span>
              <b>See where a claim is</b>
            </span>
            <span className="cd-arrow">{trackOpen ? '▴' : '▾'}</span>
          </button>
          {trackOpen && (
            <div className="cd-panel-body cd-track">
              <label className="cd-field">
                Choose a claim
                <select
                  value={trackedId}
                  onChange={(e) => {
                    setTrackedSettlement(null)
                    setTrackedId(e.target.value)
                  }}
                >
                  <option value="">Choose a claim…</option>
                  {trackable.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.claimNumber} · {c.incidentTypeLabel}
                      {claimStage(c) === 'waiting' ? ' (needs you)' : ''}
                    </option>
                  ))}
                </select>
              </label>
              {tracked && (
                <div className="cd-tracked">
                  <div className="cd-tracked-top">
                    <span>
                      <b>{tracked.claimNumber}</b>
                      <span className="cd-item-sub">
                        {tracked.incidentTypeLabel} · {claimSubject(tracked)}
                      </span>
                    </span>
                    <span className={`cd-pill ${stageOf(tracked).pill}`}>{stageOf(tracked).label}</span>
                  </div>
                  <ClaimTimeline claim={tracked} settlement={trackedSettlement} />
                  <dl className="cd-kv cd-kv-stack">
                    <dt>What happens next</dt>
                    <dd>{nextStep(tracked)}</dd>
                    <dt>Your adjuster</dt>
                    <dd>
                      {adjusterName(tracked)
                        ? `${adjusterName(tracked)} · ${tracked.assignedEmployee.email}`
                        : 'Not yet assigned'}
                    </dd>
                  </dl>
                  <Link to={`/customer/claims/${tracked.id}`} className="cd-link">
                    See more details →
                  </Link>
                </div>
              )}
            </div>
          )}
        </section>
      </div>

      {policyModal?.kind === 'policy' && (
        <AddPolicyModal
          initialNumber={policyModal.number}
          onClose={() => {
            setPolicyModal(null)
            if (location.search) navigate(location.pathname, { replace: true })
          }}
          onAdded={(number) => {
            setPolicyModal(null)
            if (location.search) navigate(location.pathname, { replace: true })
            setNotice({ title: `Policy ${number} added.`, text: 'Add a vehicle if it has none, then you can report claims.' })
            setPoliciesOpen(true)
            load()
          }}
        />
      )}
      {policyModal?.kind === 'vehicle' && (
        <AddVehicleModal
          policy={policyModal.policy}
          onClose={() => setPolicyModal(null)}
          onDone={() => {
            setPolicyModal(null)
            load()
          }}
        />
      )}
      {policyModal?.kind === 'remove' && (
        <RemoveVehicleModal
          policy={policyModal.policy}
          link={policyModal.link}
          onClose={() => setPolicyModal(null)}
          onDone={(r) => {
            setPolicyModal(null)
            setNotice(r.status === VEHICLE_REQUEST_STATUS.APPLIED
              ? { title: `${r.vehicle} will be removed.`, text: `It's covered until the end of ${shortDay(r.endDate)}.` }
              : { title: 'Removal requested.', text: 'A senior adjuster will look at it first.' })
            load()
          }}
        />
      )}
      {reportMode && <ReportClaimModal onClose={closeReportClaim} resumeOnOpen={reportMode === 'resume'} />}
    </div>
  )
}
