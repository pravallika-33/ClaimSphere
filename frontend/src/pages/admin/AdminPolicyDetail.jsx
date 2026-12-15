import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import {
  CLAIM_STATUS_LABELS,
  OCCUPANCY_LABELS,
  POLICY_END_REASON_LABELS,
  POLICY_STATUS,
  POLICY_STATUS_BADGE,
  POLICY_STATUS_LABELS,
  PRODUCT_LINE,
  PRODUCT_LINE_LABELS,
  TERM_TYPE_LABELS,
  formatCurrency,
} from '../../api/enums'
import { formatIncidentDate } from '../../utils/formatDate'
import usePageTitle from '../../utils/usePageTitle'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import './ClaimRecord.css'

const money = (v) => (v == null ? '—' : formatCurrency(v))

// The columns a term's coverage table needs, from what its coverages carry.
function limitsOf(coverage) {
  const parts = []
  if (coverage.limit != null) parts.push(formatCurrency(coverage.limit))
  if (coverage.perPersonLimit != null) parts.push(`${formatCurrency(coverage.perPersonLimit)} / person`)
  if (coverage.perAccidentLimit != null) parts.push(`${formatCurrency(coverage.perAccidentLimit)} / occurrence`)
  if (coverage.extendedReplacementPercent) parts.push(`+${coverage.extendedReplacementPercent}%`)
  if (coverage.limitMonths) parts.push(`${coverage.limitMonths} months`)
  return parts.join(' · ') || (coverage.isIncluded ? 'Statutory' : '—')
}

// Stage 6: a coverage row's cells as shown, so a term can be compared with the one before it.
function cellsOf(coverage) {
  if (!coverage) return null
  return {
    included: coverage.isIncluded ? 'Yes' : 'No',
    limit: coverage.isIncluded ? limitsOf(coverage) : '—',
    aggregate: coverage.isIncluded ? money(coverage.aggregateLimit) : '—',
    deductible: coverage.isIncluded ? money(coverage.deductible) : '—',
  }
}

// "Cancelled on Mar 15, 2026 · the customer asked", "Not renewed · the insurer decided", or nothing.
function statusDetail(policy) {
  const reason = policy.endReason != null ? POLICY_END_REASON_LABELS[policy.endReason] : null
  if (policy.status === POLICY_STATUS.CANCELLED && policy.cancelledOn) {
    return [`Cancelled on ${formatIncidentDate(policy.cancelledOn)}`, reason].filter(Boolean).join(' · ')
  }
  if (policy.status === POLICY_STATUS.NOT_RENEWED) return ['Not renewed', reason].filter(Boolean).join(' · ')
  if (policy.status === POLICY_STATUS.EXPIRED) return 'Ended without a renewal'
  return null
}

