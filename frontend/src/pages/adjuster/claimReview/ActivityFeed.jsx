import { useState } from 'react'
import { ACTIVITY_ACTION } from '../../../api/enums'

const ACTION_TITLES = {
  [ACTIVITY_ACTION.CLAIM_SUBMITTED]: 'Claim submitted',
  [ACTIVITY_ACTION.CLAIM_ASSIGNED]: 'Claim assigned',
  [ACTIVITY_ACTION.CLAIM_STATUS_CHANGED]: 'Status changed',
  [ACTIVITY_ACTION.COVERAGE_CHECKED]: 'Verification completed',
  [ACTIVITY_ACTION.DOCUMENT_UPLOADED]: 'Document uploaded',
  [ACTIVITY_ACTION.INFORMATION_REQUESTED]: 'Information requested',
  [ACTIVITY_ACTION.INFORMATION_REQUEST_RESOLVED]: 'Requested information received',
  [ACTIVITY_ACTION.DOCUMENT_REVIEWED]: 'Document reviewed',
  [ACTIVITY_ACTION.AI_ANALYSIS_GENERATED]: 'Estimate analyzed by AI',
  [ACTIVITY_ACTION.AI_FINDINGS_REVIEWED]: 'Estimate check reviewed',
  [ACTIVITY_ACTION.LOSS_EVALUATION_COMPLETED]: 'Evaluation completed',
  [ACTIVITY_ACTION.CLAIM_DECISION_MADE]: 'Decision recorded',
  [ACTIVITY_ACTION.SETTLEMENT_STARTED]: 'Settlement started',
  [ACTIVITY_ACTION.SETTLEMENT_COMPLETED]: 'Settlement recorded',
  [ACTIVITY_ACTION.CLAIM_CLOSED]: 'Claim closed',
  [ACTIVITY_ACTION.DOCUMENT_VISIBILITY_CHANGED]: 'Document visibility changed',
  [ACTIVITY_ACTION.EVALUATION_CREATED]: 'Evaluation started',
  [ACTIVITY_ACTION.EVALUATION_LINE_REVIEWED]: 'Repair line reviewed',
  [ACTIVITY_ACTION.EVALUATION_OVERRIDE_RECORDED]: 'Benchmark override recorded',
  [ACTIVITY_ACTION.EVALUATION_FINALIZED]: 'Evaluation finalized',
  [ACTIVITY_ACTION.EVALUATION_MARKED_STALE]: 'Evaluation marked out of date',
  [ACTIVITY_ACTION.EVALUATION_REVISED]: 'Evaluation revised',
  [ACTIVITY_ACTION.DOCUMENT_TYPE_CHANGED]: 'Document type corrected',
  [ACTIVITY_ACTION.AI_ANALYSIS_FAILED]: 'Estimate analysis failed',
  [ACTIVITY_ACTION.AI_FINDINGS_APPLIED_TO_EVALUATION]: 'Repair lines added from the estimate',
  [ACTIVITY_ACTION.INFORMATION_REQUEST_WITHDRAWN]: 'Information request withdrawn',
  [ACTIVITY_ACTION.DOCUMENT_PROMISED]: 'Document promised',
  [ACTIVITY_ACTION.PROMISED_DOCUMENT_RECEIVED]: 'Promised document received',
  [ACTIVITY_ACTION.PROMISED_DOCUMENT_WAIVED]: 'Promised document waived',
  [ACTIVITY_ACTION.DOCUMENT_READ]: 'Document read',
  [ACTIVITY_ACTION.SEVERITY_CHANGED]: 'Severity changed',
  [ACTIVITY_ACTION.EVIDENCE_EXPLAINED]: 'Evidence check: explained',
  [ACTIVITY_ACTION.EVIDENCE_EXPLANATION_REMOVED]: 'Evidence check: finding reopened',
  [ACTIVITY_ACTION.INCIDENT_TYPE_CORRECTED]: 'Incident type corrected',
  [ACTIVITY_ACTION.RISK_LEVEL_CHANGED]: 'Risk level changed',
  [ACTIVITY_ACTION.INVESTIGATION_OPENED]: 'Referred for investigation',
  [ACTIVITY_ACTION.INVESTIGATION_CLOSED]: 'Investigation closed',
  [ACTIVITY_ACTION.APPROVED_DESPITE_HIGH_RISK]: 'Approved despite high risk',
  [ACTIVITY_ACTION.APPROVED_AUTOMATICALLY]: 'Approved automatically',
}

