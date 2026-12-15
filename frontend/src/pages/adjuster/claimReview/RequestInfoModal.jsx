import { useState } from 'react'
import { documentTypesFor } from '../../../api/enums'
import useEscapeToClose from '../../../utils/useEscapeToClose'

// Uses the existing request-more-info endpoint (moves the claim to More Info Required and
// opens an InformationRequest the customer fulfils by uploading). Opening it from a flagged
// document pre-fills an editable customer message and that document's type.
export default function RequestInfoModal({ onSubmit, onClose, submitting, initialMessage = '', initialDocTypes = [], isHome = false }) {
  const [message, setMessage] = useState(initialMessage)
  const [docTypes, setDocTypes] = useState(initialDocTypes)
  useEscapeToClose(onClose, !submitting)

  function toggle(typeIndex) {
    setDocTypes((prev) => (prev.includes(typeIndex) ? prev.filter((t) => t !== typeIndex) : [...prev, typeIndex]))
  }

  function handleSubmit(event) {
    event.preventDefault()
    onSubmit({ message: message.trim(), requestedDocumentTypes: docTypes })
  }

  return (
    <div className="cr-modal-backdrop" onClick={onClose}>
      <form className="cr-modal" role="dialog" aria-modal="true" aria-labelledby="request-info-title" onClick={(e) => e.stopPropagation()} onSubmit={handleSubmit}>
        <h3 id="request-info-title">Request Information</h3>
        <p className="cr-hint">
          The customer is notified and the claim moves to More Info Required until they respond.
        </p>
        <label className="cr-field">
          Message to customer
          <textarea value={message} onChange={(e) => setMessage(e.target.value)} rows={4} required />
        </label>
        <fieldset className="cr-doc-types">
          <legend>Requested documents (optional)</legend>
          {documentTypesFor(isHome).map(({ value: index, label }) => (
            <label key={index} className="cr-checkbox">
              <input type="checkbox" checked={docTypes.includes(index)} onChange={() => toggle(index)} />
              {label}
            </label>
          ))}
        </fieldset>
        <div className="cr-modal-actions">
          <button type="button" className="cr-btn cr-btn-secondary" onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className="cr-btn" disabled={submitting || !message.trim()}>
            Send Request
          </button>
        </div>
      </form>
    </div>
  )
}
