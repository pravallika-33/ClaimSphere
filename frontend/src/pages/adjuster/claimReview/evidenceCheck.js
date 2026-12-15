import { EVIDENCE_STATUS, RISK_STRENGTH } from '../../../api/enums'

// One line for the Verification checklist in the rail. Minor findings (likely typos) don't count.
export function evidenceChecklistLine(evidence) {
  if (!evidence) return null
  const major = evidence.findings.filter((f) => !f.minor)
  const open = major.filter((f) => f.current && !f.resolution).length
  const minor = evidence.findings.length - major.length
  const extra = minor ? ` · ${minor} minor, not counted` : ''
  if (evidence.status === EVIDENCE_STATUS.NOT_ENOUGH) return { ok: true, text: 'Evidence check: not enough to compare yet', extra }
  if (open) return { ok: false, text: `Evidence check: ${open} to look at`, extra }
  return { ok: true, text: major.length ? 'Evidence check: all resolved' : 'Evidence check: consistent', extra }
}

// How the customer-facing request names a finding's topic (the finding itself stays internal).
const TOPIC_WORDS = {
  'What happened': 'what happened',
  'Damaged area': 'the damaged area',
  When: 'the date',
  Where: 'the location',
  Vehicle: 'the vehicle',
}

export function topicWords(topic) {
  return TOPIC_WORDS[topic] ?? 'your documents'
}

// One line for the Verification checklist in the rail.
export function riskChecklistLine(risk) {
  if (!risk) return null
  const high = risk.signals.filter((s) => s.strength === RISK_STRENGTH.HIGH).length
  const medium = risk.signals.filter((s) => s.strength === RISK_STRENGTH.MEDIUM).length
  if (high) return { ok: false, text: `Risk signals: ${high} need${high === 1 ? 's' : ''} a look` }
  return { ok: true, text: medium ? `Risk signals: ${medium} worth knowing` : 'No risk signals needing a look' }
}
