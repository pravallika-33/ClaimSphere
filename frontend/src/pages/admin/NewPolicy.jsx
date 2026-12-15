import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import {
  CONSTRUCTION_TYPE_LABELS,
  GENDER_LABELS,
  OCCUPANCY,
  OCCUPANCY_LABELS,
  PRODUCT_LINE,
  PRODUCT_LINE_LABELS,
  ROOF_MATERIAL_LABELS,
  VEHICLE_CLASS_LABELS,
} from '../../api/enums'
import { STATE_OPTIONS } from '../../utils/usStates'
import './Policies.css'

function isoDay(date) {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
}

// The last day of a term of `months` months starting on `iso` (12 months from Nov 1 ends Oct 31).
function termEnd(iso, months) {
  const d = new Date(`${iso}T00:00:00`)
  d.setMonth(d.getMonth() + months)
  d.setDate(d.getDate() - 1)
  return isoDay(d)
}

// Stage 6: a term is 6 or 12 months; the end date follows (and can still be changed).
const TERM_LENGTHS = [6, 12]

// Field-error keys from the server ("cov" + the coverage's enum name).
const COVERAGE_ERROR_KEYS = ['Collision', 'Comprehensive', 'PropertyDamageLiability', 'BodilyInjuryLiability', 'RoadsideMobility',
  'Dwelling', 'OtherStructures', 'PersonalProperty', 'LossOfUse', 'PersonalLiability', 'MedicalPayments']

// The products that can be issued now (LOB_EXPANSION_PLAN.md); the others follow in their phases.
const PRODUCTS = [
  { value: PRODUCT_LINE.AUTO, hint: 'Numbers PA… · cars and car coverages' },
  { value: PRODUCT_LINE.HOMEOWNERS, hint: 'Numbers PH… · the home and 6 coverages' },
]

const emptyHome = () => ({
  street: '', city: '', state: '', zip: '', yearBuilt: '', constructionType: '0', squareFeet: '', replacementCost: '',
  roofYear: '', roofMaterial: '0', occupancy: String(OCCUPANCY.OWNER_OCCUPIED), noMortgage: false, mortgageCompany: '', mortgageLoanNumber: '',
})

// The standard set from the server's coverage form: each coverage ticked as standard, with its standard amounts.
const standardCoverages = (form) =>
  Object.fromEntries(form.map((item) => [item.type, {
    included: item.included,
    ...Object.fromEntries(item.fields.map((f) => [f.key, f.standard])),
  }]))

const emptyCar = () => ({ key: Math.random(), vin: '', plate: '', value: '', preview: null, year: '', make: '', model: '' })
const money = (v) => (v === '' || v == null ? null : Number(String(v).replace(/[$,\s]/g, '')))

function Field({ field, value, onChange, disabled }) {
  return (
    <label className="ap-amount">
      {field.label}
      {field.kind === 'choice' ? (
        <select value={value ?? ''} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
          {field.options.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}
            </option>
          ))}
        </select>
      ) : (
        <input value={value ?? ''} onChange={(e) => onChange(e.target.value)} inputMode="numeric" disabled={disabled} />
      )}
    </label>
  )
}

const dollars = (v) => (money(v) == null ? '—' : `$${money(v).toLocaleString('en-US')}`)

