import { useEffect, useState } from 'react'
import AutoApprovalBox from './AutoApprovalBox'
import { dueDay, outstandingDocuments, pendingDocumentName } from '../../../api/pendingDocuments'
import { apiFetch } from '../../../api/apiClient'
import { RISK_LEVEL,
  CLAIM_STATUS,
  COVERAGE_TYPE_LABELS,
  DECISION_TYPE,
  DECISION_TYPE_LABELS,
  EVALUATION_LINE_STATUS,
  EVALUATION_STATUS,
  EVALUATION_STATUS_LABELS,
  INFORMATION_REQUEST_STATUS,
  SETTLEMENT_METHOD_LABELS,
  SETTLEMENT_STATUS,
  CLAIM_DOCUMENT_TYPE,
  formatCurrency,
} from '../../../api/enums'
import { formatEventDate } from '../../../utils/formatDate'
import './evaluation.css'

const DECIDED = [CLAIM_STATUS.APPROVED, CLAIM_STATUS.DENIED, CLAIM_STATUS.SETTLEMENT_IN_PROGRESS, CLAIM_STATUS.CLOSED]
const VERSION_PILL = ['ev-pill-grey', 'ev-pill-green', 'ev-pill-red', 'ev-pill-grey']

// Suggested starting wording for the customer explanation; the adjuster edits it freely.
function suggestedExplanation(choice, evaluation, coverageNames) {
  const coverage = coverageNames || 'claim'
  if (choice === 'deny') {
    return `After review, we are unable to approve your ${coverage} claim. `
  }
  // Home claims (LOB Phase 4c): paid now, and the wear held back until the repair.
  if (evaluation.home) {
    const partial = choice === 'partial' ? ' Some of the items were reduced or not supported after review.' : ''
    const later = evaluation.home.heldBack > 0
      ? ` Up to ${formatCurrency(evaluation.home.heldBack)} more is paid once the repairs are done and you send the final invoice.`
      : ''
    return `Your claim is approved.${partial} We'll pay ${formatCurrency(evaluation.home.payNow)} now: what the damaged items are worth today, less your ${formatCurrency(evaluation.home.deductible)} deductible.${later}`
  }
  const deductibles = evaluation.coverages
    .filter((c) => c.isEvaluable && c.deductible != null)
    .map((c) => formatCurrency(c.deductible))
    .join(' and ')
  const partial = choice === 'partial' ? ' Some of the repair items were reduced or not supported after review.' : ''
  return `Your ${coverage} claim has been approved after review of the repair estimate.${partial} Your ${deductibles} policy deductible has been applied. Calculated payable: ${formatCurrency(evaluation.totalPayable ?? 0)}.`
}

// Why the server derived Full or Partial, in the adjuster's terms.
function derivedReason(evaluations, home) {
  const lines = evaluations.flatMap((e) => e.lines)
  const reduced = lines.filter(
    (l) => l.status === EVALUATION_LINE_STATUS.REDUCED || l.status === EVALUATION_LINE_STATUS.UNSUPPORTED
  ).length
  const capped = evaluations.reduce((sum, e) => sum + e.linesOverBenchmark, 0)
  const item = home ? 'item' : 'repair line'
  if (reduced > 0) {
    return `${reduced} ${item}${reduced === 1 ? ' was' : 's were'} reduced or not supported, so this is a Partial approval.`
  }
  if (home) return 'No item was reduced or unsupported, so this is a Full approval.'
  return capped > 0
    ? `No line was reduced or unsupported. ${capped} line${capped === 1 ? ' was' : 's were'} capped at the company benchmark, which is normal support, so this is a Full approval.`
    : 'No line was reduced or unsupported, so this is a Full approval.'
}

