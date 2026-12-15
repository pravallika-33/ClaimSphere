import { useState } from 'react'
import { CLAIM_STATUS, CLAIM_STATUS_LABELS, RISK_GROUP_LABELS, RISK_STRENGTH } from '../../../api/enums'
import './riskSignals.css'

const STRENGTH = {
  [RISK_STRENGTH.HIGH]: ['rs-high', 'High'],
  [RISK_STRENGTH.MEDIUM]: ['rs-medium', 'Medium'],
  [RISK_STRENGTH.LOW]: ['rs-low', 'Low'],
}

// Risk signals (B2): explainable reasons to look closer, from ClaimSphere's own rules across all
// claims. High ones need a look and come with a next step; Medium ones are worth knowing; Low
// ones are folded away as context. Nothing here decides the claim.
// A signal's evidence: what each algorithm found, with bars for how far out of line (anomaly) or how
// strongly a factor pushed the learned score.
function Details({ details }) {
  return (
    <ul className="rs-details">
      {details.map((d) => (
        <li key={d.label + d.text}>
          <span className="rs-detail-label">{d.label}</span>
          {d.bar != null && (
            <span className="rs-bar" aria-hidden="true">
              <span className={d.lowers ? 'rs-bar-low' : d.bar >= 0.9 ? 'rs-bar-hot' : ''} style={{ width: `${Math.round(d.bar * 100)}%` }} />
            </span>
          )}
          <span className="rs-detail-text">{d.text}</span>
        </li>
      ))}
    </ul>
  )
}

export default function RiskSignalsPanel({ claim, risk, documents, onViewDocument, onAskCustomer }) {
  const [open, setOpen] = useState({})
  if (!risk) {
    return (
      <section className="cs-panel">
        <div className="cs-panel-section">
          <p className="cs-label">Risk signals</p>
          <p className="cs-hint">Checking across all claims…</p>
        </div>
      </section>
    )
  }

  const high = risk.signals.filter((s) => s.strength === RISK_STRENGTH.HIGH)
  const medium = risk.signals.filter((s) => s.strength === RISK_STRENGTH.MEDIUM)
  const low = risk.signals.filter((s) => s.strength === RISK_STRENGTH.LOW)
  const shown = [...high, ...medium]
  const canAsk = claim.status === CLAIM_STATUS.UNDER_REVIEW
  const fileName = (id) => documents.find((d) => d.id === id)?.fileName

  function renderSignal(s) {
    const [cls, label] = STRENGTH[s.strength]
    return (
      <div key={s.key} className="rs-signal">
        <span className={`rs-strength ${cls}`}>{label}</span>
        <div>
          <div className="rs-title">
            {s.title}
            {s.method && <span className="rs-method">{s.method}</span>}
          </div>
          <div className="rs-reason">{s.reason}</div>
          {s.details?.length > 0 && (
            <>
              <button type="button" className="cs-link rs-more" aria-expanded={Boolean(open[s.key])} onClick={() => setOpen((o) => ({ ...o, [s.key]: !o[s.key] }))}>
                {open[s.key] ? 'Hide the evidence' : 'Show the evidence'}
              </button>
              {open[s.key] && <Details details={s.details} />}
            </>
          )}
          {s.related.length > 0 && (
            <div className="rs-related">
              Related:{' '}
              {s.related.map((r, i) => (
                <span key={r.number}>
                  {i > 0 && ', '}
                  <b>{r.number}</b> · {r.sameCustomer ? 'same customer' : 'another customer'} · {CLAIM_STATUS_LABELS[r.status] ?? ''}
                </span>
              ))}
            </div>
          )}
          {s.strength === RISK_STRENGTH.HIGH && (s.nextStep || s.documentIds.length > 0) && (
            <div className="rs-next">
              {s.nextStep && <span className="rs-next-text">Next step: {s.nextStep}</span>}
              <span className="rs-actions">
                {s.documentIds.slice(0, 2).map((id) =>
                  fileName(id) ? (
                    <button key={id} type="button" className="cs-link" onClick={() => onViewDocument(id)}>
                      Open {fileName(id)}
                    </button>
                  ) : null,
                )}
                {s.requestMessage && canAsk && (
                  <button type="button" className="cs-link" onClick={() => onAskCustomer(s.requestMessage)}>
                    Request information
                  </button>
                )}
              </span>
            </div>
          )}
        </div>
      </div>
    )
  }

  // Strongest first, then by group, as the server orders them.
  const groups = RISK_GROUP_LABELS.map((label, group) => ({ label, items: shown.filter((s) => s.group === group) })).filter((g) => g.items.length > 0)

  return (
    <section className="cs-panel" aria-labelledby="risk-heading">
      <div className="cs-panel-section">
        <p className="cs-label" id="risk-heading">
          <span>Risk signals</span>
          <span className="cs-label-meta">Rules and machine learning · across all claims</span>
        </p>

        {risk.signals.length === 0 ? (
          <div className="rs-summary">
            <span className="cs-badge cs-badge-green">None</span>
            <b>No risk signals</b>
          </div>
        ) : (
          <div className="rs-summary">
            <b>
              {high.length > 0 ? `${high.length} need${high.length === 1 ? 's' : ''} a look` : 'Nothing needs a look'}
              {medium.length > 0 && ` · ${medium.length} worth knowing`}
            </b>
          </div>
        )}

        {groups.map((g) => (
          <div key={g.label} className="rs-group">
            <p className="rs-group-label">{g.label}</p>
            {g.items.map(renderSignal)}
          </div>
        ))}

        {low.length > 0 && (
          <details className="rs-folded">
            <summary>
              {low.length} more for context (low)
            </summary>
            {low.map(renderSignal)}
          </details>
        )}

        <details className="rs-folded">
          <summary>What ClaimSphere checks ({risk.checks.length})</summary>
          <ul className="rs-checks">
            {risk.checks.map((c) => (
              <li key={c}>{c}</li>
            ))}
          </ul>
        </details>
        <p className="cs-hint">Signals are reasons to look closer, never a decision. Most claims with a signal are genuine.</p>
      </div>
    </section>
  )
}
