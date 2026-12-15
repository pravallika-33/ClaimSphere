import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import {
  CLAIM_STATUS,
  CLAIM_STATUS_LABELS,
  CLAIM_SEVERITY_LABELS,
  COVERAGE_TYPE_LABELS,
  INFORMATION_REQUEST_STATUS,
  PRODUCT_LINE_LABELS,
  RISK_LEVEL,
  RISK_LEVEL_LABELS,
  VEHICLE_CLASS_LABELS,
  claimSubject,
  formatLoss,
} from '../../api/enums'
import { CLAIM_STAGES, claimStage, isOpenClaim } from '../../api/claimStages'
import { dueDay, outstandingDocuments, pendingDocumentName, PENDING_DOCUMENT_TITLES } from '../../api/pendingDocuments'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import EmptyState from '../../components/states/EmptyState'
import './AssignedClaims.css'
import './claimReview/riskLevel.css'
import './claimReview/autoApproval.css'

const PAGE_SIZE = 20

// Quick filters: Open, one per work stage (shared with the Dashboard), and All.
const FILTERS = [
  { id: 'open', label: 'Open', test: isOpenClaim },
  ...CLAIM_STAGES.map((stage) => ({ id: stage.id, label: stage.label, test: (c) => claimStage(c) === stage.id })),
  { id: 'docs', label: 'Documents due', test: (c) => isOpenClaim(c) && outstandingDocuments(c).length > 0 },
  { id: 'risk', label: 'High risk', test: (c) => isOpenClaim(c) && c.riskLevel === RISK_LEVEL.HIGH },
  { id: 'auto', label: 'Approved automatically', test: (c) => c.autoApprovedAt != null },
  { id: 'all', label: 'All', test: () => true },
]

function filterById(id) {
  return FILTERS.find((f) => f.id === id)
}

const SORT_OPTIONS = [
  { value: 'priority', label: 'Sort: priority' },
  { value: 'newest', label: 'Sort: newest' },
  { value: 'oldest', label: 'Sort: oldest' },
  { value: 'severity', label: 'Sort: severity' },
]

const STATUS_BADGE = {
  [CLAIM_STATUS.NEW]: 'cs-badge-grey',
  [CLAIM_STATUS.UNDER_REVIEW]: 'cs-badge-purple',
  [CLAIM_STATUS.MORE_INFO_REQUIRED]: 'cs-badge-teal',
  [CLAIM_STATUS.APPROVED]: 'cs-badge-green',
  [CLAIM_STATUS.SETTLEMENT_IN_PROGRESS]: 'cs-badge-green',
  [CLAIM_STATUS.DENIED]: 'cs-badge-red',
  [CLAIM_STATUS.CLOSED]: 'cs-badge-grey',
  [CLAIM_STATUS.WAITING_FOR_DOCUMENTS]: 'cs-badge-amber',
}

const SEVERITY_DOT = ['cs-dot-low', 'cs-dot-med', 'cs-dot-high']

function shortDate(iso) {
  return new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
}

// Contextual action per status; every action opens the same claim review, which owns every
// transition.
function actionLabel(status) {
  switch (status) {
    case CLAIM_STATUS.NEW:
      return 'Start review'
    case CLAIM_STATUS.UNDER_REVIEW:
      return 'Continue'
    case CLAIM_STATUS.APPROVED:
      return 'Settle'
    case CLAIM_STATUS.SETTLEMENT_IN_PROGRESS:
      return 'Continue settlement'
    case CLAIM_STATUS.DENIED:
      return 'Close'
    default:
      return 'View'
  }
}

// A short note under the status: where an open claim stands.
function statusNote(claim) {
  if (claim.status === CLAIM_STATUS.MORE_INFO_REQUIRED) {
    const open = (claim.informationRequests ?? []).find((r) => r.status === INFORMATION_REQUEST_STATUS.OPEN)
    return open ? `Information requested ${shortDate(open.createdAt)}` : null
  }
  if (claim.status !== CLAIM_STATUS.UNDER_REVIEW) return null
  if (claim.evaluationCompletedAt) return 'Evaluation finalized'
  if (claim.verificationCompletedAt) return 'Verification complete'
  return null
}

// A document the customer promised to send later: when it's due, or that it's overdue.
function promisedNote(claim) {
  if (!isOpenClaim(claim)) return null
  const outstanding = outstandingDocuments(claim)
  const overdue = outstanding.find((p) => p.isOverdue)
  if (overdue) return { late: true, text: `Overdue · ${pendingDocumentName(overdue.documentType)} was due ${dueDay(overdue.dueAt)}` }
  if (outstanding.length > 0) {
    const next = outstanding[0]
    return { late: false, text: `${PENDING_DOCUMENT_TITLES[next.documentType]} due ${dueDay(next.dueAt)}` }
  }
  return null
}