// The admin enters a policy as the insurer issued it. ClaimSphere gives it the next number.
export default function NewPolicy() {
  const navigate = useNavigate()
  const today = isoDay(new Date())
  const [holder, setHolder] = useState({ firstName: '', lastName: '', dateOfBirth: '', gender: '', email: '' })
  const [period, setPeriod] = useState({ startDate: today, endDate: termEnd(today, 12), premium: '', months: 12, state: '' })
  const [product, setProduct] = useState(PRODUCT_LINE.AUTO)
  const [form, setForm] = useState([])
  const [coverages, setCoverages] = useState({})
  const [cars, setCars] = useState([emptyCar()])
  const [home, setHome] = useState(emptyHome())
  const [reviewing, setReviewing] = useState(false)
  const [errors, setErrors] = useState({})
  const [message, setMessage] = useState(null)
  const [busy, setBusy] = useState(false)
  // Stage 6: whether the email and date of birth belong to someone ClaimSphere already knows.
  const [holderMatch, setHolderMatch] = useState(null)
  const holderKey = /\S+@\S+\.\S+/.test(holder.email) && holder.dateOfBirth ? `${holder.email.trim().toLowerCase()}|${holder.dateOfBirth}` : null
  const match = holderMatch && holderMatch.key === holderKey ? holderMatch : null

  useEffect(() => {
    if (!holderKey) return undefined
    const [email, dateOfBirth] = holderKey.split('|')
    const timer = setTimeout(() => {
      apiFetch(`/admin/holders/lookup?email=${encodeURIComponent(email)}&dateOfBirth=${dateOfBirth}`)
        .then((result) => setHolderMatch({ ...result, key: holderKey }))
        .catch(() => setHolderMatch(null))
    }, 400)
    return () => clearTimeout(timer)
  }, [holderKey])

  const isHome = product === PRODUCT_LINE.HOMEOWNERS
  // The state the policy is written in: a home policy's is the home's own state.
  const policyState = isHome ? home.state.trim().toUpperCase() : period.state

  // The coverage section comes from the server: which coverages this product offers and what to ask.
  useEffect(() => {
    let active = true
    apiFetch(`/admin/products/${product}/coverage-form`)
      .then((items) => {
        if (!active) return
        setForm(items)
        setCoverages(standardCoverages(items))
      })
      .catch((err) => active && setMessage(err.message))
    return () => {
      active = false
    }
  }, [product])

  function chooseProduct(value) {
    setProduct(value)
    setReviewing(false)
    setErrors({})
    setMessage(null)
  }

  const setCov = (type, patch) => setCoverages((c) => ({ ...c, [type]: { ...c[type], ...patch } }))

  // Changing Dwelling's limit suggests the coverages set as a share of it (Homeowners B, C, D).
  function setCovField(item, key, value) {
    setReviewing(false)
    if (key !== 'limit' || item.type !== form.find((f) => f.fields.some((x) => x.key === 'extendedReplacementPercent'))?.type) {
      setCov(item.type, { [key]: value })
      return
    }
    setCoverages((current) => {
      const next = { ...current, [item.type]: { ...current[item.type], limit: value } }
      for (const other of form) {
        const suggested = other.fields.find((f) => f.key === 'limit' && f.suggestPercentOfDwelling)
        if (suggested && money(value) != null) {
          next[other.type] = { ...next[other.type], limit: String(Math.round((money(value) * suggested.suggestPercentOfDwelling) / 100 / 500) * 500) }
        }
      }
      return next
    })
  }

  const setHomeField = (patch) => {
    setReviewing(false)
    setHome((h) => ({ ...h, ...patch }))
  }
  const setCar = (key, patch) => setCars((list) => list.map((c) => (c.key === key ? { ...c, ...patch } : c)))

  async function changeVin(key, text) {
    const vin = text.toUpperCase().replace(/\s|-/g, '').slice(0, 17)
    setCar(key, { vin, preview: null })
    if (vin.length === 17) {
      try {
        const preview = await apiFetch(`/admin/vehicles/decode?vin=${encodeURIComponent(vin)}&from=${period.startDate}`)
        setCars((list) => list.map((c) => (c.key === key && c.vin === vin ? { ...c, preview } : c)))
      } catch {
        setCars((list) => list.map((c) => (c.key === key && c.vin === vin ? { ...c, preview: { wellFormed: true, checkDigitRight: true, decoded: null } } : c)))
      }
    }
  }

  // Development only: a valid VIN of a real model that no car in ClaimSphere has yet.
  async function sampleVin(key) {
    try {
      const sample = await apiFetch('/sample-vin')
      await changeVin(key, sample.vin)
    } catch {
      // Not available (not development): type the VIN.
    }
  }

  // Issuing emails the holder, so the form shows a summary first.
  function review() {
    setErrors({})
    setMessage(null)
    if (match?.status === 'clash') {
      setErrors({ email: match.message })
      return
    }
    if (!policyState) {
      setErrors({ state: 'Choose the state the policy is written in.' })
      return
    }
    if (isHome && Number(home.occupancy) === OCCUPANCY.RENTED) {
      setMessage("A rented-out home can't be issued as Homeowners.")
      return
    }
    setReviewing(true)
  }

  async function submit(event) {
    event.preventDefault()
    if (!reviewing) {
      review()
      return
    }
    setBusy(true)
    setErrors({})
    setMessage(null)
    try {
      const body = {
        ...holder,
        dateOfBirth: holder.dateOfBirth || null,
        gender: holder.gender === '' ? null : Number(holder.gender),
        startDate: period.startDate || null,
        endDate: period.endDate || null,
        premium: money(period.premium),
        state: policyState || null,
        productLine: product,
        coverages: Object.entries(coverages).map(([type, c]) => ({
          type: Number(type),
          included: c.included,
          deductible: money(c.deductible),
          limit: money(c.limit),
          perPersonLimit: money(c.perPersonLimit),
          perAccidentLimit: money(c.perAccidentLimit),
          extendedReplacementPercent: c.extendedReplacementPercent ? Number(c.extendedReplacementPercent) || null : null,
          settlementBasis: c.settlementBasis == null ? null : Number(c.settlementBasis),
          limitMonths: c.limitMonths == null || c.limitMonths === '' ? null : Number(c.limitMonths),
        })),
        home: isHome
          ? {
              street: home.street,
              city: home.city,
              state: home.state,
              zip: home.zip,
              yearBuilt: Number(home.yearBuilt) || null,
              constructionType: Number(home.constructionType),
              squareFeet: money(home.squareFeet),
              replacementCost: money(home.replacementCost),
              roofYear: Number(home.roofYear) || null,
              roofMaterial: Number(home.roofMaterial),
              occupancy: Number(home.occupancy),
              mortgageCompany: home.noMortgage ? null : home.mortgageCompany,
              mortgageLoanNumber: home.noMortgage ? null : home.mortgageLoanNumber,
            }
          : null,
        cars: isHome ? [] : cars.map((c) => ({
          vin: c.vin,
          licensePlate: c.plate,
          value: money(c.value),
          ...(c.preview?.wellFormed && !c.preview.decoded ? { year: Number(c.year) || null, make: c.make, model: c.model } : {}),
        })),
      }
      const result = await apiFetch('/admin/policies', { method: 'POST', body: JSON.stringify(body) })
      // Stage 8d: the list opens searched for the new number, so it's on screen whatever page it would be on.
      navigate(`/admin/policies?q=${encodeURIComponent(result.policyNumber)}`, {
        state: {
          issued: {
            policyNumber: result.policyNumber,
            holder: match?.name ?? `${holder.firstName.trim()} ${holder.lastName.trim()}`,
            email: holder.email.trim(),
            addedToAccount: result.addedToAccount,
          },
        },
      })
    } catch (err) {
      setErrors(err.fieldErrors ?? {})
      setMessage(err.message)
      setReviewing(false)
    } finally {
      setBusy(false)
    }
  }

  const fieldError = (name) => errors[name] && <span className="register-error">{errors[name]}</span>

  // The review summary: who, when, what is insured and each coverage as it will be issued.
  function summary() {
    const rows = [
      ['Product', PRODUCT_LINE_LABELS[product]],
      ['Holder', `${holder.firstName} ${holder.lastName}`.trim() || '—'],
      ['Email', holder.email || '—'],
      ['State', policyState || '—'],
      ['Period', `${period.startDate} – ${period.endDate} · New`],
      ['Premium', period.premium ? dollars(period.premium) : 'Not recorded'],
    ]
    if (isHome) {
      rows.push(
        ['Home', [home.street, home.city, `${home.state} ${home.zip}`.trim()].filter(Boolean).join(', ') || '—'],
        ['Rebuild cost', dollars(home.replacementCost)],
        ['Roof', `${ROOF_MATERIAL_LABELS[home.roofMaterial]}, replaced ${home.roofYear || '—'}`],
        ['Who lives there', OCCUPANCY_LABELS[home.occupancy]],
        ['Mortgage company', home.noMortgage ? 'None' : [home.mortgageCompany, home.mortgageLoanNumber].filter(Boolean).join(' · ') || '—'],
      )
    } else {
      rows.push(['Cars', cars.map((c) => c.preview?.decoded ? `${c.preview.decoded.year} ${c.preview.decoded.make} ${c.preview.decoded.model}` : c.vin || '—').join('; ')])
    }
    for (const item of form) {
      const c = coverages[item.type] ?? {}
      rows.push([item.name, !c.included ? 'Not included' : item.fields.map((f) => {
        if (f.kind === 'money') return `${f.label.replace(' ($)', '')} ${dollars(c[f.key])}`
        if (f.kind === 'choice') return f.options.find((o) => o.value === String(c[f.key]))?.label
        return `${f.label} ${c[f.key]}`
      }).join(' · ')])
    }
    return rows
  }

  return (
    <div className="admin-page">
      <div className="cs-ph">
        <div>
          <Link to="/admin/policies" className="cs-back">
            ← Policies
          </Link>
          <h1>New policy</h1>
          <div className="cs-ph-sub">
            Enter the policy as the insurer issued it. ClaimSphere gives it the next number. The holder then signs up and adds it with that number and their date of birth.
          </div>
        </div>
      </div>

      <form className="cs-panel ap-form" onSubmit={submit} noValidate>
        <section className="cs-panel-section">
          <p className="cs-label">Product</p>
          <div className="ap-products" role="group" aria-label="Product">
            {PRODUCTS.map((p) => (
              <button key={p.value} type="button" className="ap-product" aria-pressed={product === p.value} onClick={() => chooseProduct(p.value)}>
                <b>{PRODUCT_LINE_LABELS[p.value]}</b>
                <span>{p.hint}</span>
              </button>
            ))}
          </div>
          <p className="cs-hint">Commercial Auto, Dwelling Fire, Renters, Condo, Liability and Workers&apos; Comp appear here as each one&apos;s phase is built.</p>
          {fieldError('productLine')}
        </section>
        <section className="cs-panel-section">
          <p className="cs-label">Policyholder</p>
          <p className="cs-hint ap-lead">
            If they&apos;re already a customer (same email and date of birth), the policy goes straight into their account. Otherwise
            the policy number is emailed to them and they add it when they sign up.
          </p>
          <div className="ap-grid">
            <label>
              First name
              <input value={holder.firstName} onChange={(e) => setHolder({ ...holder, firstName: e.target.value })} />
              {fieldError('firstName')}
            </label>
            <label>
              Last name
              <input value={holder.lastName} onChange={(e) => setHolder({ ...holder, lastName: e.target.value })} />
              {fieldError('lastName')}
            </label>
            <label>
              Date of birth
              <input type="date" value={holder.dateOfBirth} onChange={(e) => setHolder({ ...holder, dateOfBirth: e.target.value })} />
              {fieldError('dateOfBirth')}
            </label>
            <label>
              Email
              <input type="email" value={holder.email} onChange={(e) => setHolder({ ...holder, email: e.target.value })} placeholder="e.g. akanksh@test.com" />
              {fieldError('email')}
            </label>
            <label>
              Gender (for records only)
              <select value={holder.gender} onChange={(e) => setHolder({ ...holder, gender: e.target.value })}>
                <option value="">Not given</option>
                {GENDER_LABELS.map((label, value) => (
                  <option key={label} value={value}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {match?.status === 'existing' && (
            <p className="ap-note ap-note-info" role="status">
              {match.hasAccount ? (
                <>
                  <b>{match.name} is already a customer</b>
                  {match.policies.length > 0 && ` (${match.policies.join(', ')})`}. This policy goes straight into their account, and the email
                  tells them so.
                </>
              ) : (
                <>
                  <b>{match.name} is already a policyholder</b>
                  {match.policies.length > 0 && ` (${match.policies.join(', ')})`}, waiting to sign up. This policy goes on the same record,
                  so when they add one policy, they get all of them.
                </>
              )}
            </p>
          )}
          {match?.status === 'clash' && <p className="ap-note ap-warn" role="alert">{match.message}</p>}
        </section>

        <section className="cs-panel-section">
          <p className="cs-label">Policy period and premium</p>
          <p className="cs-hint ap-lead">The state the policy is written in, and a term of 6 or 12 months. A policy can&apos;t start more than 60 days back.</p>
          <div className="ap-grid">
            {isHome ? (
              <div className="ap-field">
                <span>State</span>
                <b className="ap-state-from-home">{home.state || '—'}</b>
                <span className="cs-hint">From the home&apos;s address below.</span>
                {fieldError('state')}
              </div>
            ) : (
              <label>
                State
                <select value={period.state} onChange={(e) => setPeriod({ ...period, state: e.target.value })}>
                  <option value="">Choose…</option>
                  {STATE_OPTIONS.map((s) => (
                    <option key={s.code} value={s.code}>{s.name} ({s.code})</option>
                  ))}
                </select>
                {fieldError('state')}
              </label>
            )}
            <div className="ap-field">
              <span>Term length</span>
              <div className="ap-seg" role="group" aria-label="Term length">
                {TERM_LENGTHS.map((m) => (
                  <button
                    key={m}
                    type="button"
                    aria-pressed={period.months === m}
                    onClick={() => setPeriod({ ...period, months: m, endDate: period.startDate ? termEnd(period.startDate, m) : period.endDate })}
                  >
                    {m} months
                  </button>
                ))}
              </div>
            </div>
            <label>
              Starts
              <input
                type="date"
                value={period.startDate}
                onChange={(e) => setPeriod({ ...period, startDate: e.target.value, endDate: e.target.value ? termEnd(e.target.value, period.months) : period.endDate })}
              />
              {fieldError('startDate')}
            </label>
            <label>
              Ends
              <input type="date" value={period.endDate} onChange={(e) => setPeriod({ ...period, endDate: e.target.value })} />
              {fieldError('endDate')}
            </label>
            <label>
              Premium for the term ($)
              <input value={period.premium} onChange={(e) => setPeriod({ ...period, premium: e.target.value })} inputMode="decimal" placeholder="e.g. 1280" />
              {fieldError('premium')}
            </label>
          </div>
        </section>

        {isHome && (
          <section className="cs-panel-section">
            <p className="cs-label">The home</p>
            <p className="cs-hint ap-lead">The insured home. The rebuild cost is what it would cost to rebuild the whole house today; Dwelling coverage is normally about this.</p>
            {fieldError('home')}
            <div className="ap-grid">
              <label className="ap-wide">
                Street address
                <input value={home.street} onChange={(e) => setHomeField({ street: e.target.value })} />
                {fieldError('homeStreet')}
              </label>
              <label>
                City
                <input value={home.city} onChange={(e) => setHomeField({ city: e.target.value })} />
                {fieldError('homeCity')}
              </label>
              <label>
                State
                <input value={home.state} onChange={(e) => setHomeField({ state: e.target.value.toUpperCase().slice(0, 2) })} placeholder="e.g. NJ" />
                {fieldError('homeState')}
              </label>
              <label>
                ZIP
                <input value={home.zip} onChange={(e) => setHomeField({ zip: e.target.value.replace(/\D/g, '').slice(0, 5) })} inputMode="numeric" />
                {fieldError('homeZip')}
              </label>
              <label>
                Year built
                <input value={home.yearBuilt} onChange={(e) => setHomeField({ yearBuilt: e.target.value })} inputMode="numeric" />
                {fieldError('homeYearBuilt')}
              </label>
              <label>
                Construction
                <select value={home.constructionType} onChange={(e) => setHomeField({ constructionType: e.target.value })}>
                  {CONSTRUCTION_TYPE_LABELS.map((label, value) => (
                    <option key={label} value={value}>{label}</option>
                  ))}
                </select>
              </label>
              <label>
                Square feet
                <input value={home.squareFeet} onChange={(e) => setHomeField({ squareFeet: e.target.value })} inputMode="numeric" />
                {fieldError('homeSquareFeet')}
              </label>
              <label>
                Rebuild cost ($)
                <input value={home.replacementCost} onChange={(e) => setHomeField({ replacementCost: e.target.value })} inputMode="numeric" placeholder="e.g. 340000" />
                {fieldError('homeReplacementCost')}
              </label>
              <label>
                Roof replaced (year)
                <input value={home.roofYear} onChange={(e) => setHomeField({ roofYear: e.target.value })} inputMode="numeric" />
                {fieldError('homeRoofYear')}
              </label>
              <label>
                Roof material
                <select value={home.roofMaterial} onChange={(e) => setHomeField({ roofMaterial: e.target.value })}>
                  {ROOF_MATERIAL_LABELS.map((label, value) => (
                    <option key={label} value={value}>{label}</option>
                  ))}
                </select>
              </label>
              <label>
                Who lives there
                <select value={home.occupancy} onChange={(e) => setHomeField({ occupancy: e.target.value })}>
                  {OCCUPANCY_LABELS.map((label, value) => (
                    <option key={label} value={value}>{label}</option>
                  ))}
                </select>
              </label>
            </div>
            {Number(home.occupancy) === OCCUPANCY.RENTED && (
              <p className="ap-warn ap-gap">A home rented out to tenants needs a Dwelling Fire policy, not Homeowners. This form issues Personal Auto and Homeowners only, so this policy can&apos;t be issued here.</p>
            )}
            {Number(home.occupancy) === OCCUPANCY.VACANT && (
              <p className="cs-hint">Noted on the policy: for a home empty more than 60 days, fire and vandalism cover is limited. The adjuster sees this on any claim.</p>
            )}
            {fieldError('homeOccupancy')}
            <div className="ap-car-box ap-gap">
              <b>Mortgage company</b>
              <label className="ap-check">
                <input type="checkbox" checked={home.noMortgage} onChange={(e) => setHomeField({ noMortgage: e.target.checked })} />
                No mortgage on this home
              </label>
              {!home.noMortgage && (
                <div className="ap-grid">
                  <label className="ap-wide">
                    Company name
                    <input value={home.mortgageCompany} onChange={(e) => setHomeField({ mortgageCompany: e.target.value })} />
                  </label>
                  <label>
                    Loan number
                    <input value={home.mortgageLoanNumber} onChange={(e) => setHomeField({ mortgageLoanNumber: e.target.value })} />
                  </label>
                </div>
              )}
              {fieldError('homeMortgage')}
              <p className="cs-hint">Large payments for damage to the house are made out to the holder and the mortgage company together.</p>
            </div>
          </section>
        )}

        <section className="cs-panel-section">
          <p className="cs-label">Coverages</p>
          <p className="cs-hint ap-lead">
            {isHome
              ? 'The standard set is ticked. Changing Dwelling suggests Other Structures (10%), Personal Property (50%) and Loss of Use (20%); you can still type your own.'
              : "The standard set is ticked. Untick what the holder didn't buy, or change the amounts."}
          </p>
          {fieldError('coverages')}
          <div className="ap-covs">
            {form.map((item) => {
              const c = coverages[item.type] ?? {}
              const off = !c.included
              return (
                <div key={item.type} className={`ap-cov${off ? ' ap-off' : ''}`}>
                  <label className="ap-check">
                    <input type="checkbox" checked={!!c.included} onChange={(e) => { setReviewing(false); setCov(item.type, { included: e.target.checked }) }} />
                    <span>
                      <b>{item.name}</b>
                      <small className="ap-cov-desc">{item.description}</small>
                    </span>
                  </label>
                  <div className="ap-cov-amounts">
                    {item.fields.map((f) => (
                      <Field key={f.key} field={f} value={c[f.key]} onChange={(v) => setCovField(item, f.key, v)} disabled={off} />
                    ))}
                    {item.note && <span className="cs-hint ap-wide">{item.note}</span>}
                  </div>
                  {fieldError(`cov${COVERAGE_ERROR_KEYS[item.type]}`)}
                </div>
              )
            })}
          </div>
        </section>

        {!isHome && (
        <section className="cs-panel-section">
          <p className="cs-label">Cars on the policy</p>
          <p className="cs-hint ap-lead">Type the VIN and the car fills in. Each car is covered from the policy start.</p>
          {fieldError('cars')}
          <div className="ap-cars">
            {cars.map((car, index) => {
              const p = car.preview
              const manual = p?.wellFormed && !p.decoded && !p.insuredOn
              return (
                <div key={car.key} className="ap-car-box">
                  <div className="ap-car-head">
                    <b>Car {index + 1}</b>
                    <span className="cs-row">
                      {import.meta.env.DEV && (
                        <button type="button" className="cs-link" onClick={() => sampleVin(car.key)}>
                          Use a sample VIN
                        </button>
                      )}
                      {cars.length > 1 && (
                        <button type="button" className="cs-link" onClick={() => setCars(cars.filter((c) => c.key !== car.key))}>
                          Remove
                        </button>
                      )}
                    </span>
                  </div>
                  <div className="ap-grid">
                    <label>
                      VIN (17 characters)
                      <input value={car.vin} onChange={(e) => changeVin(car.key, e.target.value)} placeholder="e.g. 2T3RWRFV3PW000321" />
                    </label>
                    <label>
                      License plate
                      <input value={car.plate} onChange={(e) => setCar(car.key, { plate: e.target.value })} placeholder="e.g. NJ-AR2301" />
                    </label>
                    <label>
                      Approximate value ($)
                      <input value={car.value} onChange={(e) => setCar(car.key, { value: e.target.value })} inputMode="numeric" placeholder="e.g. 34000" />
                    </label>
                  </div>
                  {car.vin.length > 0 && car.vin.length < 17 && <p className="cs-hint">{17 - car.vin.length} more characters.</p>}
                  {p && !p.wellFormed && <p className="ap-warn">A VIN has 17 letters and numbers, without I, O or Q.</p>}
                  {p?.insuredOn && <p className="ap-warn">✕ This car is already insured on {p.insuredOn}. A car can be on one active policy at a time.</p>}
                  {p?.decoded && !p.insuredOn && (
                    <p className="ap-decoded">
                      From the VIN: <b>{p.decoded.year} {p.decoded.make} {p.decoded.model}</b>
                      {p.decoded.bodyType && ` · ${p.decoded.bodyType}`} · {VEHICLE_CLASS_LABELS[p.decoded.vehicleClass]} class
                    </p>
                  )}
                  {p?.wellFormed && !p.insuredOn && !p.checkDigitRight && <p className="ap-warn">The VIN&apos;s check digit doesn&apos;t match: check it for typos.</p>}
                  {p?.knownVehicle && !p.insuredOn && (
                    <p className="ap-note ap-note-ok">
                      <b>Already known to ClaimSphere:</b> {p.knownVehicle}. The same car record is reused, with this plate and value.
                    </p>
                  )}
                  {manual && (
                    <div className="ap-grid">
                      <label>
                        Year
                        <input value={car.year} onChange={(e) => setCar(car.key, { year: e.target.value })} inputMode="numeric" />
                      </label>
                      <label>
                        Make
                        <input value={car.make} onChange={(e) => setCar(car.key, { make: e.target.value })} />
                      </label>
                      <label>
                        Model
                        <input value={car.model} onChange={(e) => setCar(car.key, { model: e.target.value })} />
                      </label>
                    </div>
                  )}
                  {fieldError(`car${index}`)}
                </div>
              )
            })}
          </div>
          <button type="button" className="cs-link ap-add" onClick={() => setCars([...cars, emptyCar()])}>
            + Add another car
          </button>
        </section>
        )}

        {reviewing && (
          <section className="cs-panel-section">
            <p className="cs-label">Review before issuing</p>
            <p className="cs-hint ap-lead">Issuing emails the policy number to the holder, so check it once.</p>
            <div className="ap-summary">
              {summary().map(([k, v]) => (
                <div key={k}>
                  <span>{k}</span>
                  <b>{v}</b>
                </div>
              ))}
            </div>
          </section>
        )}

        <section className="cs-panel-section ap-actions">
          {message && <p className="error-text">{message}</p>}
          <div className="cs-row">
            <button type="submit" className="cs-btn" disabled={busy || form.length === 0}>
              {busy ? 'Issuing...' : reviewing ? 'Issue policy' : 'Review & issue'}
            </button>
            {reviewing && (
              <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setReviewing(false)}>
                Change something
              </button>
            )}
            <Link to="/admin/policies" className="cs-link">
              Cancel
            </Link>
          </div>
        </section>
      </form>
    </div>
  )
}
