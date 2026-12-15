import { ACTIVITY_ACTION, CLAIM_STATUS } from '../../../api/enums'

const DECIDED_STATUSES = [
  CLAIM_STATUS.APPROVED,
  CLAIM_STATUS.DENIED,
  CLAIM_STATUS.SETTLEMENT_IN_PROGRESS,
  CLAIM_STATUS.CLOSED,
]

function shortDate(iso) {
  return iso ? new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric' }) : undefined
}

// Activity arrives newest first.
function lastEvent(activity, action) {
  return activity.find((a) => a.action === action)
}

// The claim's workflow stages (the review tabs, then settlement), built from the real claim
// status and history. Waiting on the customer shows as its own step only while it applies.
function buildSteps(claim, activity) {
  const status = claim.status
  const decided = DECIDED_STATUSES.includes(status)
  const verified = claim.verificationCompletedAt != null
  const finalized = lastEvent(activity, ACTIVITY_ACTION.EVALUATION_FINALIZED)
  const decision = lastEvent(activity, ACTIVITY_ACTION.CLAIM_DECISION_MADE)
  const started = status !== CLAIM_STATUS.NEW && status !== CLAIM_STATUS.WAITING_FOR_DOCUMENTS
  const current = (done, reached) => (done ? 'cs-done' : reached ? 'cs-now' : 'cs-todo')

  const steps = [{ label: 'Submitted', detail: shortDate(claim.createdAt), state: 'cs-done' }]
  if (status === CLAIM_STATUS.MORE_INFO_REQUIRED) {
    steps.push({ label: 'Waiting on customer', detail: 'now', state: 'cs-now' })
  }
  steps.push({ label: 'Verification', detail: verified ? shortDate(claim.verificationCompletedAt) : started ? 'now' : undefined, state: current(verified, started) })
  steps.push({
    label: 'Evaluation',
    detail: finalized || decided ? shortDate(finalized?.occurredAt) : verified ? 'now' : undefined,
    state: current(Boolean(finalized) || decided, verified),
  })
  steps.push({
    label: status === CLAIM_STATUS.DENIED ? 'Decision: denied' : 'Decision',
    detail: decided ? shortDate(decision?.occurredAt) : finalized ? 'now' : undefined,
    state: current(decided, Boolean(finalized)),
  })
  if (status !== CLAIM_STATUS.DENIED) {
    const closed = status === CLAIM_STATUS.CLOSED
    steps.push({
      label: 'Settlement & close',
      detail: closed ? shortDate(claim.closedAt) : decided ? 'now' : undefined,
      state: current(closed, decided),
    })
  }
  return steps
}

export default function WorkflowProgress({ claim, activity }) {
  return (
    <>
      <p className="cs-label">Progress</p>
      <ol className="cs-steps">
        {buildSteps(claim, activity).map((step) => (
          <li key={step.label} className={step.state}>
            {step.label}
            {step.detail && <small>{step.detail}</small>}
          </li>
        ))}
      </ol>
    </>
  )
}
