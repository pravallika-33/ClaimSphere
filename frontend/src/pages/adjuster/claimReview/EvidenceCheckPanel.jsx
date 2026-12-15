import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { CLAIM_STATUS, EVIDENCE_MARK, EVIDENCE_OUTCOME, EVIDENCE_OUTCOME_LABELS, EVIDENCE_STATUS } from '../../../api/enums'
import { formatEventDate } from '../../../utils/formatDate'
import './evidenceCheck.css'

const SOURCES = ['Customer’s story', 'Police report', 'Repair estimate', 'Photos', 'Weather records']
const MARK_LABELS = {
  [EVIDENCE_MARK.FITS]: 'fits the story',
  [EVIDENCE_MARK.DOES_NOT_FIT]: 'doesn’t fit',
  [EVIDENCE_MARK.NOT_STATED]: 'not stated',
}
// The adjuster's outcomes, with what each one means.
const OUTCOMES = [
  [EVIDENCE_OUTCOME.HONEST_MISTAKE, 'Typo, wrong box ticked, phone clock off'],
  [EVIDENCE_OUTCOME.EXPLAINED_BY_CUSTOMER, 'A believable answer or a fixed document'],
  [EVIDENCE_OUTCOME.NOT_RESOLVED, 'The explanation doesn’t hold up. Counts as a risk signal later.'],
]
const AUTOMATIC = [EVIDENCE_OUTCOME.FIXED_BY_NEW_DOCUMENT, EVIDENCE_OUTCOME.CLAIM_CORRECTED]
const MIN_NOTE = 10

