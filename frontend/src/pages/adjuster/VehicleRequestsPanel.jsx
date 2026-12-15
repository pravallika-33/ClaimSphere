import { useEffect, useState } from 'react'
import { apiFetch } from '../../api/apiClient'
import { VEHICLE_CLASS_LABELS, VEHICLE_REQUEST_KIND, formatCurrency } from '../../api/enums'

function shortDate(value) {
  return new Date(value.length === 10 ? `${value}T00:00:00` : value).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
}

// C2: car requests that didn't pass every check. Only senior adjusters get any (the list is empty
// for everyone else, so the panel doesn't show). The reason is shown to the customer.
export default function VehicleRequestsPanel() {
  const [requests, setRequests] = useState([])
  const [deciding, setDeciding] = useState(null)
  const [reason, setReason] = useState('')
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    apiFetch('/vehicle-requests')
      .then(setRequests)
      .catch(() => setRequests([]))
  }, [])

  if (requests.length === 0) {
    return null
  }

  function start(id, approve) {
    setDeciding({ id, approve })
    setReason('')
    setError(null)
  }

  async function decide() {
    setBusy(true)
    setError(null)
    try {
      setRequests(await apiFetch(`/vehicle-requests/${deciding.id}/decide`, { method: 'POST', body: JSON.stringify({ approve: deciding.approve, reason }) }))
      setDeciding(null)
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="cs-panel cs-panel-section vr-panel" data-testid="vehicle-requests">
      <p className="cs-label">
        Vehicle requests · {requests.length} need{requests.length === 1 ? 's' : ''} you
      </p>
      <ul className="vr-list">
        {requests.map((r) => (
          <li key={r.id}>
            <div className="vr-head">
              <b>
                {r.kind === VEHICLE_REQUEST_KIND.ADD ? 'Add' : 'Remove'} {r.vehicle} · {r.policyNumber}
              </b>
              <span>
                {r.customerName} · asked {shortDate(r.requestedAt)}
                {r.kind === VEHICLE_REQUEST_KIND.ADD
                  ? ` · ${r.vin} · ${r.licensePlate}${r.vehicleClass != null ? ` · ${VEHICLE_CLASS_LABELS[r.vehicleClass]}` : ''}${r.vehicleValue != null ? ` · ${formatCurrency(r.vehicleValue)}` : ''} · from ${shortDate(r.startDate)}`
                  : ` · last day ${shortDate(r.endDate)}`}
              </span>
            </div>
            <ul className="vr-checks">
              {r.checks.map((c) => (
                <li key={c.name} className={c.passed ? 'vr-yes' : 'vr-no'}>
                  {c.passed ? '✓' : '✕'} <b>{c.name}</b> {c.detail}
                </li>
              ))}
            </ul>
            {deciding?.id === r.id ? (
              <div className="vr-decide">
                {error && <p className="error-text">{error}</p>}
                <label>
                  {deciding.approve ? 'Why it can be added (the customer sees this)' : 'Why not (the customer sees this)'}
                  <textarea rows={2} value={reason} onChange={(e) => setReason(e.target.value)} autoFocus />
                </label>
                <div className="vr-actions">
                  <button type="button" onClick={decide} disabled={busy || reason.trim().length < 10}>
                    {deciding.approve ? 'Approve' : 'Decline'}
                  </button>
                  <button type="button" className="vr-secondary" onClick={() => setDeciding(null)}>
                    Cancel
                  </button>
                </div>
              </div>
            ) : (
              <div className="vr-actions">
                <button type="button" onClick={() => start(r.id, true)}>
                  Approve…
                </button>
                <button type="button" className="vr-secondary" onClick={() => start(r.id, false)}>
                  Decline…
                </button>
              </div>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