// These carry their own plain-language description in newState ("Police report read · matches the claim").
const DESCRIBED = new Set([
  ACTIVITY_ACTION.DOCUMENT_PROMISED,
  ACTIVITY_ACTION.DOCUMENT_READ,
  ACTIVITY_ACTION.PROMISED_DOCUMENT_WAIVED,
  ACTIVITY_ACTION.EVIDENCE_EXPLAINED,
  ACTIVITY_ACTION.EVIDENCE_EXPLANATION_REMOVED,
  ACTIVITY_ACTION.INCIDENT_TYPE_CORRECTED,
  ACTIVITY_ACTION.APPROVED_DESPITE_HIGH_RISK,
  ACTIVITY_ACTION.APPROVED_AUTOMATICALLY,
])

// Several of these in a row read better as one line ("3 documents reviewed").
const GROUP_TITLES = {
  [ACTIVITY_ACTION.DOCUMENT_REVIEWED]: 'documents reviewed',
  [ACTIVITY_ACTION.DOCUMENT_UPLOADED]: 'documents uploaded',
  [ACTIVITY_ACTION.EVALUATION_LINE_REVIEWED]: 'repair lines reviewed',
}

const VISIBLE = 5

function eventTitle(event) {
  // "Review started" / "Review resumed" read better than a generic status change.
  if (event.action === ACTIVITY_ACTION.CLAIM_STATUS_CHANGED && event.reason) {
    return event.reason
  }
  if (DESCRIBED.has(event.action) && event.newState) {
    return event.newState
  }
  if (event.action === ACTIVITY_ACTION.RISK_LEVEL_CHANGED) {
    return `Risk level ${event.previousState} → ${event.newState}${event.reason ? ` (${event.reason})` : ''}`
  }
  if (event.action === ACTIVITY_ACTION.INVESTIGATION_CLOSED) {
    return `Investigation closed: ${event.newState}`
  }
  if (event.action === ACTIVITY_ACTION.SEVERITY_CHANGED) {
    return `Severity ${event.previousState} → ${event.newState}${event.reason ? ` (${event.reason})` : ''}`
  }
  return ACTION_TITLES[event.action] ?? 'Activity'
}

function formatTimestamp(iso) {
  return new Date(iso).toLocaleString('en-US', { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
}

// Consecutive events of a groupable kind collapse into one entry; activity arrives newest first.
function groupEvents(activity) {
  const groups = []
  for (const event of activity) {
    const last = groups[groups.length - 1]
    if (last && GROUP_TITLES[event.action] && last.action === event.action) {
      last.count += 1
    } else {
      groups.push({ ...event, count: 1 })
    }
  }
  return groups
}

// Latest claim activity for the Overview rail; "All" expands the full history.
export default function ActivityFeed({ activity }) {
  const [showAll, setShowAll] = useState(false)
  const groups = groupEvents(activity)
  const shown = showAll ? groups : groups.slice(0, VISIBLE)

  return (
    <>
      <p className="cs-label">
        Activity
        {groups.length > VISIBLE && (
          <button type="button" className="cs-link" onClick={() => setShowAll((v) => !v)}>
            {showAll ? 'Less' : `All ${groups.length}`}
          </button>
        )}
      </p>
      {groups.length === 0 ? (
        <p className="cs-hint">No activity recorded yet.</p>
      ) : (
        <ul className="cs-feed">
          {shown.map((event) => (
            <li key={event.id}>
              {event.count > 1 ? `${event.count} ${GROUP_TITLES[event.action]}` : eventTitle(event)}
              <small>
                {event.actorDisplayName || 'System'} · {formatTimestamp(event.occurredAt)}
              </small>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
