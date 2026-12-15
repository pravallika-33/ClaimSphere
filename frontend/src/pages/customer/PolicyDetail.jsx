import { useEffect, useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import {
  CLAIM_STATUS_LABELS,
  CLAIM_STATUS_BADGE,
  CONSTRUCTION_TYPE_LABELS,
  COVERAGE_TYPE,
  COVERAGE_TYPE_LABELS,
  COVERAGE_TYPE_DESCRIPTIONS,
  OCCUPANCY_LABELS,
  POLICY_STATUS,
  PRODUCT_LINE,
  PRODUCT_LINE_LABELS,
  ROOF_MATERIAL_LABELS,
  SETTLEMENT_BASIS_LABELS,
  VEHICLE_CLASS_LABELS,
  currentTermCoverages,
  formatCurrency,
  formatVehicle,
  policyVehicles,
} from '../../api/enums'
import { formatIncidentDate } from '../../utils/formatDate'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import usePageTitle from '../../utils/usePageTitle'
import './PolicyDetail.css'

// The product's name on the policy page (LOB Phase 4a: Auto and Homeowners).
const POLICY_TYPE_LABELS = {
  [PRODUCT_LINE.AUTO]: 'Personal Auto Insurance',
  [PRODUCT_LINE.HOMEOWNERS]: 'Homeowners Insurance',
}

// The liability coverages have no flat `limit`: they use per-person / per-accident (per-occurrence for
// Personal Liability) limits instead (see PolicyCoverage). Render whichever the coverage actually has.
function formatLimitCell(coverage) {
  // Stage 5: Liability limits are each occurrence / claim plus an aggregate; Workers' Comp is statutory.
  if (coverage.limit != null && coverage.aggregateLimit != null) {
    return `$${coverage.limit.toLocaleString()} each · $${coverage.aggregateLimit.toLocaleString()} aggregate`
  }
  if (coverage.limit != null) {
    return `$${coverage.limit.toLocaleString()}`
  }
  if (coverage.coverageType === COVERAGE_TYPE.WORKERS_COMPENSATION) {
    return 'Statutory'
  }
  if (coverage.perPersonLimit != null || coverage.perAccidentLimit != null) {
    const parts = []
    if (coverage.perPersonLimit != null) parts.push(`$${coverage.perPersonLimit.toLocaleString()}/person`)
    if (coverage.perAccidentLimit != null) {
      const per = coverage.coverageType === COVERAGE_TYPE.PERSONAL_LIABILITY ? 'occurrence' : 'accident'
      parts.push(`$${coverage.perAccidentLimit.toLocaleString()}/${per}`)
    }
    return parts.join(', ')
  }
  return '—'
}

// Stage 6: the status badge in the customer's words, and for a policy that has ended, what they can still report.
const END_REASON_WORDS = ['at your request', "because a payment wasn't made", 'by the insurer', '']

function statusBadge(policy) {
  if (policy.status === POLICY_STATUS.CANCELLED && policy.cancelledOn) return ['badge-error', `Cancelled on ${formatIncidentDate(policy.cancelledOn)}`]
  if (policy.status === POLICY_STATUS.NOT_RENEWED) return ['badge-warning', 'Not renewed']
  if (policy.status === POLICY_STATUS.EXPIRED) return ['badge-warning', 'Ended']
  return ['badge-success', 'Active']
}

function endedNote(policy) {
  if (policy.status === POLICY_STATUS.CANCELLED && policy.cancelledOn) {
    const why = policy.endReason != null ? END_REASON_WORDS[policy.endReason] : ''
    return `This policy was cancelled on ${formatIncidentDate(policy.cancelledOn)}${why ? ` ${why}` : ''}. You can still report something that happened before that date.`
  }
  if (policy.status !== POLICY_STATUS.ACTIVE) {
    return `This policy ended on ${formatIncidentDate(policy.expirationDate)}. You can still report something that happened while it was in force, up to 12 months after it ended.`
  }
  return null
}

// The homeowners details that change how a coverage pays (extended replacement, belongings basis, months).
function coverageDetail(coverage) {
  if (coverage.extendedReplacementPercent) return `Extended replacement cost: up to ${coverage.extendedReplacementPercent}% more if rebuilding costs more.`
  if (coverage.settlementBasis != null) return `Paid at ${SETTLEMENT_BASIS_LABELS[coverage.settlementBasis].toLowerCase()}.`
  if (coverage.limitMonths) return `For up to ${coverage.limitMonths} months.`
  return null
}

export default function PolicyDetail() {
  const { id } = useParams()
  const policyId = Number(id)
  const { user } = useAuth()

  const [policy, setPolicy] = useState(null)
  const [claims, setClaims] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  usePageTitle(policy ? `Policy ${policy.policyNumber}` : 'Policy')

  function load() {
    setLoading(true)
    setError(null)
    return Promise.all([apiFetch('/policies'), apiFetch('/claims')])
      .then(([policies, allClaims]) => {
        const found = policies.find((p) => p.id === policyId)
        if (!found) {
          throw new Error(`Policy ${policyId} not found.`)
        }
        setPolicy(found)
        setClaims(allClaims.filter((c) => c.policyId === policyId))
      })
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(() => {
    if (user?.customerId == null) {
      return
    }
    load()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [policyId, user?.customerId])

  if (loading) {
    return <LoadingState label="Loading policy..." />
  }

  if (error) {
    return (
      <div>
        <ErrorState message={error} onRetry={load} />
        <Link to="/customer" className="policy-detail-back">
          &larr; Back to Dashboard
        </Link>
      </div>
    )
  }

  const vehicles = policyVehicles(policy)
  const home = policy.insuredProperty
  const business = policy.insuredBusiness
  const coverages = currentTermCoverages(policy)

  // Every fact appears once: number, status, holder and period in the title area; vehicles,
  // coverages and claims each in their own section.
  return (
    <div className="policy-detail-page">
      <Link to="/customer" className="policy-detail-back">
        &larr; Back to Dashboard
      </Link>

      <div className="policy-detail-titleblock">
        <h1 className="policy-detail-title">
          {policy.policyNumber}
          <span className={`badge ${statusBadge(policy)[0]}`}>{statusBadge(policy)[1]}</span>
        </h1>
        <p className="policy-detail-subtitle">
          {POLICY_TYPE_LABELS[policy.productLine] ?? PRODUCT_LINE_LABELS[policy.productLine]} · {user?.displayName} ·{' '}
          {formatIncidentDate(policy.effectiveDate)} &ndash; {formatIncidentDate(policy.cancelledOn ?? policy.expirationDate)}
          {policy.currentPremium != null && ` · Premium ${formatCurrency(policy.currentPremium)} this term`}
        </p>
        {endedNote(policy) && <p className="policy-detail-ended">{endedNote(policy)}</p>}
      </div>

      {business && (
        <section className="policy-detail-section">
          <p className="policy-detail-label">Your business</p>
          <div className="policy-detail-home">
            <b className="policy-detail-home-address">{business.legalName}</b>
            <dl className="policy-detail-home-facts">
              <div><dt>Industry</dt><dd>{business.industry}</dd></div>
              <div><dt>Employees</dt><dd>{business.employees}</dd></div>
              <div><dt>State</dt><dd>{business.state}</dd></div>
            </dl>
          </div>
        </section>
      )}

      {business && vehicles.length === 0 ? null : home ? (
        <section className="policy-detail-section">
          <p className="policy-detail-label">{policy.productLine === PRODUCT_LINE.RENTERS ? 'Your rented home' : 'Your home'}</p>
          <div className="policy-detail-home">
            <b className="policy-detail-home-address">
              {home.street}
              <br />
              {home.city}, {home.state} {home.zip}
            </b>
            <dl className="policy-detail-home-facts">
              <div><dt>Year built</dt><dd>{home.yearBuilt}</dd></div>
              <div><dt>Construction</dt><dd>{CONSTRUCTION_TYPE_LABELS[home.constructionType]}</dd></div>
              {home.squareFeet != null && <div><dt>Size</dt><dd>{home.squareFeet.toLocaleString()} sq ft</dd></div>}
              <div><dt>Rebuild cost</dt><dd>${home.replacementCost.toLocaleString()}</dd></div>
              <div><dt>Roof</dt><dd>{ROOF_MATERIAL_LABELS[home.roofMaterial]}, replaced {home.roofYear}</dd></div>
              <div><dt>Who lives there</dt><dd>{OCCUPANCY_LABELS[home.occupancy]}</dd></div>
              <div><dt>Mortgage company</dt><dd>{home.mortgageCompany ?? 'None'}</dd></div>
            </dl>
          </div>
        </section>
      ) : (
      <section className="policy-detail-section">
        <p className="policy-detail-label">{vehicles.length > 1 ? 'Insured vehicles' : 'Insured vehicle'}</p>
        <div className="policy-detail-vehicles">
          {vehicles.map((vehicle) => (
            <div className="policy-detail-vehicle" key={vehicle.id}>
              <b>{formatVehicle(vehicle)}</b>
              <span>
                {VEHICLE_CLASS_LABELS[vehicle.vehicleClass]} · {vehicle.licensePlate}
              </span>
            </div>
          ))}
        </div>
      </section>
      )}

      <section className="policy-detail-section">
        <p className="policy-detail-label">Your coverages</p>
        <div className="policy-detail-table">
          <div className="policy-detail-row policy-detail-row-head">
            <span>Coverage</span>
            <span>What it covers</span>
            <span className="policy-detail-num">Limit</span>
            <span className="policy-detail-num">Deductible</span>
          </div>
          {coverages.map((coverage) => (
            <div key={coverage.id} className={`policy-detail-row${coverage.isIncluded ? '' : ' policy-detail-row-excluded'}`}>
              <b>{COVERAGE_TYPE_LABELS[coverage.coverageType]}</b>
              <span className="policy-detail-muted">
                {COVERAGE_TYPE_DESCRIPTIONS[coverage.coverageType]} {coverage.isIncluded && coverageDetail(coverage)}
              </span>
              {coverage.isIncluded ? (
                <>
                  <span className="policy-detail-num">{formatLimitCell(coverage)}</span>
                  <span className="policy-detail-num">
                    {coverage.deductible != null
                      ? `$${coverage.deductible.toLocaleString()}`
                      : home && [COVERAGE_TYPE.OTHER_STRUCTURES, COVERAGE_TYPE.PERSONAL_PROPERTY].includes(coverage.coverageType)
                        ? 'Policy deductible'
                        : '—'}
                  </span>
                </>
              ) : (
                <span className="policy-detail-num policy-detail-span2">Not included</span>
              )}
            </div>
          ))}
        </div>
        <p className="policy-detail-note">
          {home
            ? 'One deductible applies per claim for damage to your home and belongings. Limits are the most the policy pays for each coverage.'
            : business && vehicles.length === 0
              ? 'Limits are the most the policy pays for each claim or occurrence, and in total for the term (aggregate). The retention is the part the business pays first.'
              : 'Claims can be made for events during the policy period. Whether a claim is covered is confirmed during review.'}
        </p>
      </section>

      <section className="policy-detail-section">
        <p className="policy-detail-label">Claims on this policy</p>
        {claims.length === 0 ? (
          <p className="policy-detail-muted">
            No claims have been filed on this policy.
          </p>
        ) : (
          <div className="policy-detail-table">
            {claims.map((claim) => (
              <Link key={claim.id} className="policy-detail-row policy-detail-claim" to={`/customer/claims/${claim.id}`}>
                <b>{claim.claimNumber}</b>
                <span>{claim.incidentTypeLabel}</span>
                <span>{formatIncidentDate(claim.incidentDate)}</span>
                <span className={`badge ${CLAIM_STATUS_BADGE[claim.status]}`}>{CLAIM_STATUS_LABELS[claim.status]}</span>
              </Link>
            ))}
          </div>
        )}
      </section>
    </div>
  )
}
