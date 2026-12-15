import { COVERAGE_TYPE, COVERAGE_TYPE_LABELS, INCIDENT_FACTS } from '../../../api/enums'

// Which coverage would handle each fact, for the grey hint on unticked items. The backend
// decides for ticked items (eligibility.components); this only mirrors the same rule:
// own damage follows the cause (collision -> Collision; theft, weather, vandalism ->
// Comprehensive; anything else -> the adjuster decides).
const CAUSE_COLLISION = 0
const CAUSES_COMPREHENSIVE = [1, 2, 3]

function hintCoverage(field, incidentType) {
  switch (field) {
    case 'ownVehicleDamaged':
      if (incidentType === '' || incidentType == null) return null
      if (Number(incidentType) === CAUSE_COLLISION) return COVERAGE_TYPE.COLLISION
      if (CAUSES_COMPREHENSIVE.includes(Number(incidentType))) return COVERAGE_TYPE.COMPREHENSIVE
      return null
    case 'otherPropertyDamaged':
      return COVERAGE_TYPE.PROPERTY_DAMAGE_LIABILITY
    case 'otherPersonInjured':
      return COVERAGE_TYPE.BODILY_INJURY_LIABILITY
    case 'neededTowingOrRental':
      return COVERAGE_TYPE.ROADSIDE_MOBILITY
    default:
      return null
  }
}

const money = (n) => `$${Number(n).toLocaleString('en-US')}`

// " · $1,000 deductible · $100,000 limit", from the chosen policy's coverage.
function termsOf(coverage) {
  if (!coverage) return ''
  const parts = []
  if (coverage.deductible != null) parts.push(`${money(coverage.deductible)} deductible`)
  if (coverage.limit != null) parts.push(`${money(coverage.limit)} limit`)
  if (coverage.perPersonLimit != null) parts.push(`${money(coverage.perPersonLimit)} / person`)
  if (coverage.perAccidentLimit != null) parts.push(`${money(coverage.perAccidentLimit)} / accident`)
  return parts.length > 0 ? ` · ${parts.join(' · ')}` : ''
}

// The customer reports what happened; the backend maps each fact to a coverage and says
// whether this policy includes it. A not-included part is still recorded for the adjuster.
// A home claim passes HOME_FACTS ("What was damaged?"), each with its own coverage, and can show
// a follow-up under a ticked item (afterFact).
export default function StepWhatHappened({
  facts,
  onToggleFact,
  eligibility,
  eligibilityLoading,
  selectedPolicy,
  incidentType,
  factList = INCIDENT_FACTS,
  title = 'What happened?',
  afterFact = () => null,
}) {
  const components = eligibility?.components ?? []
  const policyCoverages = selectedPolicy?.coverages ?? []
  const notIncluded = []

  const rows = factList.map(({ fact, field, label, coverageType: fixedCoverage }) => {
    const checked = facts[field]
    const component = checked ? components.find((c) => c.fact === fact) : null

    if (component) {
      if (component.coverageType == null) {
        return { field, label, checked, tone: 'review', name: 'Your adjuster decides', terms: ' · based on what happened' }
      }
      const name = COVERAGE_TYPE_LABELS[component.coverageType]
      if (!component.isIncluded) {
        notIncluded.push(name)
        return { field, label, checked, tone: 'missing', name: `${name}: not on your policy`, terms: '' }
      }
      const coverage =
        policyCoverages.find((c) => c.id === component.policyCoverageId) ??
        policyCoverages.find((c) => c.coverageType === component.coverageType)
      return { field, label, checked, tone: 'included', name, terms: termsOf(coverage) }
    }

    const hint = fixedCoverage ?? hintCoverage(field, incidentType)
    return {
      field,
      label,
      checked,
      tone: 'hint',
      name: hint != null ? COVERAGE_TYPE_LABELS[hint] : field === 'ownVehicleDamaged' ? 'Depends on the cause' : '',
      terms: '',
    }
  })

  return (
    <div>
      <h3 className="report-claim-question">{title}</h3>
      <p className="page-subtext">Tick everything that applies. Each one shows the part of your policy that handles it.</p>

      <ul className="report-claim-facts">
        {rows.map((row) => (
          <li key={row.field}>
            <label className={`report-claim-fact${row.checked ? ' report-claim-fact-on' : ''}`}>
              <input type="checkbox" checked={row.checked} onChange={() => onToggleFact(row.field)} />
              <span className="report-claim-fact-label">{row.label}</span>
              <span className="report-claim-fact-coverage">
                <b className={`report-claim-fact-${row.tone}`}>{row.name}</b>
                {row.terms}
              </span>
            </label>
            {row.checked && afterFact(row.field)}
          </li>
        ))}
      </ul>

      {notIncluded.length > 0 && (
        <p className="report-claim-fact-note" role="note">
          <b>{notIncluded.join(' and ')}: not on your policy.</b> We&apos;ll still record it for your adjuster, and any other
          coverage you have still applies.
        </p>
      )}

      {eligibility && !eligibilityLoading && (
        <div className="report-claim-eligibility-panel">
          <h4>Early Eligibility Check</h4>
          <ul className="report-claim-checklist">
            {eligibility.checks.map((check) => (
              <li key={check.label} className={check.passed ? 'report-claim-check-pass' : 'report-claim-check-fail'}>
                <span>{check.passed ? '✓' : '✕'}</span> {check.label}
                {!check.passed && check.message && <p className="report-claim-check-message">{check.message}</p>}
              </li>
            ))}
          </ul>
          <p
            className={
              eligibility.eligibleToContinue ? 'report-claim-eligibility-result-ok' : 'report-claim-eligibility-result-blocked'
            }
          >
            {eligibility.eligibleToContinue ? 'Eligible to Continue' : 'Cannot Continue Yet'}
          </p>
          <p className="page-subtext">
            This is an early check only. Final coverage and payment are decided after your adjuster reviews the claim.
          </p>
        </div>
      )}
      {eligibilityLoading && <p className="page-subtext">Checking eligibility...</p>}
    </div>
  )
}