// Deterministic sort rules (no invented "priority score"): Priority and Severity both rank by
// severity first; Priority breaks ties by the claim waiting longest, Severity alphabetically.
function sortClaims(claims, sort) {
  const sorted = [...claims]
  switch (sort) {
    case 'newest':
      return sorted.sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt))
    case 'oldest':
      return sorted.sort((a, b) => new Date(a.createdAt) - new Date(b.createdAt))
    case 'severity':
      return sorted.sort((a, b) => b.severity - a.severity || a.claimNumber.localeCompare(b.claimNumber, undefined, { numeric: true }))
    case 'priority':
    default:
      return sorted.sort((a, b) => b.severity - a.severity || new Date(a.createdAt) - new Date(b.createdAt))
  }
}

function searchText(claim) {
  const customer = claim.customer ? `${claim.customer.firstName} ${claim.customer.lastName}` : ''
  // The pre-Phase 1 number (CLM-1009) still finds the claim.
  return `${claim.claimNumber} ${claim.legacyClaimNumber ?? ''} ${customer} ${claimSubject(claim)}`.toLowerCase()
}

// The claim's product (LOB Phase 4b): Personal Auto, Homeowners, …
function productOf(claim) {
  return claim.policy?.productLine
}

export default function AssignedClaims() {
  const { user } = useAuth()
  const [claims, setClaims] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const [search, setSearch] = useState('')
  // The Dashboard links here with ?stage=<id>.
  const [searchParams] = useSearchParams()
  const [filter, setFilter] = useState(() => (filterById(searchParams.get('stage')) ? searchParams.get('stage') : 'open'))
  const [severity, setSeverity] = useState('all')
  const [product, setProduct] = useState('all')
  const [sort, setSort] = useState('priority')
  const [page, setPage] = useState(1)

  function load() {
    if (user?.employeeId == null) {
      return
    }

    setLoading(true)
    setError(null)
    apiFetch('/claims')
      .then((data) => setClaims(data))
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(load, [user?.employeeId])

  function reset(setter) {
    return (value) => {
      setter(value)
      setPage(1)
    }
  }

  if (loading) {
    return <LoadingState label="Loading claims..." />
  }

  if (error) {
    return <ErrorState message={error} onRetry={load} />
  }

  const stats = ['open', 'new', 'waiting', 'finish', 'docs'].map((id) => [filterById(id).label, claims.filter(filterById(id).test).length])
  const overdueCount = claims.filter((c) => promisedNote(c)?.late).length
  stats.push(['Overdue', overdueCount, overdueCount > 0])
  const highRisk = claims.filter(filterById('risk').test).length
  stats.push(['High risk', highRisk, highRisk > 0])
  stats.push(['Approved automatically', claims.filter(filterById('auto').test).length])

  const query = search.trim().toLowerCase()
  const activeFilter = filterById(filter)
  const filtered = claims.filter(
    (claim) =>
      activeFilter.test(claim) &&
      (!query || searchText(claim).includes(query)) &&
      (severity === 'all' || claim.severity === Number(severity)) &&
      (product === 'all' || productOf(claim) === Number(product))
  )
  // One pill per product among this adjuster's claims, shown once there is more than one.
  const products = [...new Set(claims.map(productOf).filter((p) => p != null))].sort((a, b) => a - b)

  const sorted = sortClaims(filtered, sort)
  const totalCount = sorted.length
  const totalPages = Math.max(1, Math.ceil(totalCount / PAGE_SIZE))
  const currentPage = Math.min(page, totalPages)
  const startIndex = (currentPage - 1) * PAGE_SIZE
  const endIndex = Math.min(startIndex + PAGE_SIZE, totalCount)
  const pageClaims = sorted.slice(startIndex, endIndex)

  return (
    <div className="assigned-claims-page">
      <div className="cs-ph">
        <div>
          <h1>Claims</h1>
          <div className="cs-ph-sub">Claims assigned to you</div>
        </div>
      </div>

      <div className="cs-stats">
        {stats.map(([label, count, late]) => (
          <div className="cs-stat" key={label}>
            <div className="cs-stat-k">{label}</div>
            <div className={`cs-stat-v cs-stat-big${late ? ' ac-late' : ''}`}>{count}</div>
          </div>
        ))}
      </div>

      <div className="cs-toolbar">
        <input
          className="cs-search"
          type="search"
          placeholder="Search claim, customer, vehicle or address"
          aria-label="Search claims"
          value={search}
          onChange={(e) => reset(setSearch)(e.target.value)}
        />
        {FILTERS.map((f) => (
          <button
            key={f.id}
            type="button"
            className={`cs-filter${filter === f.id ? ' cs-filter-on' : ''}`}
            aria-pressed={filter === f.id}
            onClick={() => reset(setFilter)(f.id)}
          >
            {f.label}
          </button>
        ))}
        {products.length > 1 && (
          <span className="cs-row ac-products" role="group" aria-label="Product">
            {['all', ...products].map((p) => (
              <button
                key={p}
                type="button"
                className={`cs-filter${String(product) === String(p) ? ' cs-filter-on' : ''}`}
                aria-pressed={String(product) === String(p)}
                onClick={() => reset(setProduct)(String(p))}
              >
                {p === 'all' ? 'All products' : PRODUCT_LINE_LABELS[p]}
              </button>
            ))}
          </span>
        )}
        <select className="cs-filter" aria-label="Severity" value={severity} onChange={(e) => reset(setSeverity)(e.target.value)}>
          <option value="all">Severity: all</option>
          {CLAIM_SEVERITY_LABELS.map((label, value) => (
            <option key={label} value={value}>{label}</option>
          ))}
        </select>
        <select className="cs-filter" aria-label="Sort" value={sort} onChange={(e) => reset(setSort)(e.target.value)}>
          {SORT_OPTIONS.map((o) => (
            <option key={o.value} value={o.value}>{o.label}</option>
          ))}
        </select>
      </div>

      {totalCount === 0 ? (
        <EmptyState message="No claims match the selected filters." />
      ) : (
        <>
          <div className="cs-table-wrap">
            <table className="cs-table">
              <thead>
                <tr>
                  <th>Claim</th>
                  <th>Product</th>
                  <th>Customer</th>
                  <th>Insured</th>
                  <th>Coverage</th>
                  <th>Status</th>
                  <th>Severity</th>
                  <th className="cs-num">Reported</th>
                  <th className="cs-num">Received</th>
                  <th aria-label="Action" />
                </tr>
              </thead>
              <tbody>
                {pageClaims.map((claim) => {
                  const note = statusNote(claim)
                  const promised = promisedNote(claim)
                  const coverages = (claim.claimCoverages ?? [])
                    .map((cc) => COVERAGE_TYPE_LABELS[cc.policyCoverage?.coverageType])
                    .filter(Boolean)
                  return (
                    <tr key={claim.id}>
                      <td className="cs-strong">
                        {claim.claimNumber}
                        {(claim.riskLevel > RISK_LEVEL.LOW || claim.underInvestigation || claim.autoApprovedAt) && (
                          <span className="rl-tags">
                            {claim.riskLevel > RISK_LEVEL.LOW && (
                              <span className={`rl-pill ${claim.riskLevel === RISK_LEVEL.HIGH ? 'rl-high' : 'rl-medium'}`}>{RISK_LEVEL_LABELS[claim.riskLevel]}</span>
                            )}
                            {claim.underInvestigation && <span className="rl-pill rl-investigation">Under investigation</span>}
                            {claim.autoApprovedAt && <span className="aa-tag">✓ Approved automatically</span>}
                          </span>
                        )}
                      </td>
                      <td>{PRODUCT_LINE_LABELS[productOf(claim)] ?? '—'}</td>
                      <td>{claim.customer ? `${claim.customer.firstName} ${claim.customer.lastName}` : '—'}</td>
                      <td>
                        {claim.property?.insuredProperty
                          ? `⌂ ${claim.property.insuredProperty.street}, ${claim.property.insuredProperty.city}`
                          : claimSubject(claim) || '—'}
                        {claim.vehicle && <span className="cs-tag">{VEHICLE_CLASS_LABELS[claim.vehicle.vehicleClass]}</span>}
                      </td>
                      <td>{coverages.join(', ') || '—'}</td>
                      <td>
                        <span className={`cs-badge ${STATUS_BADGE[claim.status] ?? 'cs-badge-grey'}`}>{CLAIM_STATUS_LABELS[claim.status]}</span>
                        {note && <span className="cs-second">{note}</span>}
                        {promised && <span className={`cs-second ${promised.late ? 'ac-late' : 'ac-due'}`}>{promised.text}</span>}
                      </td>
                      <td>
                        <span className={`cs-dot ${SEVERITY_DOT[claim.severity]}`} />
                        {CLAIM_SEVERITY_LABELS[claim.severity]}
                      </td>
                      <td className="cs-num">{formatLoss(claim.estimatedLossAmount)}</td>
                      <td className="cs-num">{shortDate(claim.createdAt)}</td>
                      <td className="cs-actions">
                        <Link to={`/adjuster/review/${claim.id}`} className="cs-go">
                          {actionLabel(claim.status)}
                        </Link>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>

          <div className="assigned-claims-pager">
            <span>
              Showing {startIndex + 1}–{endIndex} of {totalCount}
            </span>
            {totalPages > 1 && (
              <span className="cs-row">
                <button type="button" className="cs-filter" disabled={currentPage === 1} onClick={() => setPage(currentPage - 1)} aria-label="Previous page">
                  ‹
                </button>
                {Array.from({ length: totalPages }, (_, i) => i + 1).map((num) => (
                  <button
                    key={num}
                    type="button"
                    className={`cs-filter${num === currentPage ? ' cs-filter-on' : ''}`}
                    aria-current={num === currentPage ? 'page' : undefined}
                    onClick={() => setPage(num)}
                  >
                    {num}
                  </button>
                ))}
                <button type="button" className="cs-filter" disabled={currentPage === totalPages} onClick={() => setPage(currentPage + 1)} aria-label="Next page">
                  ›
                </button>
              </span>
            )}
          </div>
        </>
      )}
    </div>
  )
}
