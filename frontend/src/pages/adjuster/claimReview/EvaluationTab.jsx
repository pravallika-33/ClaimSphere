import { useEffect, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import {
  ANALYSIS_REVIEW_OUTCOME,
  BENCHMARK_CHECK,
  CLAIM_DOCUMENT_TYPE,
  CLAIM_STATUS,
  COVERAGE_TYPE_LABELS,
  EVALUATION_LINE_STATUS,
  EVALUATION_LINE_STATUS_LABELS,
  EVALUATION_STATUS,
  EVALUATION_STATUS_LABELS,
  REPAIR_CATEGORY_LABELS,
  VEHICLE_CLASS_LABELS,
  formatCurrency,
} from '../../../api/enums'
import './evaluation.css'

// The AI returns category names; show them the way the evaluation labels them.
const CATEGORY_INDEX = { BodyExterior: 0, Glass: 1, Lighting: 2, PaintRefinish: 3, CalibrationElectronics: 4 }
const LINE_PILL = ['ev-pill-grey', 'ev-pill-green', 'ev-pill-amber', 'ev-pill-red']
const VERSION_PILL = ['ev-pill-grey', 'ev-pill-green', 'ev-pill-red', 'ev-pill-grey']

function shortDate(value) {
  return value ? new Date(value).toLocaleDateString('en-US', { month: 'short', day: 'numeric' }) : ''
}

function emptyForm(sourceDocumentId) {
  return {
    description: '',
    category: '',
    estimate: '',
    status: EVALUATION_LINE_STATUS.SUPPORTED,
    supported: '',
    reason: '',
    overrideReason: '',
    sourceDocumentId: sourceDocumentId ?? '',
  }
}

function toForm(line) {
  return {
    description: line.description,
    category: line.repairCategory ?? '',
    estimate: String(line.estimatedAmount),
    status: line.status,
    // A Supported line at the suggestion is shown blank so it keeps following the suggestion.
    supported:
      line.supportedAmount == null || (line.status === EVALUATION_LINE_STATUS.SUPPORTED && !line.isOverride)
        ? ''
        : String(line.supportedAmount),
    reason: line.reason ?? '',
    overrideReason: line.overrideReason ?? '',
    sourceDocumentId: line.sourceClaimDocumentId ?? '',
  }
}

// Only the adjuster's own inputs are sent; benchmark, suggestion, override flag and every
// total are decided by the server. Fields hidden for the chosen status are not sent, so a value
// typed before switching status never leaks into the request.
function toRequest(form, claimCoverageId) {
  const supported = form.status === EVALUATION_LINE_STATUS.SUPPORTED
  const takesAmount = supported || form.status === EVALUATION_LINE_STATUS.REDUCED
  return {
    claimCoverageId,
    description: form.description,
    repairCategory: form.category === '' ? null : Number(form.category),
    estimatedAmount: form.estimate === '' ? 0 : Number(form.estimate),
    status: form.status,
    supportedAmount: takesAmount && form.supported !== '' ? Number(form.supported) : null,
    reason: supported ? null : form.reason.trim() || null,
    overrideReason: supported ? form.overrideReason.trim() || null : null,
    sourceClaimDocumentId: form.sourceDocumentId === '' ? null : Number(form.sourceDocumentId),
  }
}

function BenchmarkCheck({ line }) {
  if (line.benchmarkCheck === BENCHMARK_CHECK.OVER) {
    return (
      <span className="ev-check ev-check-over">
        ⚠ Over by {formatCurrency(line.overBenchmarkBy)}
        <small>capped at {formatCurrency(line.benchmarkAmount)}</small>
      </span>
    )
  }
  if (line.benchmarkCheck === BENCHMARK_CHECK.WITHIN) {
    return (
      <span className="ev-check ev-check-within">
        ✓ Within benchmark
        <small>{formatCurrency(line.benchmarkAmount)}</small>
      </span>
    )
  }
  return (
    <span className="ev-check ev-check-none">
      No benchmark
      <small>Unusual item</small>
    </span>
  )
}

// Repair-line evaluation (Evaluation design §6–§20). The adjuster records the estimate's lines
// and decides each one; ClaimSphere looks up the benchmark, suggests the supported amount and
// calculates supported loss and payable. Finalizing, marking out of date and revising all go
// through the server, which re-checks every rule.
export default function EvaluationTab({ claim, documents, infoRequests, reload, onContinue, onOpenVerification }) {
  const [evaluation, setEvaluation] = useState(null)
  const [loadError, setLoadError] = useState(null)
  const [selectedCoverageId, setSelectedCoverageId] = useState(null)
  const [editor, setEditor] = useState(null) // { lineId, form, error }
  const [viewing, setViewing] = useState(null) // an older version, read-only
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState(null)
  const [note, setNote] = useState('')
  const [staleReason, setStaleReason] = useState('')
  const [staleOpen, setStaleOpen] = useState(false)
  const [analyses, setAnalyses] = useState([])

  useEffect(() => {
    Promise.all([apiFetch(`/claims/${claim.id}/evaluation`), apiFetch(`/claims/${claim.id}/document-analyses`)])
      .then(([e, a]) => {
        setEvaluation(e)
        setAnalyses(a)
      })
      .catch((err) => setLoadError(err.message))
  }, [claim.id, claim.status, claim.verificationCompletedAt, documents, infoRequests])

  if (loadError) {
    return <p className="error-text">{loadError}</p>
  }
  if (!evaluation) {
    return <p className="ev-hint">Loading evaluation...</p>
  }

  const evaluable = evaluation.coverages.filter((c) => c.isEvaluable)
  const notEvaluable = evaluation.coverages.filter((c) => !c.isEvaluable)
  const coverageId = selectedCoverageId ?? evaluable[0]?.claimCoverageId
  const coverage = evaluable.find((c) => c.claimCoverageId === coverageId)
  const current = evaluation.evaluations.find((e) => e.claimCoverageId === coverageId) ?? null
  const versions = evaluation.versions.filter((v) => v.claimCoverageId === coverageId)

  const isDraft = !current || current.status === EVALUATION_STATUS.DRAFT
  const isFinalized = current?.status === EVALUATION_STATUS.FINALIZED
  const isStale = current?.status === EVALUATION_STATUS.STALE
  const underReview = claim.status === CLAIM_STATUS.UNDER_REVIEW
  const editable = isDraft && underReview && claim.verificationCompletedAt != null && coverage != null

  const repairEstimates = documents.filter((d) => d.documentType === CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE)
  const latestEstimate = repairEstimates[repairEstimates.length - 1]
  const lines = viewing ? viewing.lines : current?.lines ?? []
  const vehicleClass = VEHICLE_CLASS_LABELS[evaluation.vehicleClass]
  const benchmarkFor = (category) =>
    category === '' ? null : evaluation.benchmarks.find((b) => b.repairCategory === Number(category))?.amount

  function call(path, method, body, refreshClaim) {
    setBusy(true)
    setActionError(null)
    return apiFetch(`/claims/${claim.id}/evaluation${path}`, {
      method,
      body: body ? JSON.stringify(body) : undefined,
    })
      .then((result) => {
        setEvaluation(result)
        if (refreshClaim) reload()
        return result
      })
      .finally(() => setBusy(false))
  }

  function openAdd() {
    setViewing(null)
    setEditor({ lineId: null, form: emptyForm(latestEstimate?.id), error: null })
  }

  function openEdit(line) {
    setEditor({ lineId: line.id, form: toForm(line), error: null })
  }

  function updateForm(field, value) {
    setEditor((prev) => ({ ...prev, form: { ...prev.form, [field]: value } }))
  }

  function saveLine() {
    const request = toRequest(editor.form, coverageId)
    const saved = editor.lineId == null ? call('/lines', 'POST', request) : call(`/lines/${editor.lineId}`, 'PUT', request)
    saved.then(() => setEditor(null)).catch((err) => setEditor((prev) => ({ ...prev, error: err.message })))
  }

  function removeLine() {
    call(`/lines/${editor.lineId}`, 'DELETE')
      .then(() => setEditor(null))
      .catch((err) => setEditor((prev) => ({ ...prev, error: err.message })))
  }

  function finalize() {
    call('/finalize', 'POST', { evaluationNote: note.trim() || null }, true)
      .then(() => setNote(''))
      .catch((err) => setActionError(err.message))
  }

  function markStale() {
    call('/mark-stale', 'POST', { reason: staleReason.trim() || null }, true)
      .then(() => {
        setStaleReason('')
        setStaleOpen(false)
      })
      .catch((err) => setActionError(err.message))
  }

  // Confirmed AI readings whose lines have not been added yet (the estimate check on Verification).
  const readyAnalyses = analyses.filter(
    (a) => a.reviewOutcome === ANALYSIS_REVIEW_OUTCOME.CONFIRMED && !a.appliedToEvaluationAt && a.extraction?.lines.length > 0
  )

  function addAnalyzedLines(analysis) {
    setBusy(true)
    setActionError(null)
    apiFetch(`/documentanalyses/${analysis.id}/apply-to-evaluation`, {
      method: 'POST',
      body: JSON.stringify({ claimCoverageId: coverageId }),
    })
      .then((result) => {
        setEvaluation(result)
        return apiFetch(`/claims/${claim.id}/document-analyses`).then(setAnalyses)
      })
      .then(reload)
      .catch((err) => setActionError(err.message))
      .finally(() => setBusy(false))
  }

  function acceptSuggested() {
    call('/lines/accept-suggested', 'POST').catch((err) => setActionError(err.message))
  }

  // One line at its suggested amount (lower of estimate and benchmark); no reason needed.
  function acceptLine(line) {
    const request = toRequest({ ...toForm(line), status: EVALUATION_LINE_STATUS.SUPPORTED, supported: '' }, coverageId)
    call(`/lines/${line.id}`, 'PUT', request).catch((err) => setActionError(err.message))
  }

  function revise() {
    call('/revise', 'POST', null, true).catch((err) => setActionError(err.message))
  }

  function viewVersion(versionId) {
    setEditor(null)
    apiFetch(`/claims/${claim.id}/evaluation/versions/${versionId}`)
      .then(setViewing)
      .catch((err) => setActionError(err.message))
  }

  if (evaluable.length === 0) {
    return (
      <div className="ev-notice ev-notice-info">
        <div>
          <b>No repair evaluation for this claim.</b> The repair evaluation covers Collision and Comprehensive only.
          {notEvaluable.length > 0 &&
            ` ${notEvaluable.map((c) => COVERAGE_TYPE_LABELS[c.coverageType]).join(', ')} is recorded, not evaluated here.`}
        </div>
      </div>
    )
  }

  const supported = current?.supportedLossAmount ?? 0
  const valueShare = evaluation.vehicleValue > 0 ? Math.round((supported / evaluation.vehicleValue) * 100) : 0
  const overrides = (current?.lines ?? []).filter((l) => l.isOverride && l.status === EVALUATION_LINE_STATUS.SUPPORTED).length
  const newEvidence = isFinalized ? evaluation.newEvidenceSinceFinalized : []
  const openLines = (current?.lines ?? []).filter((l) => l.status === EVALUATION_LINE_STATUS.NEEDS_REVIEW)
  const acceptable = openLines.filter((l) => l.systemSuggestedAmount != null)

  const staleForm = (
    <div className="ev-row">
      <label className="ev-field" style={{ flex: '1 1 260px' }}>
        <textarea
          id="ev-stale-reason"
          rows={2}
          aria-label="Why is the evaluation out of date?"
          placeholder="Why is the evaluation out of date? (required)"
          value={staleReason}
          onChange={(e) => setStaleReason(e.target.value)}
        />
      </label>
      <button type="button" className="cs-btn" onClick={markStale} disabled={busy || !underReview}>
        Mark out of date
      </button>
    </div>
  )

  const form = editor?.form
  const formBenchmark = form ? benchmarkFor(form.category) : null
  // Display only: the server computes the real suggestion when the line is saved.
  const formEstimate = form && form.estimate !== '' ? Number(form.estimate) : 0
  const showSupported =
    form && (form.status === EVALUATION_LINE_STATUS.SUPPORTED || form.status === EVALUATION_LINE_STATUS.REDUCED)
  const reasonRequired =
    form && (form.status === EVALUATION_LINE_STATUS.REDUCED || form.status === EVALUATION_LINE_STATUS.UNSUPPORTED)

  return (
    <div className="cs-with-rail">
      <div className="ev-main">
        {evaluable.length > 1 && (
          <div className="ev-seg" role="group" aria-label="Coverage">
            {evaluable.map((c) => (
              <button
                key={c.claimCoverageId}
                type="button"
                aria-pressed={c.claimCoverageId === coverageId}
                onClick={() => {
                  setSelectedCoverageId(c.claimCoverageId)
                  setEditor(null)
                  setViewing(null)
                }}
              >
                {COVERAGE_TYPE_LABELS[c.coverageType]}
              </button>
            ))}
          </div>
        )}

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

        {editable &&
          !viewing &&
          readyAnalyses.map((analysis) => (
            <div className="cs-panel" key={analysis.id}>
              <div className="cs-panel-section">
                <p className="cs-label">
                  <span>
                    ✦ Repair lines found in {analysis.fileName} ({analysis.extraction.lines.length})
                  </span>
                  <span className="cs-badge cs-badge-green">Estimate confirmed</span>
                </p>
                <div className="cs-table-wrap">
                  <table className="cs-table">
                    <thead>
                      <tr>
                        <th>Description</th>
                        <th>Suggested category</th>
                        <th className="cs-num">Amount</th>
                      </tr>
                    </thead>
                    <tbody>
                      {analysis.extraction.lines.map((l, i) => (
                        <tr key={i}>
                          <td>{l.description}</td>
                          <td>{l.category == null ? 'Other · no benchmark' : REPAIR_CATEGORY_LABELS[typeof l.category === 'number' ? l.category : CATEGORY_INDEX[l.category]]}</td>
                          <td className="cs-num">{formatCurrency(l.amount)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <div className="cs-row" style={{ marginTop: 10 }}>
                  <button type="button" className="cs-btn" onClick={() => addAnalyzedLines(analysis)} disabled={busy}>
                    Add {analysis.extraction.lines.length} lines to the evaluation
                  </button>
                  <span className="cs-hint" style={{ margin: 0 }}>They arrive as Needs review. Fix anything misread with Edit.</span>
                </div>
              </div>
            </div>
          ))}

        {newEvidence.length > 0 && (
          <div className="ev-notice ev-notice-warn">
            <div>
              <b>New evidence since this evaluation was finalized:</b>{' '}
              {newEvidence.map((d) => `${d.fileName} (${shortDate(d.uploadedAt)})`).join(', ')}. The finalized
              evaluation stays in use until you decide it is out of date.
            </div>
            {staleForm}
          </div>
        )}

        {isStale && (
          <div className="ev-notice ev-notice-bad">
            <div>
              <b>Evaluation out of date:</b> “{current.staleReason}” It can't be used for the decision. Start a revision
              to copy these lines into version {current.version + 1} and update them.
            </div>
            <div className="ev-row">
              <button type="button" className="cs-btn" onClick={revise} disabled={busy || !underReview}>
                Start revision (version {current.version + 1})
              </button>
            </div>
          </div>
        )}

        {current?.isPotentialTotalLoss && !viewing && (
          <div className="ev-notice ev-notice-bad">
            <div>
              <b>Potential Total Loss — Additional Evaluation Required.</b> Supported repair is {formatCurrency(supported)},{' '}
              {valueShare}% of the {formatCurrency(evaluation.vehicleValue)} vehicle value. This evaluation can't be
              finalized. You can still request information or deny.
            </div>
          </div>
        )}

        {viewing && (
          <div className="ev-notice ev-notice-info">
            <div className="ev-row">
              <span>
                <b>Viewing version {viewing.version}</b> ({EVALUATION_STATUS_LABELS[viewing.status]}), read-only.
              </span>
              <button type="button" className="ev-link" onClick={() => setViewing(null)}>
                Back to the current version
              </button>
            </div>
          </div>
        )}

        <div>
          <p className="ev-label">
            <span>
              Repair lines{latestEstimate ? ` · from ${latestEstimate.fileName}` : ''}
            </span>
            {editable && !viewing && (
              <button type="button" className="cs-btn" onClick={openAdd} disabled={busy}>
                + Add line
              </button>
            )}
          </p>
          <div className="ev-table-wrap">
            <table className="ev-table">
              <thead>
                <tr>
                  <th>Repair item</th>
                  <th className="ev-num">Estimate</th>
                  <th>Benchmark check</th>
                  <th>Status</th>
                  <th className="ev-num">Supported</th>
                  <th aria-label="Actions" />
                </tr>
              </thead>
              <tbody>
                {lines.length === 0 && (
                  <tr>
                    <td colSpan={6} className="ev-muted">
                      No repair lines yet. {editable ? 'Add each item from the repair estimate.' : ''}
                    </td>
                  </tr>
                )}
                {lines.map((line) => (
                  <tr key={line.id} className={editor?.lineId === line.id ? 'ev-editing' : undefined}>
                    <td>
                      <b>{line.description}</b>
                      {line.sourceDocumentAnalysisId != null && <span className="cs-tag cs-tag-ai">✦ AI</span>}
                      <span className="ev-second">
                        {line.repairCategory == null ? 'Other · no benchmark' : REPAIR_CATEGORY_LABELS[line.repairCategory]}
                        {(line.reason || line.overrideReason) && ` · ${line.reason || line.overrideReason}`}
                      </span>
                    </td>
                    <td className="ev-num">{formatCurrency(line.estimatedAmount)}</td>
                    <td><BenchmarkCheck line={line} /></td>
                    <td>
                      <span className={`ev-pill ${LINE_PILL[line.status]}`}>{EVALUATION_LINE_STATUS_LABELS[line.status]}</span>
                      {line.isOverride && line.status === EVALUATION_LINE_STATUS.SUPPORTED && (
                        <span className="ev-override">Override</span>
                      )}
                    </td>
                    <td className="ev-num">{line.supportedAmount == null ? '—' : formatCurrency(line.supportedAmount)}</td>
                    <td className="ev-num">
                      {editable && !viewing && (
                        <span className="cs-row" style={{ justifyContent: 'flex-end', gap: 12 }}>
                          {line.status === EVALUATION_LINE_STATUS.NEEDS_REVIEW && line.systemSuggestedAmount != null && (
                            <button type="button" className="ev-link" onClick={() => acceptLine(line)} disabled={busy}>
                              Accept
                            </button>
                          )}
                          <button type="button" className="ev-link" onClick={() => openEdit(line)} disabled={busy}>
                            {editor?.lineId === line.id ? 'Editing' : 'Edit'}
                          </button>
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
              {lines.length > 0 && (
                <tfoot>
                  <tr>
                    <td>Total</td>
                    <td className="ev-num">{formatCurrency(lines.reduce((sum, l) => sum + l.estimatedAmount, 0))}</td>
                    <td />
                    <td />
                    <td className="ev-num">{formatCurrency(lines.reduce((sum, l) => sum + (l.supportedAmount ?? 0), 0))}</td>
                    <td />
                  </tr>
                </tfoot>
              )}
            </table>
          </div>
          {editable && !viewing && openLines.length > 0 && (
            <div className="cs-notice cs-notice-warn" style={{ marginTop: 8 }}>
              <div>
                <b>
                  {openLines.length} line{openLines.length === 1 ? '' : 's'} still need{openLines.length === 1 ? 's' : ''} your decision.
                </b>{' '}
                {openLines.length > acceptable.length &&
                  'Lines without a benchmark need your own decision: open Edit to support them with a reason, or mark them Unsupported.'}
              </div>
              {acceptable.length > 0 && (
                <div className="cs-row">
                  <button type="button" className="cs-btn" onClick={acceptSuggested} disabled={busy}>
                    Accept suggested amounts for {acceptable.length} line{acceptable.length === 1 ? '' : 's'}
                  </button>
                  <span className="cs-hint" style={{ margin: 0 }}>Lower of estimate and benchmark. Logged as your decision.</span>
                </div>
              )}
            </div>
          )}
          <p className="ev-hint">
            ClaimSphere checks each line against the company benchmark for a {vehicleClass} vehicle and suggests the lower
            amount. A line capped at the benchmark still counts as supported. Supporting a different amount marks the
            line <span className="ev-override" style={{ marginLeft: 0 }}>Override</span> and needs a reason.
          </p>
        </div>

        {editor && (
          <div className="cs-panel">
            <div className="cs-panel-section ev-form">
              <p className="ev-label">{editor.lineId == null ? 'Add line' : `Edit line · ${form.description}`}</p>
              <div className="ev-form-grid">
                <label className="ev-field">
                  Repair item
                  <input id="ev-description" value={form.description} onChange={(e) => updateForm('description', e.target.value)} />
                </label>
                <label className="ev-field">
                  Category
                  <select id="ev-category" value={form.category} onChange={(e) => updateForm('category', e.target.value)}>
                    {REPAIR_CATEGORY_LABELS.map((label, index) => (
                      <option key={label} value={index}>{label}</option>
                    ))}
                    <option value="">Other (no benchmark)</option>
                  </select>
                </label>
                <label className="ev-field">
                  Estimate
                  <input
                    id="ev-estimate"
                    type="number"
                    min="0"
                    step="0.01"
                    value={form.estimate}
                    onChange={(e) => updateForm('estimate', e.target.value)}
                  />
                </label>
              </div>
              <p className="ev-hint">
                {formBenchmark == null ? (
                  'No company benchmark for this item. Supporting any amount needs an override reason.'
                ) : (
                  <>
                    Company benchmark for {vehicleClass} {REPAIR_CATEGORY_LABELS[Number(form.category)].toLowerCase()}:{' '}
                    {formatCurrency(formBenchmark)}.{' '}
                    {formEstimate > formBenchmark ? (
                      <>
                        <b>Suggested supported amount: {formatCurrency(formBenchmark)}</b> (capped at the benchmark). Choose
                        Supported and leave the amount blank to accept it; use Reduced only to support less.
                      </>
                    ) : formEstimate > 0 ? (
                      <>
                        <b>Suggested supported amount: {formatCurrency(formEstimate)}</b> (within the benchmark).
                      </>
                    ) : (
                      'Enter the estimate to see the suggested amount.'
                    )}
                  </>
                )}
              </p>
              <div className="ev-field">
                Decision
                <div className="ev-seg" role="group" aria-label="Line status">
                  {[
                    EVALUATION_LINE_STATUS.SUPPORTED,
                    EVALUATION_LINE_STATUS.REDUCED,
                    EVALUATION_LINE_STATUS.UNSUPPORTED,
                    EVALUATION_LINE_STATUS.NEEDS_REVIEW,
                  ].map((status) => (
                    <button key={status} type="button" aria-pressed={form.status === status} onClick={() => updateForm('status', status)}>
                      {EVALUATION_LINE_STATUS_LABELS[status]}
                    </button>
                  ))}
                </div>
              </div>
              <div className="ev-form-grid">
                {showSupported && (
                  <label className="ev-field">
                    Supported amount
                    <input
                      id="ev-supported"
                      type="number"
                      min="0"
                      step="0.01"
                      placeholder={form.status === EVALUATION_LINE_STATUS.SUPPORTED ? 'Blank = suggested amount' : 'Reduced amount'}
                      value={form.supported}
                      onChange={(e) => updateForm('supported', e.target.value)}
                    />
                  </label>
                )}
                {form.status === EVALUATION_LINE_STATUS.SUPPORTED ? (
                  <label className="ev-field ev-field-wide">
                    <span>
                      Override reason{' '}
                      <span className="ev-required">required if the amount differs from the suggestion or there is no benchmark</span>
                    </span>
                    <textarea id="ev-override" value={form.overrideReason} onChange={(e) => updateForm('overrideReason', e.target.value)} />
                  </label>
                ) : (
                  <label className="ev-field ev-field-wide">
                    <span>
                      {form.status === EVALUATION_LINE_STATUS.NEEDS_REVIEW ? 'What is still unresolved?' : 'Reason'}{' '}
                      {reasonRequired && <span className="ev-required">required</span>}
                    </span>
                    <textarea id="ev-reason" value={form.reason} onChange={(e) => updateForm('reason', e.target.value)} />
                  </label>
                )}
                {repairEstimates.length > 0 && (
                  <label className="ev-field">
                    Source document
                    <select id="ev-source" value={form.sourceDocumentId} onChange={(e) => updateForm('sourceDocumentId', e.target.value)}>
                      <option value="">Not specified</option>
                      {repairEstimates.map((d) => (
                        <option key={d.id} value={d.id}>{d.fileName}</option>
                      ))}
                    </select>
                  </label>
                )}
              </div>
              {editor.error && <p className="error-text">{editor.error}</p>}
              <div className="ev-row">
                <button type="button" className="cs-btn" onClick={saveLine} disabled={busy}>Save line</button>
                <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setEditor(null)} disabled={busy}>Cancel</button>
                {editor.lineId != null && (
                  <button type="button" className="ev-link" onClick={removeLine} disabled={busy}>Remove line</button>
                )}
              </div>
            </div>
          </div>
        )}
      </div>

      <aside className="cs-rail cs-panel">
        <div className="cs-panel-section">
          {/* The coverage name is in the page header; it is repeated only to tell several apart. */}
          <p className="ev-label">Financial summary{evaluable.length > 1 ? ` · ${COVERAGE_TYPE_LABELS[coverage.coverageType]}` : ''}</p>
          <div className="ev-money">
            <div><span>Repair estimate total</span><b>{formatCurrency(current?.estimateTotal ?? 0)}</b></div>
            <div><span>Supported loss</span><b>{formatCurrency(supported)}</b></div>
            <div><span>Deductible</span><b>− {formatCurrency(coverage.deductible)}</b></div>
            <div><span>Coverage limit</span><b>{formatCurrency(coverage.limit)}</b></div>
            <div className="ev-total"><span>Calculated payable</span><span>{formatCurrency(current?.payableAmount ?? 0)}</span></div>
          </div>
          {current && current.lines.length > 0 && (
            <p className="ev-hint" style={{ marginTop: 10 }}>
              {current.linesOverBenchmark > 0 ? (
                <span className="ev-check ev-check-over">
                  ⚠ {current.linesOverBenchmark} of {current.lines.length} lines over benchmark ·{' '}
                  {formatCurrency(current.cappedByBenchmark)} capped
                </span>
              ) : (
                <span className="ev-check ev-check-within">✓ No line over its benchmark</span>
              )}
            </p>
          )}
          <p className={current?.isPotentialTotalLoss ? 'ev-line-bad' : 'ev-line-ok'}>
            {current?.isPotentialTotalLoss ? '✕' : '✓'} Total loss check: {valueShare}% of the{' '}
            {formatCurrency(evaluation.vehicleValue)} vehicle value
          </p>
          <p className="ev-hint">Overrides: {overrides === 0 ? 'none' : `${overrides} (reasons recorded)`}</p>

          {isDraft && editable && (
            <>
              <label className="ev-field" style={{ marginTop: 12 }}>
                Evaluation note (internal, optional)
                <textarea id="ev-note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
              </label>
              <button type="button" className="cs-btn cs-btn-full" onClick={finalize} disabled={busy || !evaluation.canFinalize}>
                Finalize evaluation
              </button>
              {evaluation.finalizeBlockers.length > 0 && (
                <ul className="ev-blockers">
                  {evaluation.finalizeBlockers.map((b) => <li key={b}>{b}</li>)}
                </ul>
              )}
            </>
          )}
          {isFinalized && (
            <>
              <p className="ev-line-ok">✓ Lines are locked.</p>
              <button type="button" className="cs-btn cs-btn-full" onClick={onContinue}>Continue to Decision</button>
              {newEvidence.length === 0 && underReview && (
                <>
                  <button type="button" className="ev-link" style={{ marginTop: 10 }} onClick={() => setStaleOpen((open) => !open)}>
                    Mark out of date…
                  </button>
                  {staleOpen && <div style={{ marginTop: 8 }}>{staleForm}</div>}
                </>
              )}
            </>
          )}
          {isStale && <p className="ev-line-bad">Out of date. Start a revision to continue.</p>}
          {actionError && <p className="error-text">{actionError}</p>}
        </div>

        <div className="cs-panel-section">
          <p className="ev-label">Versions</p>
          {versions.length === 0 ? (
            <p className="ev-hint">Version 1 starts when you add the first line.</p>
          ) : (
            <ul className="ev-feed">
              {versions.map((v) => {
                const isCurrent = v.id === current?.id
                const detail =
                  v.status === EVALUATION_STATUS.FINALIZED ? `Finalized ${shortDate(v.finalizedAt)}`
                  : v.status === EVALUATION_STATUS.STALE ? `Out of date since ${shortDate(v.staleAt)}`
                  : v.status === EVALUATION_STATUS.SUPERSEDED ? `Supported ${formatCurrency(v.supportedLossAmount)} · out of date ${shortDate(v.staleAt)}`
                  : `Started ${shortDate(v.createdAt)}`
                return (
                  <li key={v.id}>
                    <b>Version {v.version}</b>{' '}
                    <span className={`ev-pill ${VERSION_PILL[v.status]}`}>{EVALUATION_STATUS_LABELS[v.status]}</span>
                    <small>
                      {detail}
                      {!isCurrent && (
                        <>
                          {' · '}
                          <button type="button" className="ev-link" onClick={() => viewVersion(v.id)}>View</button>
                        </>
                      )}
                    </small>
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      </aside>
    </div>
  )
}
