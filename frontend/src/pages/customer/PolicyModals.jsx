import { useState } from 'react'
import { apiFetch } from '../../api/apiClient'
import { VEHICLE_CLASS_LABELS, VEHICLE_REQUEST_STATUS } from '../../api/enums'
import useEscapeToClose from '../../utils/useEscapeToClose'
import '../../components/LoginModal.css'
import './PolicyModals.css'

function today(offsetDays = 0) {
  const d = new Date()
  d.setDate(d.getDate() + offsetDays)
  return d.toISOString().slice(0, 10)
}

function Window({ title, sub, onClose, wide, children }) {
  useEscapeToClose(onClose)
  return (
    <div className="login-modal-backdrop" onClick={onClose}>
      <div className={`card login-modal pm-modal${wide ? ' pm-wide' : ''}`} role="dialog" aria-modal="true" aria-label={title} onClick={(e) => e.stopPropagation()}>
        <button type="button" className="login-modal-close" onClick={onClose} aria-label="Close">
          ×
        </button>
        <h2>{title}</h2>
        {sub && <p className="pm-sub">{sub}</p>}
        {children}
      </div>
    </div>
  )
}

// C1: add a policy to the account with its number; the date of birth (and the account's last
// name) must match the policyholder.
export function AddPolicyModal({ onClose, onAdded, initialNumber = '' }) {
  const [policyNumber, setPolicyNumber] = useState(initialNumber)
  const [dateOfBirth, setDateOfBirth] = useState('')
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  async function submit(event) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await apiFetch('/customer/policies/link', { method: 'POST', body: JSON.stringify({ policyNumber: policyNumber.trim(), dateOfBirth: dateOfBirth || null }) })
      onAdded(policyNumber.trim().toUpperCase())
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Window title="Add a policy" sub="Use the policy number on your policy documents. Your date of birth and name must match the policyholder." onClose={onClose}>
      <form onSubmit={submit}>
        {error && <p className="error-text">{error}</p>}
        <label>
          Policy number
          <input value={policyNumber} onChange={(e) => setPolicyNumber(e.target.value)} placeholder="e.g. PA06" autoFocus={!initialNumber} required />
        </label>
        <label>
          Date of birth
          <input type="date" value={dateOfBirth} onChange={(e) => setDateOfBirth(e.target.value)} autoFocus={Boolean(initialNumber)} required />
        </label>
        <button type="submit" disabled={busy || !policyNumber.trim() || !dateOfBirth}>
          {busy ? 'Adding...' : 'Add policy'}
        </button>
        <p className="pm-hint">A policy can be on one account only. If it's already on another account, contact your insurer.</p>
      </form>
    </Window>
  )
}