export default function DecisionTab({ claim, infoRequests, runAction, actionLoading, onOpenVerification, initialChoice = null }) {
  const [evaluation, setEvaluation] = useState(null)
  const [loadError, setLoadError] = useState(null)
  const [choice, setChoice] = useState(initialChoice)
  const [riskNote, setRiskNote] = useState('')
  const [explanation, setExplanation] = useState('')
  const [internalNote, setInternalNote] = useState('')

  useEffect(() => {
    apiFetch(`/claims/${claim.id}/evaluation`)
      .then(setEvaluation)
      .catch((err) => setLoadError(err.message))
  }, [claim.id, claim.status, claim.evaluationCompletedAt])

  if (loadError) {
    return <p className="error-text">{loadError}</p>
  }
  if (!evaluation) {
    return <p className="ev-hint">Loading decision...</p>
  }

  const coverageNames = evaluation.coverages.map((c) => COVERAGE_TYPE_LABELS[c.coverageType]).join(' / ')
  const notEvaluable = evaluation.coverages.filter((c) => !c.isEvaluable)

  if (DECIDED.includes(claim.status)) {
    return <DecisionRecorded claim={claim} evaluation={evaluation} runAction={runAction} actionLoading={actionLoading} />
  }

  const current = evaluation.evaluations
  const derived = evaluation.derivedDecisionType
  const payable = evaluation.totalPayable
  const openRequests = infoRequests.filter((r) => r.status === INFORMATION_REQUEST_STATUS.OPEN).length
  const underReview = claim.status === CLAIM_STATUS.UNDER_REVIEW
  // The server sets this only while every evaluable coverage has a finalized, current version.
  const finalized = evaluation.evaluationCompletedAt != null
  const outOfDate = current.some((e) => e.status === EVALUATION_STATUS.STALE)

  // A document the customer promised blocks approval until it arrives or is waived.
  const waitingFor = outstandingDocuments(claim)[0]

  // Why each approval option is unavailable (null = available). Mirrors the server gate.
  function approvalBlocker(type) {
    if (claim.underInvestigation) return 'Under investigation: close the investigation first.'
    if (waitingFor) return `Waiting for the ${pendingDocumentName(waitingFor.documentType)}.`
    if (!claim.verificationCompletedAt) return 'Complete verification first.'
    if (outOfDate) return 'The evaluation is out of date. Revise and finalize it first.'
    if (!finalized) return 'Finalize the evaluation first.'
    if (!(payable > 0)) return 'Calculated payable is $0. Below-deductible handling is not supported yet.'
    if (derived !== type) {
      return type === DECISION_TYPE.FULL ? 'Some lines were reduced or not supported.' : 'Nothing was reduced or unsupported.'
    }
    return null
  }

  const what = evaluation.home ? 'item' : 'repair line'
  const options = [
    { id: 'full', label: 'Full approval', text: `No ${what} reduced or unsupported.`, blocker: approvalBlocker(DECISION_TYPE.FULL) },
    { id: 'partial', label: 'Partial approval', text: `At least one ${evaluation.home ? 'item' : 'line'} reduced or not supported.`, blocker: approvalBlocker(DECISION_TYPE.PARTIAL) },
    { id: 'deny', label: 'Denial', text: 'No payable covered loss. Does not need an evaluation.', blocker: null },
  ]

  function select(option) {
    if (option.blocker) return
    setChoice(option.id)
    if (!explanation.trim()) {
      setExplanation(suggestedExplanation(option.id, evaluation, coverageNames))
    }
  }

  // B2b: approving a High-risk claim needs a note on why the risk doesn't change the decision.
  const highRisk = claim.riskLevel === RISK_LEVEL.HIGH
  const approving = choice === 'full' || choice === 'partial'
  const checklist = [
    { label: 'Verification complete', ok: claim.verificationCompletedAt != null, required: choice !== 'deny' },
    { label: 'Evaluation finalized and current', ok: finalized, required: choice !== 'deny' },
    { label: 'No open information requests', ok: openRequests === 0, required: true },
    { label: 'Customer explanation written', ok: explanation.trim() !== '', required: true },
    { label: 'Internal note written', ok: internalNote.trim() !== '', required: true },
    ...(highRisk && approving ? [{ label: 'Why approve despite the High risk', ok: riskNote.trim().length >= 10, required: true }] : []),
  ]
  const canSubmit = underReview && choice != null && checklist.every((item) => item.ok || !item.required)

  function handleSubmit() {
    const body =
      choice === 'deny'
        ? { customerExplanation: explanation.trim(), internalNote: internalNote.trim() }
        : {
            decisionType: choice === 'full' ? DECISION_TYPE.FULL : DECISION_TYPE.PARTIAL,
            customerExplanation: explanation.trim(),
            internalNote: internalNote.trim(),
            riskNote: highRisk ? riskNote.trim() : null,
          }
    runAction(choice === 'deny' ? 'deny' : 'approve', body).catch(() => {})
  }

  return (
    <div className="cs-with-rail">
      <div className="ev-main">
        <AutoApprovalBox claim={claim} />
        {waitingFor && underReview && (
          <div className={`cs-notice ${waitingFor.isOverdue ? 'cs-notice-bad' : 'cs-notice-warn'}`}>
            <div>
              <b>
                Waiting for the {pendingDocumentName(waitingFor.documentType)} (due {dueDay(waitingFor.dueAt)}
                {waitingFor.isOverdue ? ', overdue' : ''}).
              </b>{' '}
              Approve once it arrives, or waive it on the Verification tab with a reason. You can still deny.
            </div>
            {onOpenVerification && (
              <div className="cs-row">
                <button type="button" className="cs-btn cs-btn-ghost" onClick={onOpenVerification}>
                  Go to Verification
                </button>
              </div>
            )}
          </div>
        )}
        <div className="cs-panel">
          <div className="cs-panel-section">
            <p className="ev-label">Evaluation used for this decision</p>
            {current.length === 0 ? (
              <p className="ev-hint">No evaluation yet. An approval needs a finalized evaluation; a denial does not.</p>
            ) : (
              <div className="cs-kv">
                {current.map((e) => (
                  <div key={e.id}>
                    <span>{COVERAGE_TYPE_LABELS[e.coverageType]}</span>
                    <b>
                      Version {e.version}{' '}
                      <span className={`ev-pill ${VERSION_PILL[e.status]}`}>{EVALUATION_STATUS_LABELS[e.status]}</span>
                    </b>
                  </div>
                ))}
                <div>
                  <span>{evaluation.home ? 'Replacement cost' : 'Supported loss'}</span>
                  <b>{finalized ? formatCurrency(current.reduce((sum, e) => sum + e.supportedLossAmount, 0)) : '—'}</b>
                </div>
                <div>
                  <span>{evaluation.home ? 'Pay now' : 'Calculated payable'}</span>
                  <b>{finalized ? formatCurrency(payable ?? 0) : '—'}</b>
                </div>
                {evaluation.home && (
                  <div>
                    <span>After the repair (up to)</span>
                    <b>{finalized ? formatCurrency(evaluation.home.heldBack) : '—'}</b>
                  </div>
                )}
              </div>
            )}
            {notEvaluable.length > 0 && (
              <p className="ev-hint">
                {notEvaluable.map((c) => COVERAGE_TYPE_LABELS[c.coverageType]).join(', ')}{' '}
                {notEvaluable.length === 1 ? 'is' : 'are'} recorded but not part of this payable. Mention it in the customer
                explanation.
              </p>
            )}
          </div>

          <div className="cs-panel-section">
            <p className="ev-label">Decision</p>
            <div className="ev-options" role="radiogroup" aria-label="Coverage decision">
              {options.map((option) => (
                <button
                  key={option.id}
                  type="button"
                  role="radio"
                  aria-checked={choice === option.id}
                  className="ev-option"
                  disabled={!underReview || option.blocker != null}
                  onClick={() => select(option)}
                >
                  <b>{option.label}</b>
                  <span>{option.text}</span>
                  {option.blocker && <em>{option.blocker}</em>}
                </button>
              ))}
            </div>
            {finalized && derived != null && (
              <div className="ev-explain">
                <b>Why {DECISION_TYPE_LABELS[derived]}:</b>
                <span>{derivedReason(current, evaluation.home)}</span>
              </div>
            )}
          </div>

          <div className="cs-panel-section ev-form">
            <label className="ev-field">
              Explanation for the customer
              <textarea id="dec-explanation" value={explanation} onChange={(e) => setExplanation(e.target.value)} rows={4} disabled={!underReview} />
            </label>
            <label className="ev-field">
              Internal note (never shown to the customer)
              <textarea id="dec-note" value={internalNote} onChange={(e) => setInternalNote(e.target.value)} rows={2} disabled={!underReview} />
            </label>
            {highRisk && approving && (
              <>
                <div className="cs-notice cs-notice-warn">
                  <div>
                    <b>This claim is High risk.</b> Approving it needs a short internal note on why the risk doesn&apos;t change the decision. It&apos;s kept
                    for audits and shows which signals matter.
                  </div>
                </div>
                <label className="ev-field">
                  Why approve despite the risk? (at least 10 characters, internal)
                  <textarea id="dec-risk-note" value={riskNote} onChange={(e) => setRiskNote(e.target.value)} rows={2} disabled={!underReview} />
                </label>
              </>
            )}
          </div>
        </div>
      </div>

      <aside className="cs-rail cs-panel">
        <div className="cs-panel-section">
          <p className="ev-label">Before submitting</p>
          <div className="ev-chips" style={{ flexDirection: 'column', alignItems: 'flex-start' }}>
            {checklist.map((item) => (
              <span key={item.label} className={item.ok ? 'ev-chip-ok' : item.required ? 'ev-chip-no' : 'ev-muted'}>
                {item.label}
                {!item.ok && !item.required && ' (not needed for denial)'}
              </span>
            ))}
          </div>
          {!underReview && <p className="ev-line-bad">The claim must be Under Review to record a decision.</p>}
          <button type="button" className="cs-btn cs-btn-full" onClick={handleSubmit} disabled={!canSubmit || actionLoading}>
            Submit decision
          </button>
        </div>
      </aside>
    </div>
  )
}

