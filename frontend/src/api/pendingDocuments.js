// Documents a customer promised to send later (police report, estimate, photos). The server
// tracks them per claim (claim.pendingDocuments) with a due date; approval waits for them.

// Same order as the backend ClaimDocumentType enum.
export const PENDING_DOCUMENT_TITLES = { 0: 'Police report', 1: 'Damage photos', 2: 'Repair estimate', 4: 'Fire department report', 5: 'Final repair invoice' }

export function pendingDocumentName(documentType) {
  return (PENDING_DOCUMENT_TITLES[documentType] ?? 'Document').toLowerCase()
}

// Still expected: neither received nor waived ("no longer needed" in the customer view).
export function isOutstanding(pending) {
  return !pending.receivedAt && !pending.waivedAt && !pending.noLongerNeeded
}

export function outstandingDocuments(claim) {
  return (claim?.pendingDocuments ?? []).filter(isOutstanding)
}

export function dueDay(iso) {
  return new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
}
