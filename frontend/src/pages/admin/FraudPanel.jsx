import { useEffect, useState } from 'react'
import { apiFetch } from '../../api/apiClient'

function when(iso) {
  return new Date(iso.endsWith('Z') ? iso : `${iso}Z`).toLocaleString('en-US', { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
}

const pct = (n) => `${Math.round(n * 100)}%`

// How the fraud checks are doing: what each has to work with, and the learned model's state.
export default function FraudPanel() {
  const [status, setStatus] = useState(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState(null)

  useEffect(() => {
    apiFetch('/admin/fraud').then(setStatus).catch(() => {})
  }, [])

  async function retrain() {
    setBusy(true)
    setMessage(null)
    try {
      const next = await apiFetch('/admin/fraud/retrain', { method: 'POST' })
      setStatus(next)
      setMessage(
        next.model
          ? `✓ Retrained on ${next.model.labels} closed investigations. Right on ${pct(next.model.accuracy)} of claims it hadn't seen.`
          : `Not enough closed investigations yet: ${next.labels} of ${next.needed}, with at least ${next.minimumOfEach} of each outcome.`,
      )
    } catch (err) {
      setMessage(err.message)
    } finally {
      setBusy(false)
    }
  }

  if (!status) return null
  const anomalyOn = status.claimsCompared >= status.anomalyMinimum
  const algorithms = [
    {
      name: 'Unusual claims (Isolation Forest)',
      text: anomalyOn
        ? `Compares each claim with all ${status.claimsCompared}.`
        : `Needs ${status.anomalyMinimum} claims to compare: ${status.claimsCompared} so far.`,
      on: anomalyOn,
    },
    { name: 'Reused photos (perceptual hashing)', text: `Fingerprints every photo: ${status.photosFingerprinted} so far.`, on: true },
    { name: 'Edited PDFs', text: `Software, save history and fonts of every PDF: ${status.pdfsChecked} so far.`, on: true },
    { name: 'Fraud rings (graph)', text: "Customers linked by car, repair shop or other driver. The insurer's network shops don't count.", on: true },
    {
      name: 'Learned from outcomes (logistic regression)',
      text: status.model
        ? `Trained on ${status.model.labels} closed investigations, ${when(status.model.trainedAt)}. Retrains when an investigation closes.`
        : `Needs ${status.needed} closed investigations with at least ${status.minimumOfEach} of each outcome: ${status.labels} so far (${status.fraudConfirmed} fraud, ${status.cleared} cleared).`,
      on: Boolean(status.model),
      progress: status.model ? null : Math.min(1, status.labels / status.needed),
    },
  ]

  return (
    <section className="cs-panel" aria-labelledby="fraud-heading">
      <div className="cs-panel-section">
        <p className="cs-label" id="fraud-heading">
          <span>Fraud detection</span>
          <span className="cs-label-meta">How the checks are doing</span>
        </p>
        <div className="cs-stats">
          {[
            ['Claims compared', status.claimsCompared],
            ['Investigations closed', status.labels],
            ['Fraud confirmed', status.fraudConfirmed],
            ['Model accuracy', status.model ? pct(status.model.accuracy) : '–'],
          ].map(([label, value]) => (
            <div className="cs-stat" key={label}>
              <div className="cs-stat-k">{label}</div>
              <div className="cs-stat-v cs-stat-big">{value}</div>
            </div>
          ))}
        </div>
      </div>
      <div className="cs-panel-section">
        <ul className="fp-list">
          {algorithms.map((a) => (
            <li key={a.name}>
              <span>
                <b>{a.name}</b>
                <span className="cs-second">{a.text}</span>
                {a.progress != null && (
                  <span className="fp-progress" aria-hidden="true">
                    <span style={{ width: `${Math.round(a.progress * 100)}%` }} />
                  </span>
                )}
              </span>
              <span className={`cs-badge ${a.on ? 'cs-badge-green' : 'cs-badge-amber'}`}>{a.on ? 'On' : 'Learning'}</span>
            </li>
          ))}
        </ul>
        <div className="cs-row fp-actions">
          <button type="button" className="cs-btn" onClick={retrain} disabled={busy}>
            {busy ? 'Retraining…' : 'Retrain now'}
          </button>
          {message && <span className="cs-hint">{message}</span>}
        </div>
      </div>
    </section>
  )
}