function DecisionRecorded({ claim, evaluation, runAction, actionLoading }) {
  // A closed claim keeps DecisionType only if it was approved.
  const denied = claim.status === CLAIM_STATUS.DENIED || (claim.status === CLAIM_STATUS.CLOSED && claim.decisionType == null)
  const label = denied ? 'Denied' : DECISION_TYPE_LABELS[claim.decisionType] ?? 'Approved'

  return (
    <>
      {claim.autoApprovedAt && <AutoApprovalBox claim={claim} />}
    <div className="cs-with-rail">
      <div className="cs-panel">
        <div className="cs-panel-section">
          <p className="ev-label">Decision recorded</p>
          <div className="cs-kv">
            <div>
              <span>Decision</span>
              <b><span className={`ev-pill ${denied ? 'ev-pill-red' : 'ev-pill-green'}`}>{label}</span></b>
            </div>
            {!denied && (
              <div>
                <span>{claim.heldBackAmount > 0 ? 'Pay now' : 'Calculated payable'}</span>
                <b>{formatCurrency(claim.payableAmount ?? evaluation.totalPayable ?? 0)}</b>
              </div>
            )}
            {!denied && claim.heldBackAmount > 0 && (
              <div>
                <span>After the repair (up to)</span>
                <b>{formatCurrency(claim.heldBackAmount)}</b>
              </div>
            )}
          </div>
        </div>
        <div className="cs-panel-section">
          <p className="ev-label">Explanation for the customer</p>
          <p>{claim.decisionReason || <span className="ev-muted">None recorded.</span>}</p>
          <p className="ev-hint">The internal note is on Overview, under Internal notes.</p>
        </div>
      </div>

      <aside className="cs-rail cs-panel">
        {denied ? (
          <DeniedRail claim={claim} runAction={runAction} actionLoading={actionLoading} />
        ) : (
          <SettlementRail claim={claim} runAction={runAction} actionLoading={actionLoading} />
        )}
      </aside>
    </div>
    </>
  )
}