// The evidence check (B1): ClaimSphere's own rules compare the customer's story with the police
// report, the estimate, the photos and the weather records. Findings are information only; the
// adjuster resolves each with an outcome, asks the customer, or corrects the incident type. A new
// document that fixes a finding closes it on its own; likely typos are listed as minor.
export default function EvidenceCheckPanel({ claim, evidence, documents, onChanged, onViewDocument, onAskCustomer, onCorrectType }) {
  const [resolvingKey, setResolvingKey] = useState(null)
  const [outcome, setOutcome] = useState(null)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)
  const [showGrid, setShowGrid] = useState(false)

  const canResolve = claim.status === CLAIM_STATUS.UNDER_REVIEW || claim.status === CLAIM_STATUS.MORE_INFO_REQUIRED
  const canRead = claim.status === CLAIM_STATUS.NEW || claim.status === CLAIM_STATUS.UNDER_REVIEW
  const major = evidence.findings.filter((f) => !f.minor)
  const minor = evidence.findings.filter((f) => f.minor)
  const open = major.filter((f) => f.current && !f.resolution)
  const unread = documents.filter((d) => evidence.unreadDocumentIds.includes(d.id))
  const fileName = (id) => documents.find((d) => d.id === id)?.fileName

  async function run(request) {
    setBusy(true)
    setError(null)
    try {
      onChanged(await request())
      return true
    } catch (err) {
      setError(err.message)
      return false
    } finally {
      setBusy(false)
    }
  }

  function startResolving(finding) {
    setResolvingKey(finding.key)
    setOutcome(finding.suggestedOutcome ?? null)
    setNote('')
  }

  async function resolve(key) {
    const saved = await run(() =>
      apiFetch(`/claims/${claim.id}/evidence-check/${encodeURIComponent(key)}/resolve`, {
        method: 'POST',
        body: JSON.stringify({ outcome, note: note.trim() || null }),
      }),
    )
    if (saved) setResolvingKey(null)
  }

  function reopen(key) {
    run(() => apiFetch(`/claims/${claim.id}/evidence-check/${encodeURIComponent(key)}/resolve`, { method: 'DELETE' }))
  }

  // Reads the documents nothing has read yet with ClaimSphere's rules (no AI), one at a time.
  function readUnread() {
    run(async () => {
      for (const doc of unread) {
        await apiFetch(`/claimdocuments/${doc.id}/reviews?kind=0`, { method: 'POST' })
      }
      return apiFetch(`/claims/${claim.id}/evidence-check`)
    })
  }

  function noteRequired(finding) {
    return outcome === EVIDENCE_OUTCOME.NOT_RESOLVED || (outcome === EVIDENCE_OUTCOME.HONEST_MISTAKE && finding.moneyAtStake)
  }

  function renderResolution(f) {
    const r = f.resolution
    if (AUTOMATIC.includes(r.outcome)) {
      return (
        <div className="evc-auto">
          ↻{' '}
          {r.outcome === EVIDENCE_OUTCOME.CLAIM_CORRECTED
            ? `Closed when ${r.byName ?? 'the adjuster'} corrected the incident type · ${formatEventDate(r.at)}`
            : `Closed automatically · ${formatEventDate(r.at)}: the documents no longer disagree.`}
          <span className="evc-outcome evc-outcome-ok">{EVIDENCE_OUTCOME_LABELS[r.outcome]}</span>
          {r.note && r.outcome === EVIDENCE_OUTCOME.CLAIM_CORRECTED && <span className="evc-note"> {r.note}</span>}
        </div>
      )
    }
    return (
      <div className="evc-explained">
        ✓ {r.byName ?? 'Adjuster'} · {formatEventDate(r.at)}
        <span className={`evc-outcome ${r.outcome === EVIDENCE_OUTCOME.NOT_RESOLVED ? 'evc-outcome-bad' : 'evc-outcome-ok'}`}>
          {EVIDENCE_OUTCOME_LABELS[r.outcome]}
        </span>
        {r.note && <span className="evc-note"> {r.note}</span>}{' '}
        {canResolve && (
          <button type="button" className="cs-link" disabled={busy} onClick={() => reopen(f.key)}>
            Undo
          </button>
        )}
      </div>
    )
  }

  function renderResolveForm(f) {
    const needsNote = noteRequired(f)
    const ready = outcome != null && (!needsNote || note.trim().length >= MIN_NOTE)
    return (
      <div className="evc-explain">
        <span className="cs-hint">
          <b>How was it resolved?</b>
          {f.suggestedOutcome != null && ' ClaimSphere’s suggestion is selected; change it if it’s wrong.'}
        </span>
        <div className="evc-options" role="radiogroup" aria-label="Outcome">
          {OUTCOMES.map(([value, help]) => (
            <button
              key={value}
              type="button"
              role="radio"
              aria-checked={outcome === value}
              className={`evc-option${value === EVIDENCE_OUTCOME.NOT_RESOLVED ? ' evc-option-bad' : ''}`}
              onClick={() => setOutcome(value)}
            >
              <b>
                {EVIDENCE_OUTCOME_LABELS[value]}
                {f.suggestedOutcome === value && <span className="evc-suggested">Suggested</span>}
              </b>
              {help}
            </button>
          ))}
        </div>
        <label htmlFor={`resolve-${f.key}`} className="cs-hint">
          {needsNote ? (
            <>
              <b>{outcome === EVIDENCE_OUTCOME.NOT_RESOLVED ? 'What doesn’t hold up?' : 'Money is at stake: why is it an honest mistake?'}</b> Required, at
              least {MIN_NOTE} characters.
            </>
          ) : (
            'Note (optional)'
          )}
        </label>
        <textarea
          id={`resolve-${f.key}`}
          className="cs-textarea"
          value={note}
          onChange={(e) => setNote(e.target.value)}
          placeholder={
            outcome === EVIDENCE_OUTCOME.NOT_RESOLVED
              ? 'e.g. The customer says the photo is from the accident, but it shows a different parking lot.'
              : 'e.g. The shop confirmed the date was a typo.'
          }
        />
        <div className="cs-row">
          <button type="button" className="cs-btn" disabled={busy || !ready} onClick={() => resolve(f.key)}>
            Save
          </button>
          <button type="button" className="cs-link" onClick={() => setResolvingKey(null)}>
            Cancel
          </button>
        </div>
      </div>
    )
  }

  function renderFinding(f) {
    const closed = !f.current || f.resolution
    return (
      <div key={f.key} className={`evc-finding${closed ? ' evc-done' : ''}${f.minor ? ' evc-minor' : ''}`}>
        <span className="evc-icon" aria-hidden="true">
          {closed ? '✓' : f.minor ? 'i' : '!'}
        </span>
        <div>
          <div className="evc-title">
            {f.title}
            {f.moneyAtStake && !closed && <span className="evc-stake">Money at stake</span>}
          </div>
          {f.reason && <div className="evc-reason">{f.reason}</div>}
          {f.sources.length > 0 && <div className="evc-sources">From: {f.sources.join(' · ')}</div>}
          {f.moneyAtStake && !closed && <div className="evc-stake-box">{f.moneyAtStake}</div>}
          {f.request && (
            <div className="evc-answer">
              <small>
                You asked the customer on {formatEventDate(f.request.sentAt)}
                {f.request.answeredAt ? ` · answered ${formatEventDate(f.request.answeredAt)}` : ' · no answer yet'}
              </small>
              {f.request.files.length > 0 && <>Sent: {f.request.files.join(', ')}</>}
            </div>
          )}

          {f.resolution
            ? renderResolution(f)
            : f.minor || !f.current
              ? null
              : resolvingKey === f.key
                ? renderResolveForm(f)
                : (
                  <div className="evc-actions">
                    {f.documentIds.slice(0, 2).map((id) =>
                      fileName(id) ? (
                        <button key={id} type="button" className="cs-link" onClick={() => onViewDocument(id)}>
                          Open {fileName(id)}
                        </button>
                      ) : null,
                    )}
                    {canResolve ? (
                      <>
                        {f.key === 'happened' && (
                          <button type="button" className="cs-link" onClick={onCorrectType}>
                            Correct the incident type
                          </button>
                        )}
                        <button type="button" className="cs-link" onClick={() => startResolving(f)}>
                          Mark explained
                        </button>
                        {claim.status === CLAIM_STATUS.UNDER_REVIEW && !f.request && (
                          <button type="button" className="cs-link" onClick={() => onAskCustomer(f)}>
                            Request information
                          </button>
                        )}
                      </>
                    ) : (
                      <span className="cs-hint">Start review to resolve it.</span>
                    )}
                  </div>
                )}
        </div>
      </div>
    )
  }

  return (
    <section className="cs-panel" aria-labelledby="evidence-heading">
      <div className="cs-panel-section">
        <p className="cs-label" id="evidence-heading">
          <span>Evidence check</span>
          <span className="cs-label-meta">ClaimSphere’s own rules · updated with every new document</span>
        </p>

        <Verdict evidence={evidence} openCount={open.length} />

        {unread.length > 0 && (
          <div className="cs-notice cs-notice-info evc-unread">
            <div>
              {unread.length === 1 ? `${unread[0].fileName} hasn’t` : `${unread.length} documents haven’t`} been read yet, so the check
              can’t use {unread.length === 1 ? 'it' : 'them'}.{' '}
              {canRead ? 'ClaimSphere’s rules can read them now (no AI).' : 'Their ClaimSphere review can only run on a New or Under review claim.'}
            </div>
            {canRead && (
              <button type="button" className="cs-btn cs-btn-ghost" disabled={busy} onClick={readUnread}>
                {busy ? 'Reading…' : `Read ${unread.length === 1 ? 'it' : 'them'} now`}
              </button>
            )}
          </div>
        )}

        {major.map(renderFinding)}

        {minor.length > 0 && (
          <details className="evc-minor-group">
            <summary>
              {minor.length} minor difference{minor.length === 1 ? '' : 's'}: likely typos, nothing to do
            </summary>
            {minor.map(renderFinding)}
            <p className="cs-hint">Minor differences don’t count as “to look at” and won’t stop automatic approval later.</p>
          </details>
        )}

        <button type="button" className="cs-link evc-toggle" aria-expanded={showGrid} onClick={() => setShowGrid((v) => !v)}>
          {showGrid ? 'Hide' : 'Show'} what each source says
        </button>
        {showGrid && (
          <>
            <div className="cs-table-wrap">
              <table className="cs-table evc-grid">
                <thead>
                  <tr>
                    <th aria-label="Topic" />
                    {SOURCES.map((s) => (
                      <th key={s}>{s}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {evidence.topics.map((topic) => (
                    <tr key={topic.name}>
                      <td className="evc-topic">{topic.name}</td>
                      {topic.cells.map((cell, i) => (
                        <td key={SOURCES[i]} className={cell.mark === EVIDENCE_MARK.NOT_STATED ? 'evc-none' : undefined}>
                          <span className="evc-cell">
                            <span className={`evc-mark evc-mark-${cell.mark}`} aria-label={MARK_LABELS[cell.mark]} role="img" />
                            <span>{cell.value ?? 'Not stated'}</span>
                          </span>
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="evc-legend">
              <span>
                <i className={`evc-mark evc-mark-${EVIDENCE_MARK.FITS}`} />
                Fits the story
              </span>
              <span>
                <i className={`evc-mark evc-mark-${EVIDENCE_MARK.DOES_NOT_FIT}`} />
                Doesn’t fit
              </span>
              <span>
                <i className={`evc-mark evc-mark-${EVIDENCE_MARK.NOT_STATED}`} />
                Not stated
              </span>
              <span>
                {evidence.weatherPlace
                  ? `Weather records near ${evidence.weatherPlace} (public weather history).`
                  : 'Weather records are looked up when someone says weather or the photos show hail.'}
              </span>
            </div>
          </>
        )}

        {error && <p className="error-text">{error}</p>}
        <p className="cs-hint">These are checks, not conclusions. They never deny or hold up a claim; you decide what they mean.</p>
      </div>
    </section>
  )
}

function Verdict({ evidence, openCount }) {
  if (evidence.status === EVIDENCE_STATUS.NOT_ENOUGH) {
    return (
      <>
        <div className="evc-verdict">
          <span className="cs-badge cs-badge-grey">Not enough to compare yet</span>
        </div>
        {evidence.note && <p className="cs-hint">{evidence.note}</p>}
      </>
    )
  }
  if (evidence.status === EVIDENCE_STATUS.CONSISTENT) {
    return (
      <>
        <div className="evc-verdict">
          <span className="cs-badge cs-badge-green">Consistent</span>
          <b>The story holds together</b>
        </div>
        <p className="cs-hint">The customer’s story and the documents agree on what happened, when, where, to which car and which part of it.</p>
      </>
    )
  }
  return (
    <div className="evc-verdict">
      <span className={`cs-badge ${openCount ? 'cs-badge-amber' : 'cs-badge-green'}`}>{openCount ? `${openCount} to look at` : 'All resolved'}</span>
      <b>{openCount ? 'Some evidence doesn’t fit the story' : 'Everything that didn’t fit has been resolved'}</b>
    </div>
  )
}
