import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'
import { documentTypesFor } from '../../../api/enums'

// Adjuster attaches a file to the claim. Hidden from the customer unless explicitly shared.
export default function DocumentUploadForm({ claimId, isHome = false, onUploaded, onCancel }) {
  const [documentType, setDocumentType] = useState(2) // Repair Estimate
  const [file, setFile] = useState(null)
  const [visibleToCustomer, setVisibleToCustomer] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState(null)

  function handleSubmit(event) {
    event.preventDefault()
    if (!file) {
      setError('Choose a file to upload.')
      return
    }

    const body = new FormData()
    body.append('DocumentType', documentType)
    body.append('VisibleToCustomer', visibleToCustomer)
    body.append('File', file)

    setError(null)
    setSaving(true)
    apiFetch(`/claims/${claimId}/documents`, { method: 'POST', body })
      .then(onUploaded)
      .catch((err) => setError(err.message))
      .finally(() => setSaving(false))
  }

  return (
    <form className="cr-inline-form" onSubmit={handleSubmit}>
      <div className="cr-inline-row">
        <label className="cr-field cr-field-inline">
          Document type
          <select value={documentType} onChange={(e) => setDocumentType(Number(e.target.value))}>
            {documentTypesFor(isHome).map(({ value, label }) => (
              <option key={value} value={value}>{label}</option>
            ))}
          </select>
        </label>
        <label className="cr-field cr-field-inline">
          File (PDF, JPG or PNG, up to 5 MB)
          <input type="file" accept=".pdf,.jpg,.jpeg,.png" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
      </div>
      <label className="cr-checkbox">
        <input type="checkbox" checked={visibleToCustomer} onChange={(e) => setVisibleToCustomer(e.target.checked)} />
        Visible to customer
      </label>
      <p className="cr-hint cr-small">
        Leave unticked for internal files (e.g. inspection notes or another party's documents). You can share it later.
      </p>
      {error && <p className="error-text">{error}</p>}
      <div className="cr-inline-actions">
        <button type="button" className="cr-btn cr-btn-secondary" onClick={onCancel} disabled={saving}>Cancel</button>
        <button type="submit" className="cr-btn" disabled={saving || !file}>{saving ? 'Uploading...' : 'Upload'}</button>
      </div>
    </form>
  )
}