function DeniedRail({ claim, runAction, actionLoading }) {
  return (
    <div className="cs-panel-section">
      <p className="ev-label">Next step</p>
      {claim.status === CLAIM_STATUS.CLOSED ? (
        <p className="ev-hint">Closed {formatEventDate(claim.closedAt)}. No further actions for this claim.</p>
      ) : (
        <>
          <p>This claim was denied. Closing it finishes the file; the denial reason and history stay as they are.</p>
          <button type="button" className="cs-btn cs-btn-full" onClick={() => runAction('close').catch(() => {})} disabled={actionLoading}>
            Close claim
          </button>
        </>
      )}
    </div>
  )
}

// Approved -> Start settlement -> record amount/method/reference (+ internal note when the
// amount is lower than approved) -> Close claim. The server enforces the same rules.
function SettlementRail({ claim, runAction, actionLoading }) {
  const [settlement, setSettlement] = useState(null)
  const [amount, setAmount] = useState('')
  const [method, setMethod] = useState('')
  const [reference, setReference] = useState('')
  const [note, setNote] = useState('')
  const started = claim.status === CLAIM_STATUS.SETTLEMENT_IN_PROGRESS || claim.status === CLAIM_STATUS.CLOSED

  // `claim` is a new object after every action's reload, so recording the settlement (which
  // leaves the claim status unchanged) still refetches it.
  useEffect(() => {
    if (!started) return
    apiFetch(`/claims/${claim.id}/settlement`)
      .then((s) => {
        setSettlement(s)
        setAmount((prev) => prev || String(s.approvedAmount))
      })
      .catch(() => setSettlement(null))
  }, [claim, started])

  if (claim.status === CLAIM_STATUS.APPROVED) {
    return (
      <div className="cs-panel-section">
        <p className="ev-label">Settlement</p>
        <div className="ev-money">
          <div><span>Approved amount</span><b>{formatCurrency(claim.payableAmount ?? 0)}</b></div>
        </div>
        <button type="button" className="cs-btn cs-btn-full" onClick={() => runAction('start-settlement').catch(() => {})} disabled={actionLoading}>
          Start settlement
        </button>
      </div>
    )
  }

  if (!settlement) {
    return (
      <div className="cs-panel-section">
        <p className="ev-label">Settlement</p>
        <p className="ev-hint">{claim.status === CLAIM_STATUS.CLOSED ? `Closed ${formatEventDate(claim.closedAt)}.` : 'Loading settlement...'}</p>
      </div>
    )
  }

  if (settlement.status === SETTLEMENT_STATUS.SETTLED) {
    const heldBack = settlement.heldBack
    const heldBackOpen = heldBack && heldBack.secondPaidAt == null && heldBack.releasedAt == null
    return (
      <>
      <div className="cs-panel-section">
        <p className="ev-label">
          {heldBack ? 'First payment' : 'Settlement'} <span className="ev-pill ev-pill-green">{heldBack ? 'Paid' : 'Settled'}</span>
        </p>
        <div className="ev-money">
          <div><span>Settled</span><b>{formatCurrency(settlement.settlementAmount)} of {formatCurrency(settlement.approvedAmount)}</b></div>
          <div><span>Method</span><b>{SETTLEMENT_METHOD_LABELS[settlement.method]}</b></div>
          {settlement.reference && <div><span>Reference</span><b>{settlement.reference}</b></div>}
          <div><span>Recorded</span><b>{settlement.recordedByName} · {formatEventDate(settlement.recordedAt)}</b></div>
        </div>
        {settlement.internalNote && (
          <p className="ev-hint">
            <b>Internal note:</b> {settlement.internalNote}
          </p>
        )}
        {!heldBack &&
          (claim.status === CLAIM_STATUS.CLOSED ? (
            <p className="ev-hint">Closed {formatEventDate(claim.closedAt)}. No further actions for this claim.</p>
          ) : (
            <button type="button" className="cs-btn cs-btn-full" onClick={() => runAction('close').catch(() => {})} disabled={actionLoading}>
              Close claim
            </button>
          ))}
      </div>
      {heldBack && (
        <HeldBackSection claim={claim} heldBack={heldBack} open={heldBackOpen} runAction={runAction} actionLoading={actionLoading} />
      )}
      </>
    )
  }

  const value = Number(amount)
  const tooHigh = value > settlement.approvedAmount
  const lower = value > 0 && value < settlement.approvedAmount
  const canRecord = value > 0 && !tooHigh && method !== '' && (!lower || note.trim() !== '')

  function record() {
    runAction('settlement', {
      settlementAmount: value,
      method: Number(method),
      reference: reference.trim() || null,
      internalNote: note.trim() || null,
    }).catch(() => {})
  }

  return (
    <div className="cs-panel-section ev-form">
      <p className="ev-label">{settlement.heldBack ? 'First payment' : 'Settlement'}</p>
      <div className="ev-money">
        <div><span>{settlement.heldBack ? 'Pay now' : 'Approved amount'}</span><b>{formatCurrency(settlement.approvedAmount)}</b></div>
        {settlement.heldBack && <div><span>After the repair (up to)</span><b>{formatCurrency(settlement.heldBack.amount)}</b></div>}
      </div>
      {settlement.heldBack && (
        <p className="ev-hint">After this payment the customer has 180 days to send the final repair invoice for the held-back amount.</p>
      )}
      <label className="ev-field">
        {settlement.heldBack ? 'Amount paid now' : 'Settled amount'}
        <input type="number" min="0" step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      {tooHigh && <p className="ev-line-bad">Can&apos;t be more than the approved {formatCurrency(settlement.approvedAmount)}.</p>}
      <label className="ev-field">
        Method
        <select value={method} onChange={(e) => setMethod(e.target.value)}>
          <option value="">Choose...</option>
          {SETTLEMENT_METHOD_LABELS.map((label, index) => (
            <option key={label} value={index}>
              {label}
            </option>
          ))}
        </select>
      </label>
      <label className="ev-field">
        Reference (optional)
        <input type="text" value={reference} onChange={(e) => setReference(e.target.value)} placeholder="e.g. CHK-77" />
      </label>
      <label className="ev-field">
        {lower ? 'Internal note (required: less than approved)' : 'Internal note (optional)'}
        <textarea value={note} onChange={(e) => setNote(e.target.value)} rows={2} />
      </label>
      <p className="ev-hint">Internal notes are never shown to the customer.</p>
      <button type="button" className="cs-btn cs-btn-full" onClick={record} disabled={!canRecord || actionLoading}>
        {settlement.heldBack ? 'Record first payment' : 'Record settlement'}
      </button>
    </div>
  )
}

