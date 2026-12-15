import { CLAIM_STATUS } from './enums'

// The adjuster's work stages, shared by the Dashboard and the Claims page so both always
// count the same way. Every claim is in exactly one stage, so the stages add up to the total.
// "To finish" is decided work still open: approved claims to settle, denied claims to close.
export const CLAIM_STAGES = [
  { id: 'new', label: 'New' },
  { id: 'review', label: 'Under review' },
  { id: 'waiting', label: 'Waiting on customer' },
  { id: 'finish', label: 'To finish' },
  { id: 'closed', label: 'Closed' },
]

const STAGE_BY_STATUS = {
  [CLAIM_STATUS.WAITING_FOR_DOCUMENTS]: 'new',
  [CLAIM_STATUS.NEW]: 'new',
  [CLAIM_STATUS.UNDER_REVIEW]: 'review',
  [CLAIM_STATUS.MORE_INFO_REQUIRED]: 'waiting',
  [CLAIM_STATUS.APPROVED]: 'finish',
  [CLAIM_STATUS.SETTLEMENT_IN_PROGRESS]: 'finish',
  [CLAIM_STATUS.DENIED]: 'finish',
  [CLAIM_STATUS.CLOSED]: 'closed',
}

export function claimStage(claim) {
  return STAGE_BY_STATUS[claim.status] ?? 'new'
}

export function isOpenClaim(claim) {
  return claimStage(claim) !== 'closed'
}

export function stageLabel(stageId) {
  return CLAIM_STAGES.find((s) => s.id === stageId)?.label ?? stageId
}

// Whole days since the claim was reported.
export function daysOpen(claim, now = new Date()) {
  return Math.max(0, Math.floor((now - new Date(claim.createdAt)) / 86400000))
}
