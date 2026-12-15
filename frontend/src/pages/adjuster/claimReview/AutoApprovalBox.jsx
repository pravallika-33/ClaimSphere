import { formatEventDate } from '../../../utils/formatDate'
import './autoApproval.css'

// Automatic approval (B3) on the Decision tab: the checks ClaimSphere ran, and either "approved
// automatically" or what stopped it, so the adjuster knows exactly what to look at.
export default function AutoApprovalBox({ claim }) {
  let checks = []
  try {
    checks = claim.autoApprovalChecksJson ? JSON.parse(claim.autoApprovalChecksJson) : []
  } catch {
    checks = []
  }
  if (checks.length === 0) return null

  const approved = claim.autoApprovedAt != null
  const failed = checks.filter((c) => !c.passed)
  // A claim that didn't qualify only shows its reasons while it's still to be decided.
  if (!approved && failed.length === 0) return null

  return (
    <section className={`aa-box ${approved ? 'aa-approved' : 'aa-not'}`} aria-label="Automatic approval">
      <b>
        {approved
          ? `✓ Approved automatically by ClaimSphere · ${formatEventDate(claim.autoApprovedAt)}`
          : 'Why not approved automatically'}
      </b>
      <ul className="aa-checks">
        {checks.map((c) => (
          <li key={c.name}>
            <span className={c.passed ? 'aa-yes' : 'aa-no'} aria-label={c.passed ? 'passed' : 'not passed'}>
              {c.passed ? '✓' : '✕'}
            </span>
            <span>
              <b>{c.name}</b>
              <small>{c.detail}</small>
            </span>
          </li>
        ))}
      </ul>
      <span className="cs-hint">
        {approved
          ? 'Every check passed, so ClaimSphere completed verification, built and finalized the evaluation from the confirmed estimate, and approved it by the usual rules. Settlement is next, done by an adjuster as usual. The customer got the standard approval message.'
          : `${failed.length} thing${failed.length === 1 ? '' : 's'} need${failed.length === 1 ? 's' : ''} you. Sort ${failed.length === 1 ? 'it' : 'them'} out and decide as usual; ClaimSphere won’t approve the claim on its own once you’ve started the review.`}
      </span>
    </section>
  )
}
