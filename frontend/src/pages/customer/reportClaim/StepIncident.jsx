import { useEffect, useRef, useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { INCIDENT_CAUSE_TYPES, INCIDENT_TYPE_LABELS } from '../../../api/enums'
import { isStateCode, toStateCode } from '../../../utils/usStates'

// What each address field needs, and what to say when it's wrong. Same rules as
// ReportClaimModal.isAddressValid(), which keeps Continue disabled until all pass.
const ADDRESS_RULES = {
  street: { ok: (v) => /[a-zA-Z]/.test(v), message: 'Enter a street address, e.g. 123 Main St' },
  city: { ok: (v) => /[a-zA-Z]/.test(v), message: 'Enter a city' },
  state: { ok: isStateCode, message: 'Use the 2-letter state code, e.g. IL' },
  zip: { ok: (v) => /^\d{5}$/.test(v.trim()), message: 'ZIP code must be 5 digits' },
}

export default function StepIncident({
  incidentType,
  onIncidentTypeChange,
  incidentDate,
  onIncidentDateChange,
  incidentTime,
  onIncidentTimeChange,
  address,
  onAddressChange,
  dateCheck,
}) {
  const dateBlocked = dateCheck != null && !dateCheck.eligible

  const [suggestions, setSuggestions] = useState([])
  const [suggestionsOpen, setSuggestionsOpen] = useState(false)
  const debounceRef = useRef(null)
  // A field's message shows once the customer has left it, not while they're still typing.
  const [touched, setTouched] = useState({})

  const touch = (field) => setTouched((prev) => ({ ...prev, [field]: true }))
  const errorFor = (field) => (touched[field] && !ADDRESS_RULES[field].ok(address[field] ?? '') ? ADDRESS_RULES[field].message : null)

  function fieldProps(field) {
    const error = errorFor(field)
    return {
      className: error ? 'report-claim-input-invalid' : undefined,
      'aria-invalid': error ? true : undefined,
      'aria-describedby': error ? `address-${field}-error` : undefined,
    }
  }

  function fieldError(field) {
    const error = errorFor(field)
    return error ? (
      <span className="report-claim-field-error" id={`address-${field}-error`}>
        {error}
      </span>
    ) : null
  }

  useEffect(() => {
    return () => clearTimeout(debounceRef.current)
  }, [])

  function handleStreetChange(value) {
    onAddressChange({ street: value })
    clearTimeout(debounceRef.current)

    if (value.trim().length < 3) {
      setSuggestions([])
      setSuggestionsOpen(false)
      return
    }

    debounceRef.current = setTimeout(() => {
      apiFetch(`/address/search?q=${encodeURIComponent(value)}`)
        .then((results) => {
          setSuggestions(results)
          setSuggestionsOpen(results.length > 0)
        })
        .catch(() => {
          setSuggestions([])
          setSuggestionsOpen(false)
        })
    }, 400)
  }

  function selectSuggestion(suggestion) {
    onAddressChange({
      street: suggestion.street,
      city: suggestion.city,
      state: toStateCode(suggestion.state),
      zip: suggestion.zip,
    })
    setSuggestionsOpen(false)
  }

  return (
    <div>
      <h3 className="report-claim-question">Tell us about the incident</h3>

      <label>
        What caused it?
        <select value={incidentType} onChange={(e) => onIncidentTypeChange(e.target.value)} required>
          <option value="" disabled>
            Select a cause
          </option>
          {INCIDENT_CAUSE_TYPES.map((index) => (
            <option key={index} value={index}>
              {INCIDENT_TYPE_LABELS[index]}
            </option>
          ))}
        </select>
      </label>

      <div className="form-row">
        <label>
          Incident Date
          <input
            type="date"
            value={incidentDate}
            onChange={(e) => onIncidentDateChange(e.target.value)}
            required
          />
        </label>
        <label>
          Incident Time
          <input
            type="time"
            value={incidentTime}
            onChange={(e) => onIncidentTimeChange(e.target.value)}
            required
          />
        </label>
      </div>

      <label className="report-claim-address-field">
        Street Address
        <input
          type="text"
          value={address.street}
          onChange={(e) => handleStreetChange(e.target.value)}
          onFocus={() => setSuggestionsOpen(suggestions.length > 0)}
          onBlur={() => {
            touch('street')
            setTimeout(() => setSuggestionsOpen(false), 150)
          }}
          placeholder="e.g. 123 Main St"
          autoComplete="off"
          required
          {...fieldProps('street')}
        />
        {fieldError('street')}
        {suggestionsOpen && (
          <ul className="report-claim-address-suggestions">
            {suggestions.map((suggestion, index) => (
              <li key={index}>
                <button type="button" onMouseDown={() => selectSuggestion(suggestion)}>
                  {suggestion.displayName}
                </button>
              </li>
            ))}
          </ul>
        )}
      </label>

      <div className="form-row">
        <label>
          City
          <input
            type="text"
            value={address.city}
            onChange={(e) => onAddressChange({ city: e.target.value })}
            onBlur={() => touch('city')}
            required
            {...fieldProps('city')}
          />
          {fieldError('city')}
        </label>
        <label>
          State
          <input
            type="text"
            value={address.state}
            onChange={(e) => onAddressChange({ state: e.target.value.toUpperCase() })}
            onBlur={() => {
              touch('state')
              onAddressChange({ state: toStateCode(address.state) })
            }}
            placeholder="e.g. IL"
            maxLength={20}
            required
            {...fieldProps('state')}
          />
          {fieldError('state')}
        </label>
        <label>
          ZIP Code
          <input
            type="text"
            value={address.zip}
            onChange={(e) => onAddressChange({ zip: e.target.value })}
            onBlur={() => touch('zip')}
            placeholder="12345"
            inputMode="numeric"
            required
            {...fieldProps('zip')}
          />
          {fieldError('zip')}
        </label>
      </div>

      {dateBlocked && (
        <div className="report-claim-block-notice" role="alert">
          <p>{dateCheck.message}</p>
        </div>
      )}
    </div>
  )
}