// Stage 5: a policy, read-only: the insured, each term with its premium and coverages, and its claims with
// what each has cost. Any product, including those whose policies come from the data generator.
export default function AdminPolicyDetail() {
  const { id } = useParams()
  const navigate = useNavigate()
  const [policy, setPolicy] = useState(null)
  const [error, setError] = useState(null)
  usePageTitle(policy ? `Policy ${policy.policyNumber}` : 'Policy')
  // Which term's coverages are shown (0 = the latest).
  const [termIndex, setTermIndex] = useState(0)

  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    apiFetch(`/admin/policies/${id}`)
      .then(setPolicy)
      .catch((err) => setError(err.message))
  }, [id, attempt])

  function retry() {
    setError(null)
    setAttempt((n) => n + 1)
  }

  if (error) return <div className="admin-page"><ErrorState message={error} onRetry={retry} /></div>
  if (!policy) return <div className="admin-page"><LoadingState label="Loading policy..." /></div>

  const business = policy.business
  const home = policy.home
  const stats = [
    ['Holder', policy.holderName],
    policy.state && ['State', policy.state],
    business && ['Insured business', business.legalName],
    business && ['Industry', business.industry],
    business && ['Employees · revenue', `${business.employees} · ${formatCurrency(business.annualRevenue)}`],
    business?.annualPayroll != null && ['Payroll', formatCurrency(business.annualPayroll)],
    home && ['Home', `⌂ ${home.street}, ${home.city}, ${home.state} ${home.zip}`],
    home && policy.productLine !== PRODUCT_LINE.RENTERS && ['Who lives there', OCCUPANCY_LABELS[home.occupancy]],
    policy.cars.length > 0 && ['Cars', policy.cars.map((c) => c.name).join(', ')],
    ['Account', policy.accountEmail ?? 'Waiting for sign-up'],
  ].filter(Boolean)

  // The term shown and the one before it, to mark what changed at renewal (stage 6).
  const shown = Math.min(termIndex, policy.terms.length - 1)
  const term = policy.terms[shown]
  const previous = policy.terms[shown + 1] ?? null
  const sameEveryTerm = policy.terms.every(
    (t) => JSON.stringify(t.coverages.map(cellsOf)) === JSON.stringify(policy.terms[0].coverages.map(cellsOf)),
  )
  const coverageNote =
    policy.terms.length === 1
      ? "The policy's only term."
      : sameEveryTerm
        ? `The same in all ${policy.terms.length} terms.`
        : previous
          ? `Changes from term ${previous.termNumber} are marked. Click another term to see its own values.`
          : 'The first term. Click a later term to see what changed at renewal.'
  const cutShort = (t) =>
    policy.cancelledOn && policy.cancelledOn >= t.effectiveDate && policy.cancelledOn <= t.expirationDate

  return (
    <div className="admin-page">
      <Link to="/admin/policies" className="cs-back">&larr; Back to policies</Link>
      <div className="cs-ph">
        <div>
          <h1>
            {policy.policyNumber} <span className="cs-badge cs-badge-grey">{PRODUCT_LINE_LABELS[policy.productLine]}</span>{' '}
            <span className={`cs-badge ${POLICY_STATUS_BADGE[policy.status]}`}>{POLICY_STATUS_LABELS[policy.status]}</span>
          </h1>
          <div className="cs-ph-sub">
            {statusDetail(policy) && `${statusDetail(policy)} · `}
            {policy.terms.length} term{policy.terms.length === 1 ? '' : 's'}
            {policy.terms.some((t) => t.retroactiveDate) ? ' · claims-made' : ''}
          </div>
        </div>
        {/* Stage 7: this policy's loss run, as of today. */}
        <Link to={`/admin/loss-runs?policy=${policy.id}`} className="cs-btn">
          Loss run
        </Link>
      </div>

      <div className="cs-stats">
        {stats.map(([label, value]) => (
          <div className="cs-stat" key={label}>
            <div className="cs-stat-k">{label}</div>
            <div className="cs-stat-v">{value}</div>
          </div>
        ))}
      </div>

      <div className="cs-with-rail">
        <div className="cs-panel">
          <div className="cs-panel-section">
            <p className="cs-label">Terms</p>
            {policy.terms.length > 1 && <p className="cs-hint">Click a term to see its coverages.</p>}
            <div role="group" aria-label="Terms">
              {policy.terms.map((term, index) => (
                <button
                  key={term.termNumber}
                  type="button"
                  className="crr-termbtn"
                  aria-pressed={index === shown}
                  onClick={() => setTermIndex(index)}
                >
                  <b>Term {term.termNumber}</b>
                  <span>{formatIncidentDate(term.effectiveDate)} – {formatIncidentDate(term.expirationDate)}</span>
                  <span className="cs-badge cs-badge-teal">{TERM_TYPE_LABELS[term.termType]}</span>
                  {index === 0 && <span className="cs-second">Latest</span>}
                  {cutShort(term) && <span className="cs-second">Cut short: cancelled {formatIncidentDate(policy.cancelledOn)}</span>}
                  {term.retroactiveDate && <span className="cs-second">Retroactive date {formatIncidentDate(term.retroactiveDate)}</span>}
                  <span className="crr-termprem"><span className="cs-second">Premium</span> {money(term.writtenPremium)}</span>
                </button>
              ))}
            </div>
          </div>

          <div className="cs-panel-section">
            <p className="cs-label">
              Coverages · Term {term.termNumber} ({formatIncidentDate(term.effectiveDate)} – {formatIncidentDate(term.expirationDate)})
            </p>
            <div className="cs-table-wrap">
              <table className="cs-table" aria-label={`Term ${term.termNumber} coverages`}>
                <thead>
                  <tr><th>Coverage</th><th>Included</th><th className="cs-num">Limit</th><th className="cs-num">Aggregate</th><th className="cs-num">Deductible / retention</th></tr>
                </thead>
                <tbody>
                  {term.coverages.map((c) => {
                    const now = cellsOf(c)
                    const before = previous ? cellsOf(previous.coverages.find((x) => x.coverageType === c.coverageType)) : null
                    const changed = before && Object.keys(now).some((k) => now[k] !== before[k])
                    const cell = (k) => (
                      <>
                        {now[k]}
                        {changed && before[k] !== now[k] && <span className="cs-second">was {before[k]} in term {previous.termNumber}</span>}
                      </>
                    )
                    return (
                      <tr key={c.coverageType}>
                        <td>
                          {c.displayName}
                          {changed && <span className="crr-changed">Changed at renewal</span>}
                        </td>
                        <td>{cell('included')}</td>
                        <td className="cs-num">{cell('limit')}</td>
                        <td className="cs-num">{cell('aggregate')}</td>
                        <td className="cs-num">{cell('deductible')}</td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
            <p className="cs-hint">{coverageNote}</p>
          </div>

          <div className="cs-panel-section">
            <p className="cs-label">Claims</p>
            {policy.claims.length === 0 ? (
              <p className="cs-hint">No claims on this policy.</p>
            ) : (
              <div className="cs-table-wrap">
                <table className="cs-table" aria-label="Claims on this policy">
                  <thead>
                    <tr><th>Claim</th><th>Term</th><th>Date of loss</th><th>What happened</th><th>Status</th><th className="cs-num">Paid</th><th className="cs-num">Still set aside</th><th className="cs-num">Total cost</th></tr>
                  </thead>
                  <tbody>
                    {policy.claims.map((c) => (
                      <tr key={c.id} className="crr-rowlink" onClick={() => navigate(`/admin/claims/${c.id}`)}>
                        <td className="cs-strong"><Link to={`/admin/claims/${c.id}`}>{c.claimNumber}</Link></td>
                        <td>{c.termNumber ?? '—'}</td>
                        <td>{formatIncidentDate(c.incidentDate)}</td>
                        <td>{c.incidentTypeLabel}</td>
                        <td><span className="cs-badge cs-badge-grey">{CLAIM_STATUS_LABELS[c.status]}</span></td>
                        <td className="cs-num">{formatCurrency(c.paid)}</td>
                        <td className="cs-num">{formatCurrency(c.outstanding)}</td>
                        <td className="cs-num">{formatCurrency(c.incurred)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>

        <aside className="cs-panel cs-rail">
          <div className="cs-panel-section">
            <p className="cs-label">All terms</p>
            <div className="cs-kv" style={{ gridTemplateColumns: '1fr' }}>
              <div><span>Premium</span><b>{policy.premiumNotRecorded ? 'Not recorded' : formatCurrency(policy.premiumTotal)}</b></div>
              <div><span>Claims</span><b>{policy.claimCount} ({policy.openClaimCount} open)</b></div>
              <div><span>Total cost</span><b>{formatCurrency(policy.incurred)}</b></div>
            </div>
            <p className="cs-hint">The <Link to={`/admin/loss-runs?policy=${policy.id}`}>loss run</Link> breaks this down per term, as of any date.</p>
          </div>
        </aside>
      </div>
    </div>
  )
}
