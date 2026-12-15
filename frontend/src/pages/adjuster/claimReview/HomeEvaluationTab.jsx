import { useEffect, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import {
  CLAIM_DOCUMENT_TYPE,
  CLAIM_STATUS,
  COVERAGE_TYPE,
  COVERAGE_TYPE_LABELS,
  EVALUATION_LINE_STATUS,
  EVALUATION_LINE_STATUS_LABELS,
  EVALUATION_STATUS,
  EVALUATION_STATUS_LABELS,
  SETTLEMENT_BASIS_LABELS,
  formatCurrency,
} from '../../../api/enums'
import { formatIncidentDate } from '../../../utils/formatDate'
import './evaluation.css'

const STATUS_PILL = ['ev-pill-amber', 'ev-pill-green', 'ev-pill-amber', 'ev-pill-red']
const VERSION_PILL = ['ev-pill-grey', 'ev-pill-green', 'ev-pill-red', 'ev-pill-grey']

// What each coverage pays for, in the adjuster's terms.
const COVERAGE_HINT = {
  [COVERAGE_TYPE.DWELLING]: 'The house itself. The wear is held back and paid once the repair is done (within 180 days of the first payment).',
  [COVERAGE_TYPE.OTHER_STRUCTURES]: 'Garage, fence, shed. The wear is held back and paid once the repair is done.',
  [COVERAGE_TYPE.PERSONAL_PROPERTY]: 'Belongings.',
  [COVERAGE_TYPE.LOSS_OF_USE]: 'Extra living costs while the home can’t be lived in, from receipts: no wear, no deductible.',
}

const isExpense = (coverageType) => coverageType === COVERAGE_TYPE.LOSS_OF_USE
// Building kinds serve Dwelling and Other Structures; belongings kinds serve Personal Property.
const kindGroup = (coverageType) => (coverageType === COVERAGE_TYPE.PERSONAL_PROPERTY ? COVERAGE_TYPE.PERSONAL_PROPERTY : COVERAGE_TYPE.DWELLING)

function emptyForm() {
  return { description: '', kind: '', cost: '', age: '', date: '', status: EVALUATION_LINE_STATUS.SUPPORTED, supported: '', reason: '', wear: '', wearReason: '', changeWear: false }
}

function toForm(line) {
  return {
    description: line.description,
    kind: line.itemLifespanId != null ? String(line.itemLifespanId) : '',
    cost: String(line.estimatedAmount),
    age: line.ageYears != null ? String(line.ageYears) : '',
    date: line.expenseDate ?? '',
    status: line.status,
    supported: line.status === EVALUATION_LINE_STATUS.REDUCED ? String(line.supportedAmount) : '',
    reason: line.reason ?? '',
    wear: line.wearOverrideReason ? String(line.wearPercent) : '',
    wearReason: line.wearOverrideReason ?? '',
    changeWear: line.wearOverrideReason != null,
  }
}

function toRequest(form, coverageId, sourceDocumentId) {
  return {
    claimCoverageId: coverageId,
    description: form.description,
    repairCategory: null,
    estimatedAmount: Number(form.cost) || 0,
    status: Number(form.status),
    supportedAmount: Number(form.status) === EVALUATION_LINE_STATUS.REDUCED ? Number(form.supported) || 0 : null,
    reason: form.reason.trim() || null,
    overrideReason: null,
    sourceClaimDocumentId: sourceDocumentId ?? null,
    itemLifespanId: form.kind === '' ? null : Number(form.kind),
    ageYears: form.age === '' ? null : Number(form.age),
    wearPercentOverride: form.changeWear && form.wear !== '' ? Number(form.wear) : null,
    wearOverrideReason: form.changeWear ? form.wearReason.trim() || null : null,
    expenseDate: form.date || null,
  }
}

const pct = (value) => `${Number(value ?? 0).toLocaleString('en-US', { maximumFractionDigits: 1 })}%`

// Home claims (LOB Phase 4c): each damaged item with its replacement cost, kind (typical lifespan) and age;
// ClaimSphere works out the wear (age ÷ lifespan, at most 80%) and the worth today, splits the claim's one
// deductible and shows what is paid now and held back until the repair. The server re-checks every rule.
export default function HomeEvaluationTab({ claim, documents, infoRequests, reload, onContinue, onOpenVerification }) {
  const [evaluation, setEvaluation] = useState(null)
  const [loadError, setLoadError] = useState(null)
  const [selectedCoverageId, setSelectedCoverageId] = useState(null)
  const [editor, setEditor] = useState(null) // { lineId, form, error }
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState(null)
  const [staleReason, setStaleReason] = useState('')

  useEffect(() => {
    apiFetch(`/claims/${claim.id}/evaluation`)
      .then(setEvaluation)
      .catch((err) => setLoadError(err.message))
  }, [claim.id, claim.status, claim.verificationCompletedAt, documents, infoRequests])

  if (loadError) return <p className="error-text">{loadError}</p>
  if (!evaluation) return <p className="ev-hint">Loading evaluation...</p>

  const home = evaluation.home
  const evaluable = evaluation.coverages.filter((c) => c.isEvaluable)
  const coverageId = selectedCoverageId ?? evaluable[0]?.claimCoverageId
  const coverage = evaluable.find((c) => c.claimCoverageId === coverageId)
  const current = evaluation.evaluations.find((e) => e.claimCoverageId === coverageId) ?? null
  const isDraft = !current || current.status === EVALUATION_STATUS.DRAFT
  const isStale = current?.status === EVALUATION_STATUS.STALE
  const underReview = claim.status === CLAIM_STATUS.UNDER_REVIEW
  const editable = isDraft && underReview && claim.verificationCompletedAt != null && coverage != null
  const allFinalized = evaluation.evaluationCompletedAt != null
  const lines = current?.lines ?? []
  const expense = coverage && isExpense(coverage.coverageType)
  const kinds = coverage ? home.lifespans.filter((k) => k.forCoverage === kindGroup(coverage.coverageType)) : []
  const kindOf = (id) => home.lifespans.find((k) => k.id === id)
  const estimates = documents.filter((d) => d.documentType === CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE)
  const latestEstimate = estimates[estimates.length - 1]

  function call(path, method, body, refreshClaim) {
    setBusy(true)
    setActionError(null)
    return apiFetch(`/claims/${claim.id}/evaluation${path}`, { method, body: body ? JSON.stringify(body) : undefined })
      .then((result) => {
        setEvaluation(result)
        if (refreshClaim) reload()
        return result
      })
      .finally(() => setBusy(false))
  }

  function updateForm(field, value) {
    setEditor((prev) => ({ ...prev, form: { ...prev.form, [field]: value } }))
  }

  function saveLine() {
    const source = !expense && coverage.coverageType !== COVERAGE_TYPE.PERSONAL_PROPERTY ? latestEstimate?.id : null
    const request = toRequest(editor.form, coverageId, source)
    const saved = editor.lineId == null ? call('/lines', 'POST', request) : call(`/lines/${editor.lineId}`, 'PUT', request)
    saved.then(() => setEditor(null)).catch((err) => setEditor((prev) => ({ ...prev, error: err.message })))
  }

  function removeLine() {
    call(`/lines/${editor.lineId}`, 'DELETE')
      .then(() => setEditor(null))
      .catch((err) => setEditor((prev) => ({ ...prev, error: err.message })))
  }

  const form = editor?.form
  const formKind = form && form.kind !== '' ? kindOf(Number(form.kind)) : null
  // Display only: the server works out the real wear when the item is saved.
  const previewWear = form
    ? form.changeWear && form.wear !== ''
      ? Number(form.wear)
      : formKind?.lifespanYears && form.age !== ''
        ? Math.min((Number(form.age) / formKind.lifespanYears) * 100, 80)
        : 0
    : 0

  return (
    <div className="cs-with-rail">
      <div className="ev-main">
        <div className="ev-seg" role="group" aria-label="Coverage">
          {evaluable.map((c) => {
            const e = evaluation.evaluations.find((x) => x.claimCoverageId === c.claimCoverageId)
            return (
              <button
                key={c.claimCoverageId}
                type="button"
                aria-pressed={c.claimCoverageId === coverageId}
                onClick={() => {
                  setSelectedCoverageId(c.claimCoverageId)
                  setEditor(null)
                }}
              >
                {COVERAGE_TYPE_LABELS[c.coverageType]}
                {e ? ` · ${e.lines.length} · ${formatCurrency(e.supportedLossAmount)}` : ''}
              </button>
            )
          })}
        </div>

        {isDraft && !editable && evaluation.blockingReasons.length > 0 && (
          <div className="cs-notice cs-notice-info">
            <div>{evaluation.blockingReasons.join(' ')}</div>
            {claim.verificationCompletedAt == null && (
              <div className="cs-row">
                <button type="button" className="cs-btn cs-btn-ghost" onClick={onOpenVerification}>Go to verification</button>
              </div>
            )}
          </div>
        )}

        {home.warnings.map((w) => (
          <div className="ev-notice ev-notice-warn" key={w}>
            <div>{w}</div>
          </div>
        ))}

        {isStale && (
          <div className="ev-notice ev-notice-bad">
            <div>
              <b>Evaluation out of date:</b> “{current.staleReason}” Start a revision to copy these items into version {current.version + 1}.
            </div>
            <div className="ev-row">
              <button type="button" className="cs-btn" onClick={() => call('/revise', 'POST', null, true).catch((err) => setActionError(err.message))} disabled={busy || !underReview}>
                Start revision (version {current.version + 1})
              </button>
            </div>
          </div>
        )}

        {coverage && (
          <div className="cs-panel">
            <div className="cs-panel-section">
              <p className="ev-label">
                <span>
                  {COVERAGE_TYPE_LABELS[coverage.coverageType]}
                  {current && (
                    <>
                      {' '}· version {current.version}{' '}
                      <span className={`ev-pill ${VERSION_PILL[current.status]}`}>{EVALUATION_STATUS_LABELS[current.status]}</span>
                    </>
                  )}
                </span>
                {editable && !editor && (
                  <button type="button" className="ev-link" onClick={() => setEditor({ lineId: null, form: emptyForm(), error: null })}>
                    + Add {expense ? 'an expense' : 'an item'}
                  </button>
                )}
              </p>
              <p className="ev-hint">
                {COVERAGE_HINT[coverage.coverageType]}
                {coverage.coverageType === COVERAGE_TYPE.PERSONAL_PROPERTY && current?.settlementBasis != null &&
                  ` Paid at ${SETTLEMENT_BASIS_LABELS[current.settlementBasis].toLowerCase()} on this policy${current.settlementBasis === 1 ? ': the wear is never paid.' : ': the wear is held back and paid once the items are replaced (receipts).'}`}
              </p>
              {lines.length === 0 ? (
                <p className="ev-hint">No {expense ? 'expenses' : 'items'} yet.</p>
              ) : (
                <div className="cs-table-wrap">
                  <table className="cs-table" aria-label={`${COVERAGE_TYPE_LABELS[coverage.coverageType]} items`}>
                    <thead>
                      {expense ? (
                        <tr><th>Expense</th><th>Date</th><th className="cs-num">Amount</th><th>Status</th><th className="cs-num">Paid</th><th /></tr>
                      ) : (
                        <tr>
                          <th>Item</th><th>Kind of item</th><th className="cs-num">Replacement cost</th><th className="cs-num">Age</th>
                          <th className="cs-num">Lifespan</th><th className="cs-num">Wear</th><th className="cs-num">Worth today</th><th>Status</th><th />
                        </tr>
                      )}
                    </thead>
                    <tbody>
                      {lines.map((l) => (
                        <tr key={l.id}>
                          <td>
                            {l.description}
                            {l.reason && <span className="cs-second">{l.reason}</span>}
                            {l.wearOverrideReason && <span className="cs-second">Wear set by adjuster: {l.wearOverrideReason}</span>}
                          </td>
                          {expense ? (
                            <>
                              <td>{l.expenseDate ? formatIncidentDate(l.expenseDate) : '—'}</td>
                              <td className="cs-num">{formatCurrency(l.estimatedAmount)}</td>
                            </>
                          ) : (
                            <>
                              <td>{kindOf(l.itemLifespanId)?.name ?? '—'}</td>
                              <td className="cs-num">
                                {formatCurrency(l.supportedAmount ?? l.estimatedAmount)}
                                {l.supportedAmount != null && l.supportedAmount !== l.estimatedAmount && (
                                  <span className="cs-second">estimate {formatCurrency(l.estimatedAmount)}</span>
                                )}
                              </td>
                              <td className="cs-num">{l.lifespanYears ? `${l.ageYears} yrs` : '—'}</td>
                              <td className="cs-num">{l.lifespanYears ? `${l.lifespanYears} yrs` : 'no wear'}</td>
                              <td className="cs-num">
                                {pct(l.wearPercent)}
                                {l.wearCapped && <span className="cs-second">max 80%</span>}
                              </td>
                            </>
                          )}
                          {expense ? (
                            <>
                              <td><span className={`ev-pill ${STATUS_PILL[l.status]}`}>{EVALUATION_LINE_STATUS_LABELS[l.status]}</span></td>
                              <td className="cs-num">{formatCurrency(l.actualCashValue ?? 0)}</td>
                            </>
                          ) : (
                            <>
                              <td className="cs-num">{formatCurrency(l.actualCashValue ?? 0)}</td>
                              <td><span className={`ev-pill ${STATUS_PILL[l.status]}`}>{EVALUATION_LINE_STATUS_LABELS[l.status]}</span></td>
                            </>
                          )}
                          <td className="cs-actions">
                            {editable && !editor && (
                              <button type="button" className="ev-link" onClick={() => setEditor({ lineId: l.id, form: toForm(l), error: null })}>
                                Edit
                              </button>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>

            {editor && (
              <div className="cs-panel-section ev-form">
                <p className="ev-label">{editor.lineId == null ? `Add ${expense ? 'an expense' : 'an item'}` : 'Edit'}</p>
                {editor.error && <p className="ev-line-bad">{editor.error}</p>}
                <div className="ev-form-grid">
                  <label className="ev-field ev-field-wide">
                    {expense ? 'Expense' : 'Item'}
                    <input id="home-item-description" type="text" value={form.description} onChange={(e) => updateForm('description', e.target.value)} placeholder={expense ? 'e.g. Hotel, 21 nights at $140' : 'e.g. Kitchen cabinets, upper and lower'} />
                  </label>
                  {!expense && (
                    <label className="ev-field">
                      Kind of item
                      <select id="home-item-kind" value={form.kind} onChange={(e) => updateForm('kind', e.target.value)}>
                        <option value="">Choose...</option>
                        {kinds.map((k) => (
                          <option key={k.id} value={k.id}>{k.name} ({k.lifespanYears ? `${k.lifespanYears} yrs` : 'no wear'})</option>
                        ))}
                      </select>
                    </label>
                  )}
                  <label className="ev-field">
                    {expense ? 'Amount on the receipt ($)' : 'Replacement cost ($)'}
                    <input id="home-item-cost" type="number" min="0" step="0.01" value={form.cost} onChange={(e) => updateForm('cost', e.target.value)} />
                  </label>
                  {expense ? (
                    <label className="ev-field">
                      Date
                      <input id="home-item-date" type="date" value={form.date} onChange={(e) => updateForm('date', e.target.value)} />
                    </label>
                  ) : (
                    formKind?.lifespanYears != null && (
                      <label className="ev-field">
                        Age (years)
                        <input id="home-item-age" type="number" min="0" step="0.5" value={form.age} onChange={(e) => updateForm('age', e.target.value)} />
                      </label>
                    )
                  )}
                  <label className="ev-field">
                    Status
                    <select id="home-item-status" value={form.status} onChange={(e) => updateForm('status', Number(e.target.value))}>
                      {[EVALUATION_LINE_STATUS.SUPPORTED, EVALUATION_LINE_STATUS.REDUCED, EVALUATION_LINE_STATUS.UNSUPPORTED, EVALUATION_LINE_STATUS.NEEDS_REVIEW].map((s) => (
                        <option key={s} value={s}>{EVALUATION_LINE_STATUS_LABELS[s]}</option>
                      ))}
                    </select>
                  </label>
                  {form.status === EVALUATION_LINE_STATUS.REDUCED && (
                    <label className="ev-field">
                      Supported amount ($)
                      <input id="home-item-supported" type="number" min="0" step="0.01" value={form.supported} onChange={(e) => updateForm('supported', e.target.value)} />
                    </label>
                  )}
                  {(form.status === EVALUATION_LINE_STATUS.REDUCED || form.status === EVALUATION_LINE_STATUS.UNSUPPORTED) && (
                    <label className="ev-field ev-field-wide">
                      Why? (internal, required)
                      <input id="home-item-reason" type="text" value={form.reason} onChange={(e) => updateForm('reason', e.target.value)} />
                    </label>
                  )}
                </div>
                {!expense && formKind && (
                  <>
                    <p className="ev-hint">
                      Wear {pct(previewWear)}
                      {!form.changeWear && formKind.lifespanYears ? ` = ${form.age || 0} ÷ ${formKind.lifespanYears} years, at most 80%.` : '.'}{' '}
                      <button type="button" className="ev-link" onClick={() => updateForm('changeWear', !form.changeWear)}>
                        {form.changeWear ? 'Use age ÷ lifespan' : 'Change wear'}
                      </button>
                    </p>
                    {form.changeWear && (
                      <div className="ev-form-grid">
                        <label className="ev-field">
                          Wear %
                          <input id="home-item-wear" type="number" min="0" max="100" value={form.wear} onChange={(e) => updateForm('wear', e.target.value)} />
                        </label>
                        <label className="ev-field ev-field-wide">
                          Why? (internal, required)
                          <input id="home-item-wear-reason" type="text" value={form.wearReason} onChange={(e) => updateForm('wearReason', e.target.value)} placeholder="e.g. cabinets were in poor condition before the fire" />
                        </label>
                      </div>
                    )}
                  </>
                )}
                <div className="ev-row">
                  <button type="button" className="cs-btn" onClick={saveLine} disabled={busy}>Save</button>
                  <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setEditor(null)} disabled={busy}>Cancel</button>
                  {editor.lineId != null && (
                    <button type="button" className="ev-link" onClick={removeLine} disabled={busy}>Remove</button>
                  )}
                </div>
              </div>
            )}
          </div>
        )}
        {actionError && <p className="ev-line-bad">{actionError}</p>}
      </div>

      <aside className="cs-rail cs-panel">
        {current && coverage && (
          <div className="cs-panel-section">
            <p className="ev-label">{COVERAGE_TYPE_LABELS[coverage.coverageType]}</p>
            <div className="ev-money">
              {expense ? (
                <>
                  <div><span>Receipts</span><b>{formatCurrency(current.supportedLossAmount)}</b></div>
                  <div><span>Pay now</span><b>{formatCurrency(current.payableAmount ?? 0)}</b></div>
                </>
              ) : (
                <>
                  <div><span>Replacement cost</span><b>{formatCurrency(current.supportedLossAmount)}</b></div>
                  <div><span>Wear (depreciation)</span><b>− {formatCurrency(current.depreciationTotal ?? 0)}</b></div>
                  <div><span>Worth today</span><b>{formatCurrency(current.actualCashValueTotal ?? 0)}</b></div>
                  <div><span>Deductible{current.deductibleApplied > 0 ? ' (once per claim, taken here)' : ''}</span><b>− {formatCurrency(current.deductibleApplied ?? 0)}</b></div>
                  <div><span>Pay now</span><b>{formatCurrency(current.payableAmount ?? 0)}</b></div>
                  <div><span>Held back until the repair</span><b>{formatCurrency(current.heldBackAmount ?? 0)}</b></div>
                </>
              )}
              <div>
                <span>Limit</span>
                <b>
                  {formatCurrency(current.limit ?? 0)}
                  {current.extendedReplacementPercent ? ` + ${current.extendedReplacementPercent}%` : ''}
                  {current.limitMonths ? ` · ${current.limitMonths} months` : ''}
                </b>
              </div>
            </div>
            {current.limitApplied && <p className="ev-hint">The limit caps this coverage.</p>}
          </div>
        )}
        <div className="cs-panel-section">
          <p className="ev-label">Whole claim</p>
          <div className="ev-money">
            <div><span>Pay now</span><b>{formatCurrency(home.payNow)}</b></div>
            <div><span>After the repair (up to)</span><b>{formatCurrency(home.heldBack)}</b></div>
            <div><span>Total if fully repaired</span><b>{formatCurrency(home.totalIfRepaired)}</b></div>
          </div>
          <p className="ev-hint">
            One {formatCurrency(home.deductible)} deductible for the claim, taken from Dwelling first. Loss of Use has none.
            {home.stayedElsewhereSince && ` Staying elsewhere since ${formatIncidentDate(home.stayedElsewhereSince)}.`}
          </p>
        </div>
        <div className="cs-panel-section">
          {allFinalized ? (
            <>
              <p className="ev-line-ok">✓ Evaluation finalized.</p>
              {underReview && (
                <>
                  <button type="button" className="cs-btn cs-btn-full" onClick={onContinue}>Continue to decision</button>
                  <label className="ev-field" style={{ marginTop: 10 }}>
                    <textarea id="home-stale-reason" rows={2} aria-label="Why is the evaluation out of date?" placeholder="Why is the evaluation out of date? (required)" value={staleReason} onChange={(e) => setStaleReason(e.target.value)} />
                  </label>
                  <button
                    type="button"
                    className="cs-btn cs-btn-ghost cs-btn-full"
                    onClick={() => call('/mark-stale', 'POST', { reason: staleReason.trim() || null }, true).then(() => setStaleReason('')).catch((err) => setActionError(err.message))}
                    disabled={busy}
                  >
                    Mark out of date
                  </button>
                </>
              )}
            </>
          ) : (
            <>
              {!evaluation.canFinalize && evaluation.finalizeBlockers.map((b) => <p key={b} className="ev-line-bad">{b}</p>)}
              <button
                type="button"
                className="cs-btn cs-btn-full"
                onClick={() => call('/finalize', 'POST', { evaluationNote: null }, true).catch((err) => setActionError(err.message))}
                disabled={!evaluation.canFinalize || busy}
              >
                Finalize evaluation
              </button>
            </>
          )}
        </div>
      </aside>
    </div>
  )
}
