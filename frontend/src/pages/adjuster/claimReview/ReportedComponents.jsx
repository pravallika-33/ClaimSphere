import { COVERAGE_TYPE, COVERAGE_TYPE_LABELS, HOME_FACTS, INCIDENT_FACTS, formatCurrency } from '../../../api/enums'

const FACT_LABEL = Object.fromEntries([...INCIDENT_FACTS, ...HOME_FACTS].map(({ fact, label }) => [fact, label]))

function money(value) {
  return value == null ? '—' : formatCurrency(value)
}

// Liability coverages carry per-person / per-accident limits instead of a flat limit.
function limitText(terms) {
  if (!terms) return '—'
  if (terms.limit != null) return money(terms.limit)
  const parts = []
  if (terms.perPersonLimit != null) parts.push(`${money(terms.perPersonLimit)} / person`)
  if (terms.perAccidentLimit != null) parts.push(`${money(terms.perAccidentLimit)} / accident`)
  return parts.length ? parts.join(', ') : '—'
}

// How ClaimSphere handles each included coverage in V1.
function handling(component) {
  if (component.coverageType == null) return 'Adjuster decides the coverage'
  if (!component.isIncluded) return 'Recorded, not paid'
  switch (component.coverageType) {
    case COVERAGE_TYPE.COLLISION:
    case COVERAGE_TYPE.COMPREHENSIVE:
      return 'Repair evaluation'
    case COVERAGE_TYPE.ROADSIDE_MOBILITY:
      return 'Capped benefit'
    case COVERAGE_TYPE.DWELLING:
    case COVERAGE_TYPE.OTHER_STRUCTURES:
    case COVERAGE_TYPE.PERSONAL_PROPERTY:
      return 'Item valuation (wear)'
    case COVERAGE_TYPE.LOSS_OF_USE:
      return 'Receipts'
    default:
      return 'Recorded'
  }
}

// What the customer reported, the coverage each fact maps to (C# rules), whether the policy
// includes it, and its terms. The single coverage view for the claim.
export default function ReportedComponents({ components, coverages }) {
  if (!components || components.length === 0) {
    return <p className="cs-hint">No incident facts were reported.</p>
  }

  const termsFor = (component) => coverages?.find((c) => c.policyCoverageId === component.policyCoverageId)
  const claimedTypes = new Set(components.map((c) => c.coverageType))
  const others = (coverages ?? []).filter((c) => c.isIncluded && !claimedTypes.has(c.coverageType)).map((c) => COVERAGE_TYPE_LABELS[c.coverageType])

  return (
    <>
      <div className="cs-table-wrap">
        <table className="cs-table">
          <thead>
            <tr>
              <th>Reported fact</th>
              <th>Coverage</th>
              <th>On policy</th>
              <th className="cs-num">Deductible</th>
              <th className="cs-num">Limit</th>
              <th>Handling</th>
            </tr>
          </thead>
          <tbody>
            {components.map((c) => {
              const terms = c.isIncluded ? termsFor(c) : null
              return (
                <tr key={c.fact}>
                  <td>{FACT_LABEL[c.fact]}</td>
                  <td className="cs-strong">{c.coverageType != null ? COVERAGE_TYPE_LABELS[c.coverageType] : 'To be determined'}</td>
                  <td>
                    {c.coverageType == null ? (
                      <span className="cs-badge cs-badge-amber">Needs review</span>
                    ) : c.isIncluded ? (
                      <span className="cs-badge cs-badge-green">Included</span>
                    ) : (
                      <span className="cs-badge cs-badge-red">Not included</span>
                    )}
                  </td>
                  <td className="cs-num">{money(terms?.deductible)}</td>
                  <td className="cs-num">{limitText(terms)}</td>
                  <td title={c.message ?? undefined}>{handling(c)}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {others.length > 0 && <p className="cs-hint">Also on the policy, not part of this claim: {others.join(', ')}.</p>}
    </>
  )
}
