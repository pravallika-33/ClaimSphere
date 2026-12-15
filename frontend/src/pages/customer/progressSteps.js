import { CLAIM_STATUS, SETTLEMENT_STATUS } from '../../api/enums'

// Claim progress steps, shared by the claim page and the Dashboard's "Track a claim" panel
// so both show the same steps for the same claim. A simplified, customer-friendly
// timeline — not the full internal status model.
// Each step is ticked as soon as its own work is done (from facts on the claim), and the
// first step not yet done is the current one:
//   Submitted  - always;  Assigned - an adjuster is assigned;
//   Review     - the adjuster finalized the evaluation, or a decision was made;
//   Decision   - approved or denied;  Settlement - settlement recorded (skipped if denied);
//   Closed     - the claim is closed.
export const TIMELINE_STAGES = ['Submitted', 'Assigned', 'Review', 'Decision', 'Settlement', 'Closed']

const DECIDED_STATUSES = [
  CLAIM_STATUS.APPROVED,
  CLAIM_STATUS.DENIED,
  CLAIM_STATUS.SETTLEMENT_IN_PROGRESS,
  CLAIM_STATUS.CLOSED,
]

// A closed claim keeps DecisionType only if it was approved, so a denied-then-closed claim
// reads as denied everywhere.
export function isDenied(claim) {
  return claim.status === CLAIM_STATUS.DENIED || (claim.status === CLAIM_STATUS.CLOSED && claim.decisionType == null)
}

// One state per stage: 'done', 'current', 'future' or 'skipped'.
export function getStageStates(claim, settlement) {
  const decided = DECIDED_STATUSES.includes(claim.status)
  const denied = isDenied(claim)
  const done = [
    true,
    claim.assignedEmployeeId != null,
    claim.reviewCompleted || decided,
    decided,
    settlement?.status === SETTLEMENT_STATUS.SETTLED,
    claim.status === CLAIM_STATUS.CLOSED,
  ]
  const skipped = (index) => denied && TIMELINE_STAGES[index] === 'Settlement'
  const current = done.findIndex((isDone, index) => !isDone && !skipped(index))

  return done.map((isDone, index) => {
    if (skipped(index)) return 'skipped'
    if (isDone) return 'done'
    return index === current ? 'current' : 'future'
  })
}
