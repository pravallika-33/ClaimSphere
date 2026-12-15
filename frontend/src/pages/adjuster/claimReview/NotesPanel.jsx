import { useState } from 'react'
import { apiFetch } from '../../../api/apiClient'

function formatTimestamp(iso) {
  return new Date(iso).toLocaleString('en-US', { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
}

// Internal notes for adjusters and admins; never shown to the customer.
export default function NotesPanel({ claim, notes, reload }) {
  const [text, setText] = useState('')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState(null)

  // Newest first, matching the activity feed.
  const sorted = [...notes].sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt))

  function handleAdd(event) {
    event.preventDefault()
    setError(null)
    setSaving(true)
    apiFetch('/claimnotes', { method: 'POST', body: JSON.stringify({ claimId: claim.id, text: text.trim() }) })
      .then(() => {
        setText('')
        return reload()
      })
      .catch((err) => setError(err.message))
      .finally(() => setSaving(false))
  }

  return (
    <>
      <p className="cs-label">Internal notes</p>
      {sorted.map((note) => (
        <div className="cs-note" key={note.id}>
          <b>{note.employee ? `${note.employee.firstName} ${note.employee.lastName}` : 'Adjuster'}</b>{' '}
          <small>· {formatTimestamp(note.createdAt)}</small>
          <div>{note.text}</div>
        </div>
      ))}
      <form onSubmit={handleAdd}>
        <textarea
          className="cs-textarea"
          value={text}
          onChange={(e) => setText(e.target.value)}
          aria-label="Add internal note"
          placeholder="Add a note (never shown to the customer)"
        />
        {error && <p className="error-text">{error}</p>}
        <div className="cs-row" style={{ marginTop: 8 }}>
          <button type="submit" className="cs-btn cs-btn-ghost" disabled={saving || !text.trim()}>
            {saving ? 'Saving…' : 'Add note'}
          </button>
        </div>
      </form>
    </>
  )
}