// C2: add a car to a policy. The VIN fills in the car; ClaimSphere checks the request and adds it
// at once when every check passes, or a senior adjuster decides.
export function AddVehicleModal({ policy, onClose, onDone }) {
  const [vin, setVin] = useState('')
  const [preview, setPreview] = useState(null)
  const [plate, setPlate] = useState('')
  const [start, setStart] = useState(today())
  const [value, setValue] = useState('')
  const [manual, setManual] = useState({ year: '', make: '', model: '' })
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)
  const [result, setResult] = useState(null)

  async function changeVin(text) {
    const next = text.toUpperCase().replace(/\s|-/g, '').slice(0, 17)
    setVin(next)
    setPreview(null)
    if (next.length === 17) {
      try {
        setPreview(await apiFetch(`/customer/vehicles/decode?vin=${encodeURIComponent(next)}`))
      } catch {
        setPreview({ wellFormed: true, checkDigitRight: true, decoded: null })
      }
    }
  }

  // Development only: a valid VIN of a real model that no car in ClaimSphere has yet.
  async function sampleVin() {
    try {
      await changeVin((await apiFetch('/sample-vin')).vin)
    } catch {
      // Not available (not development): type the VIN.
    }
  }

  const decoded = preview?.decoded
  const needsManual = preview?.wellFormed && !decoded

  async function submit(event) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const body = {
        policyId: policy.id,
        vin,
        licensePlate: plate,
        startDate: start || null,
        value: value === '' ? null : Number(String(value).replace(/[$,\s]/g, '')),
        ...(needsManual ? { year: Number(manual.year) || null, make: manual.make, model: manual.model } : {}),
      }
      setResult(await apiFetch('/customer/vehicles', { method: 'POST', body: JSON.stringify(body) }))
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  if (result) {
    const added = result.status === VEHICLE_REQUEST_STATUS.APPLIED
    return (
      <Window title={added ? '✓ Vehicle added' : 'Your request is being checked'} wide onClose={() => onDone(result)}
        sub={added
          ? `${result.vehicle} is on ${result.policyNumber}, covered from ${new Date(result.startDate).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}. Every check passed:`
          : `One check didn't pass, so a senior adjuster will look at it. You'll see the outcome on your dashboard.`}>
        <ul className="pm-checks">
          {result.checks.map((c) => (
            <li key={c.name}>
              <span className={c.passed ? 'pm-yes' : 'pm-no'} aria-label={c.passed ? 'passed' : 'not passed'}>
                {c.passed ? '✓' : '✕'}
              </span>
              <span>
                <b>{c.name}</b>
                <small>{c.detail}</small>
              </span>
            </li>
          ))}
        </ul>
        <button type="button" className="pm-done" onClick={() => onDone(result)}>
          Done
        </button>
      </Window>
    )
  }

  return (
    <Window title="Add a vehicle" sub={`To policy ${policy.policyNumber}. It gets the policy's coverages from the date you choose.`} wide onClose={onClose}>
      <form onSubmit={submit}>
        {error && <p className="error-text">{error}</p>}
        <label>
          VIN (17 characters)
          <input value={vin} onChange={(e) => changeVin(e.target.value)} placeholder="e.g. 2T3RWRFV3PW000321" autoFocus required />
        </label>
        {import.meta.env.DEV && (
          <button type="button" className="register-link pm-sample" onClick={sampleVin}>
            Use a sample VIN
          </button>
        )}
        {vin.length > 0 && vin.length < 17 && <p className="pm-hint">{17 - vin.length} more characters.</p>}
        {preview && !preview.wellFormed && <p className="error-text">A VIN has 17 letters and numbers, without I, O or Q.</p>}
        {decoded && (
          <p className="pm-decoded">
            From the VIN: <b>{decoded.year} {decoded.make} {decoded.model}</b>
            {decoded.bodyType && ` · ${decoded.bodyType}`} · {VEHICLE_CLASS_LABELS[decoded.vehicleClass]} class
          </p>
        )}
        {preview?.wellFormed && !preview.checkDigitRight && <p className="pm-hint">The VIN's check digit doesn't match. Check it for typos; you can still send it.</p>}
        {needsManual && (
          <div className="register-row pm-three">
            <label>
              Year
              <input value={manual.year} onChange={(e) => setManual({ ...manual, year: e.target.value })} inputMode="numeric" />
            </label>
            <label>
              Make
              <input value={manual.make} onChange={(e) => setManual({ ...manual, make: e.target.value })} />
            </label>
            <label>
              Model
              <input value={manual.model} onChange={(e) => setManual({ ...manual, model: e.target.value })} />
            </label>
          </div>
        )}
        <div className="register-row">
          <label>
            License plate
            <input value={plate} onChange={(e) => setPlate(e.target.value)} placeholder="e.g. NJ-RV2309" required />
          </label>
          <label>
            Approximate value ($)
            <input value={value} onChange={(e) => setValue(e.target.value)} inputMode="numeric" placeholder="e.g. 34000" required />
          </label>
        </div>
        <label>
          Cover starts
          <input type="date" value={start} min={today()} max={today(30)} onChange={(e) => setStart(e.target.value)} required />
        </label>
        <p className="pm-hint">Cover can start today or up to 30 days ahead, not in the past.</p>
        <button type="submit" disabled={busy || vin.length !== 17 || !plate.trim() || !value || !start}>
          {busy ? 'Checking...' : 'Add vehicle'}
        </button>
      </form>
    </Window>
  )
}

// C2: take a car off a policy from a date (today or up to 30 days ahead).
export function RemoveVehicleModal({ policy, link, onClose, onDone }) {
  const [end, setEnd] = useState(today())
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)
  const car = link.vehicle

  async function submit(event) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      onDone(await apiFetch(`/customer/vehicles/${link.id}/remove`, { method: 'POST', body: JSON.stringify({ endDate: end }) }))
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Window title="Remove a vehicle" sub={`${car.year} ${car.make} ${car.model} from ${policy.policyNumber}. It stays covered until the end of the day you choose.`} onClose={onClose}>
      <form onSubmit={submit}>
        {error && <p className="error-text">{error}</p>}
        <label>
          Last day of cover
          <input type="date" value={end} min={today()} max={today(30)} onChange={(e) => setEnd(e.target.value)} required />
        </label>
        <button type="submit" disabled={busy || !end}>
          {busy ? 'Removing...' : 'Remove vehicle'}
        </button>
        <p className="pm-hint">If the car has an open claim, a senior adjuster looks at the request first.</p>
      </form>
    </Window>
  )
}
