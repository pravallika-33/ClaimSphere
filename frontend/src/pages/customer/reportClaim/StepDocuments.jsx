import { useState } from 'react'
import { CAR_DOCUMENT_TYPES, CLAIM_DOCUMENT_TYPE_LABELS } from '../../../api/enums'
import { PlusIcon } from '../../../components/icons'

// A home claim passes its own document types and hint (LOB Phase 4b).
export default function StepDocuments({
  attachments,
  onAdd,
  onRemove,
  uploading,
  documentTypes = CAR_DOCUMENT_TYPES,
  hint = 'Optional. Attach a police report, damage photos, or a repair estimate if you have them.',
}) {
  const [adding, setAdding] = useState(false)
  const [documentType, setDocumentType] = useState(3)
  const [file, setFile] = useState(null)
  const [error, setError] = useState(null)

  function handleAdd() {
    if (!file) {
      return
    }
    setError(null)
    onAdd({ documentType, file })
      .then(() => {
        setFile(null)
        setDocumentType(3)
        setAdding(false)
      })
      .catch((err) => setError(err.message))
  }

  return (
    <div>
      <div className="report-claim-block-heading-row">
        <h3 className="report-claim-question">Documents</h3>
        <button type="button" className="report-claim-add-doc-btn" onClick={() => setAdding((prev) => !prev)}>
          <PlusIcon />
          {adding ? 'Cancel' : 'Add Document'}
        </button>
      </div>
      <p className="page-subtext">{hint}</p>

      {attachments.length === 0 ? (
        <p className="page-subtext">No documents added yet.</p>
      ) : (
        <ul className="report-claim-document-list">
          {attachments.map((attachment) => (
            <li key={attachment.id} className="report-claim-document-row">
              <span>{attachment.fileName}</span>
              <span className="page-subtext">{CLAIM_DOCUMENT_TYPE_LABELS[attachment.documentType]}</span>
              <button type="button" className="report-claim-remove-btn" onClick={() => onRemove(attachment.id)}>
                Remove
              </button>
            </li>
          ))}
        </ul>
      )}

      {adding && (
        <div className="report-claim-add-document-form">
          {error && <p className="error-text">{error}</p>}
          <label>
            Document Type
            <select value={documentType} onChange={(e) => setDocumentType(Number(e.target.value))}>
              {documentTypes.map(({ value, label }) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          <label>
            File (.jpg, .jpeg, .png, .pdf — up to 5 MB)
            <input
              type="file"
              accept=".jpg,.jpeg,.png,.pdf"
              onChange={(e) => setFile(e.target.files[0] ?? null)}
            />
          </label>
          <button type="button" className="button-secondary" onClick={handleAdd} disabled={!file || uploading}>
            {uploading ? 'Uploading...' : 'Add'}
          </button>
        </div>
      )}
    </div>
  )
}