// Home claims (LOB Phase 4c): the wear held back until the repair. Waiting for the customer's final repair
// invoice (180 days) → the adjuster enters the invoice and receipt totals and records the second payment;
// or, once overdue, closes the claim without it. The server enforces the same rules.
function HeldBackSection({ claim, heldBack, open, runAction, actionLoading }) {
  const [invoice, setInvoice] = useState('')
  const [receipts, setReceipts] = useState('')
  const [suggested, setSuggested] = useState(null)
  const [amount, setAmount] = useState('')
  const [method, setMethod] = useState('')
  const [reference, setReference] = useState('')
  const [note, setNote] = useState('')
  const [reason, setReason] = useState('')
  const proof = (claim.pendingDocuments ?? []).find((p) => p.documentType === CLAIM_DOCUMENT_TYPE.REPAIR_INVOICE)
  const received = proof?.receivedAt != null
  const overdue = proof && proof.receivedAt == null && proof.waivedAt == null && new Date(proof.dueAt) < new Date()

  // The most the second payment can be for these totals, from the server.
  useEffect(() => {
    if (!open || !received || (invoice === '' && receipts === '')) {
      setSuggested(null)
      return
    }
    let current = true
    const query = new URLSearchParams()
    if (invoice !== '') query.set('invoiceTotal', invoice)
    if (receipts !== '') query.set('receiptsTotal', receipts)
    apiFetch(`/claims/${claim.id}/settlement/second-payment-suggestion?${query}`)
      .then((r) => {
        if (!current) return
        setSuggested(r.suggested)
        setAmount(String(r.suggested))
      })
      .catch(() => current && setSuggested(null))
    return () => {
      current = false
    }
  }, [claim.id, open, received, invoice, receipts])

  const head = (
    <p className="ev-label">
      After the repair{' '}
      {heldBack.secondPaidAt ? (
        <span className="ev-pill ev-pill-green">Paid</span>
      ) : heldBack.releasedAt ? (
        <span className="ev-pill ev-pill-grey">Not paid</span>
      ) : (
        <span className={`ev-pill ${overdue ? 'ev-pill-red' : 'ev-pill-grey'}`}>{received ? 'Invoice received' : overdue ? 'Overdue' : 'Waiting'}</span>
      )}
    </p>
  )

  if (!open) {
    return (
      <div className="cs-panel-section">
        {head}
        <div className="ev-money">
          <div><span>Held back</span><b>{formatCurrency(heldBack.amount)}</b></div>
          {heldBack.secondPaidAt && (
            <>
              <div><span>Paid after the repair</span><b>{formatCurrency(heldBack.secondPaymentAmount)}</b></div>
              {heldBack.invoiceTotal != null && <div><span>Final invoice</span><b>{formatCurrency(heldBack.invoiceTotal)}</b></div>}
              {heldBack.receiptsTotal != null && <div><span>Receipts</span><b>{formatCurrency(heldBack.receiptsTotal)}</b></div>}
              <div><span>Method</span><b>{SETTLEMENT_METHOD_LABELS[heldBack.secondPaymentMethod]}{heldBack.secondPaymentReference ? ` · ${heldBack.secondPaymentReference}` : ''}</b></div>
              <div><span>Recorded</span><b>{formatEventDate(heldBack.secondPaidAt)}</b></div>
            </>
          )}
        </div>
        {heldBack.secondPaymentNote && <p className="ev-hint"><b>Internal note:</b> {heldBack.secondPaymentNote}</p>}
        {heldBack.releasedAt && (
          <p className="ev-hint">
            Closed without the held-back amount {formatEventDate(heldBack.releasedAt)}. <b>Reason (internal):</b> {heldBack.releaseReason}
          </p>
        )}
        {claim.status === CLAIM_STATUS.CLOSED ? (
          <p className="ev-hint">Closed {formatEventDate(claim.closedAt)}. No further actions for this claim.</p>
        ) : (
          <button type="button" className="cs-btn cs-btn-full" onClick={() => runAction('close').catch(() => {})} disabled={actionLoading}>
            Close claim
          </button>
        )}
      </div>
    )
  }

  if (!received) {
    return (
      <div className="cs-panel-section ev-form">
        {head}
        <div className="ev-money">
          <div><span>Held back</span><b>{formatCurrency(heldBack.amount)}</b></div>
          <div><span>Final invoice due</span><b>{proof ? formatEventDate(proof.dueAt) : '—'}</b></div>
        </div>
        <p className="ev-hint">
          Waiting for proof of repair: the customer uploads the contractor&apos;s final invoice (and receipts for replaced belongings) on their
          claim page.
        </p>
        {overdue && (
          <>
            <label className="ev-field">
              Why close without it? (internal, at least 10 characters)
              <textarea id="held-back-reason" value={reason} onChange={(e) => setReason(e.target.value)} rows={2} />
            </label>
            <button
              type="button"
              className="cs-btn cs-btn-full"
              onClick={() => runAction('settlement/close-without-held-back', { reason: reason.trim() }).catch(() => {})}
              disabled={reason.trim().length < 10 || actionLoading}
            >
              Close without the held-back amount
            </button>
          </>
        )}
      </div>
    )
  }

  const value = Number(amount)
  const lower = suggested != null && value > 0 && value < suggested
  const canPay = suggested != null && value > 0 && value <= suggested && method !== '' && (!lower || note.trim() !== '')

  return (
    <div className="cs-panel-section ev-form">
      {head}
      <div className="ev-money">
        <div><span>Held back</span><b>{formatCurrency(heldBack.amount)}</b></div>
      </div>
      <p className="ev-hint">
        The final invoice has arrived (Verification tab). Pay what was actually spent above the worth today already counted, up to the
        held-back amount.
      </p>
      <label className="ev-field">
        House: final invoice total ($)
        <input id="held-back-invoice" type="number" min="0" step="0.01" value={invoice} onChange={(e) => setInvoice(e.target.value)} />
      </label>
      <label className="ev-field">
        Belongings: receipts total ($)
        <input id="held-back-receipts" type="number" min="0" step="0.01" value={receipts} onChange={(e) => setReceipts(e.target.value)} />
      </label>
      {suggested != null && <p className="ev-hint">At most {formatCurrency(suggested)} for these totals.</p>}
      <label className="ev-field">
        Second payment ($)
        <input id="held-back-amount" type="number" min="0" step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      {suggested != null && value > suggested && <p className="ev-line-bad">Can&apos;t be more than {formatCurrency(suggested)}.</p>}
      <label className="ev-field">
        Method
        <select id="held-back-method" value={method} onChange={(e) => setMethod(e.target.value)}>
          <option value="">Choose...</option>
          {SETTLEMENT_METHOD_LABELS.map((label, index) => (
            <option key={label} value={index}>{label}</option>
          ))}
        </select>
      </label>
      <label className="ev-field">
        Reference (optional)
        <input id="held-back-reference" type="text" value={reference} onChange={(e) => setReference(e.target.value)} />
      </label>
      <label className="ev-field">
        {lower ? 'Internal note (required: less than the most)' : 'Internal note (optional)'}
        <textarea id="held-back-note" value={note} onChange={(e) => setNote(e.target.value)} rows={2} />
      </label>
      <button
        type="button"
        className="cs-btn cs-btn-full"
        onClick={() =>
          runAction('settlement/second-payment', {
            invoiceTotal: invoice === '' ? null : Number(invoice),
            receiptsTotal: receipts === '' ? null : Number(receipts),
            amount: value,
            method: Number(method),
            reference: reference.trim() || null,
            internalNote: note.trim() || null,
          }).catch(() => {})
        }
        disabled={!canPay || actionLoading}
      >
        Confirm repair and record second payment
      </button>
    </div>
  )
}
