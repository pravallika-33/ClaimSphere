import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { apiFetch } from '../../../api/apiClient'
import { CLAIM_DOCUMENT_TYPE } from '../../../api/enums'
import useEscapeToClose from '../../../utils/useEscapeToClose'
import './SmartIntake.css'

// Report a claim from documents (smart intake). The server reads the documents and decides
// every detail, its source and status (api/claimdrafts/{id}/intake); this component only
// shows that list and sends the customer's answers. Steps: upload → check → confirm.

// Same order as the backend IntakeFieldStatus enum.
const STATUS = { VERIFIED: 0, FROM_CUSTOMER: 1, MISSING: 2, CONFLICT: 3, PLEASE_CHECK: 4 }
const isOpen = (field) => field.status >= STATUS.MISSING
// DocumentAnalysisStatus: Completed = 2, Failed = 4.
const READ_DONE = 2
const READ_FAILED = 4

const DOCUMENT_FIELDS = ['estimate', 'photos', 'policeReport']
const NOT_EDITABLE = new Set(['policy', 'otherParty', 'description', ...DOCUMENT_FIELDS])

const DOCUMENT_ROWS = [
  {
    key: 'estimate',
    type: CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE,
    title: 'Repair estimate',
    hint: 'PDF or photo · from your body shop',
    help: 'It names your car, the damage and the cost.',
    accept: '.pdf,.jpg,.jpeg,.png',
    choices: [['Pending', "I don't have it yet"]],
    later: "You can submit now. Your claim can't be decided until the estimate arrives.",
  },
  {
    key: 'photos',
    type: CLAIM_DOCUMENT_TYPE.DAMAGE_PHOTO,
    title: 'Damage photos',
    hint: 'JPG or PNG · one or more',
    help: 'Photos straight from your phone keep the date and place they were taken.',
    accept: '.jpg,.jpeg,.png',
    multiple: true,
    choices: [
      ['Pending', "I can't take them now"],
      ['NotAvailable', 'Not possible (car stolen)'],
    ],
    later: 'You can submit now. Add photos from your claim page when you can.',
  },
  {
    key: 'policeReport',
    type: CLAIM_DOCUMENT_TYPE.POLICE_REPORT,
    title: 'Police report',
    hint: 'PDF · if one was made',
    help: '',
    accept: '.pdf,.jpg,.jpeg,.png',
    choices: [
      ['Pending', "I don't have it yet"],
      ['NotAvailable', 'No report was made'],
    ],
    later: 'You can submit now. Upload it from your claim page when it arrives; we compare it with your answers.',
  },
]

function Stepper({ current }) {
  const names = ['Upload documents', 'Check the details', 'Confirm and submit']
  return (
    <ol className="report-claim-stepper">
      {names.map((name, i) => (
        <li
          key={name}
          className={`report-claim-step ${i < current ? 'report-claim-step-done' : ''} ${i === current ? 'report-claim-step-current' : ''}`}
        >
          <span className="report-claim-step-circle">{i < current ? '✓' : ''}</span>
          <span className="report-claim-step-label">{name}</span>
        </li>
      ))}
    </ol>
  )
}

function StatusPill({ field }) {
  if (field.status === STATUS.VERIFIED) return <span className="si-pill si-pill-ok">Verified</span>
  if (field.status === STATUS.FROM_CUSTOMER) return <span className="si-pill si-pill-you">From you</span>
  if (field.status === STATUS.CONFLICT) return <span className="si-pill si-pill-warn">Documents disagree</span>
  if (field.status === STATUS.PLEASE_CHECK) return <span className="si-pill si-pill-warn">Please check</span>
  return <span className="si-pill si-pill-miss">Not in your documents</span>
}

// The input for one detail, shaped by its kind. Text-like inputs commit on Save / Enter / blur.
function FieldInput({ field, onAnswer, busy }) {
  const [text, setText] = useState(field.value ?? '')
  const commit = () => {
    const value = text.trim()
    if (value && value !== field.value) onAnswer(field.id, value)
  }

  if (field.input === 'choice') {
    return (
      <div className="si-options">
        {(field.options ?? []).map((option) => (
          <label key={option.value} className={`si-option ${field.value === option.value ? 'si-option-selected' : ''}`}>
            <input
              type="radio"
              name={`si-${field.id}`}
              checked={field.value === option.value}
              disabled={busy}
              onChange={() => onAnswer(field.id, option.value)}
            />
            <span>
              <strong>{option.label}</strong>
              {option.source && <small>{option.source}</small>}
            </span>
          </label>
        ))}
      </div>
    )
  }

  if (field.input === 'yesno') {
    return (
      <div className="si-seg">
        {[
          ['true', 'Yes'],
          ['false', 'No'],
        ].map(([value, label]) => (
          <button
            key={value}
            type="button"
            className={field.value === value && !isOpen(field) ? 'si-seg-selected' : ''}
            disabled={busy}
            onClick={() => onAnswer(field.id, value)}
          >
            {label}
          </button>
        ))}
      </div>
    )
  }

  const type = field.input === 'date' ? 'date' : field.input === 'time' ? 'time' : 'text'
  const props =
    field.input === 'zip'
      ? { inputMode: 'numeric', maxLength: 5, placeholder: '5 digits' }
      : field.input === 'state'
        ? { maxLength: 2, placeholder: 'e.g. NJ' }
        : {}
  return (
    <div className="si-input-row">
      <input
        type={type}
        value={text}
        aria-label={field.label}
        disabled={busy}
        onChange={(e) => setText(e.target.value)}
        onBlur={commit}
        onKeyDown={(e) => e.key === 'Enter' && commit()}
        {...props}
      />
      <button type="button" className="button-secondary si-small" onClick={commit} disabled={busy || !text.trim()}>
        Save
      </button>
    </div>
  )
}

function Question({ field, onAnswer, busy }) {
  return (
    <div className={`si-ask ${field.status === STATUS.MISSING ? '' : 'si-ask-warn'}`}>
      <div className="si-ask-head">
        <strong>{field.label}</strong>
        <StatusPill field={field} />
      </div>
      {field.help && <p className="si-help">{field.help}</p>}
      <FieldInput key={`${field.id}-${field.value}`} field={field} onAnswer={onAnswer} busy={busy} />
      {field.suggestion && (
        <div className="si-suggest">
          <button type="button" className="si-link" disabled={busy} onClick={() => onAnswer(field.id, field.suggestion)}>
            Use {field.suggestionDisplay ?? field.suggestion}
          </button>
          <span> · {field.suggestionSource?.toLowerCase()}</span>
        </div>
      )}
    </div>
  )
}

function DetailRow({ field, onAnswer, busy }) {
  const [editing, setEditing] = useState(false)
  const editable = field.input !== 'none' && !NOT_EDITABLE.has(field.id)
  return (
    <div className="si-row">
      <div className="si-row-label">{field.label}</div>
      <div className="si-row-value">
        {editing ? (
          <FieldInput
            field={{ ...field, value: field.value }}
            busy={busy}
            onAnswer={(id, value) => {
              setEditing(false)
              onAnswer(id, value)
            }}
          />
        ) : (
          <>
            <span className="si-value">{field.display}</span>
            <span className="si-meta">
              {field.source && <span className="si-source">{field.source}</span>}
              <StatusPill field={field} />
              {editable && (
                <button type="button" className="si-link" onClick={() => setEditing(true)}>
                  Change
                </button>
              )}
              {field.status === STATUS.FROM_CUSTOMER && field.originalValue != null && field.source === 'Changed by you' && (
                <button type="button" className="si-link" disabled={busy} onClick={() => onAnswer(field.id, null)}>
                  Use the document&apos;s value
                </button>
              )}
            </span>
          </>
        )}
      </div>
    </div>
  )
}

export default function SmartIntake({ draftId: initialDraftId, onClose, onUseForm }) {
  const navigate = useNavigate()
  const [draftId, setDraftId] = useState(initialDraftId ?? null)
  const [intake, setIntake] = useState(null)
  const [step, setStep] = useState(0)
  const [reading, setReading] = useState({}) // document id → true while being read
  const [uploading, setUploading] = useState(null) // row key while uploading
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)
  const [descEditing, setDescEditing] = useState(false)
  const [descText, setDescText] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [submitted, setSubmitted] = useState(null)
  const [closeStep, setCloseStep] = useState(null)
  const fileInputs = useRef({})
  const started = useRef(false)

  const load = useCallback((id) => apiFetch(`/claimdrafts/${id}/intake`).then(setIntake), [])

  // A new draft is marked as document-based by saving an empty set of answers, so Resume
  // reopens this flow rather than the step-by-step form.
  useEffect(() => {
    if (started.current) return
    started.current = true
    if (initialDraftId != null) {
      load(initialDraftId)
        .then(() => setStep(0))
        .catch((err) => setError(err.message))
      return
    }
    apiFetch('/claimdrafts', {
      method: 'POST',
      body: JSON.stringify({
        currentStep: 1,
        ownVehicleDamaged: false,
        otherPropertyDamaged: false,
        otherPersonInjured: false,
        neededTowingOrRental: false,
      }),
    })
      .then(async (draft) => {
        setDraftId(draft.id)
        setIntake(await apiFetch(`/claimdrafts/${draft.id}/intake`, { method: 'PUT', body: JSON.stringify({ answers: {} }) }))
      })
      .catch((err) => setError(err.message || "Your claim couldn't be started."))
  }, [initialDraftId, load])

  const field = (id) => intake?.fields.find((f) => f.id === id)

  const startRead = useCallback(
    (id, documentId) => {
      setReading((prev) => ({ ...prev, [documentId]: true }))
      apiFetch(`/claimdrafts/${id}/documents/${documentId}/read`, { method: 'POST' })
        .catch((err) => setError(err.message))
        .finally(() => {
          setReading((prev) => ({ ...prev, [documentId]: false }))
          load(id).catch(() => {})
        })
    },
    [load],
  )

  // Documents uploaded but never read (e.g. the window was closed mid-upload) are read now.
  useEffect(() => {
    if (draftId == null || !intake) return
    intake.documents
      .filter((d) => d.readStatus == null && reading[d.id] === undefined)
      .forEach((d) => startRead(draftId, d.id))
  }, [draftId, intake, reading, startRead])

  async function answer(id, value) {
    setBusy(true)
    setError(null)
    try {
      setIntake(await apiFetch(`/claimdrafts/${draftId}/intake`, { method: 'PUT', body: JSON.stringify({ answers: { [id]: value } }) }))
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  async function upload(row, files) {
    if (!files?.length || draftId == null) return
    setUploading(row.key)
    setError(null)
    try {
      for (const file of files) {
        const form = new FormData()
        form.append('DocumentType', row.type)
        form.append('File', file)
        const document = await apiFetch(`/claimdrafts/${draftId}/documents`, { method: 'POST', body: form })
        startRead(draftId, document.id)
        await load(draftId)
      }
    } catch (err) {
      setError(err.message)
    } finally {
      setUploading(null)
      if (fileInputs.current[row.key]) fileInputs.current[row.key].value = ''
    }
  }

  async function removeDocument(id) {
    setBusy(true)
    try {
      await apiFetch(`/claimdrafts/${draftId}/documents/${id}`, { method: 'DELETE' })
      await load(draftId)
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  async function submit() {
    setBusy(true)
    setError(null)
    try {
      setSubmitted(await apiFetch(`/claimdrafts/${draftId}/intake/submit`, { method: 'POST', body: JSON.stringify({ confirmed: true }) }))
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  async function discard() {
    setBusy(true)
    try {
      if (draftId != null) await apiFetch(`/claimdrafts/${draftId}`, { method: 'DELETE' })
    } catch {
      // Already gone.
    }
    onClose()
  }

  const documents = intake?.documents ?? []
  const anyReading = Object.values(reading).some(Boolean)
  const noneRead = documents.length > 0 && !anyReading && !documents.some((d) => d.readStatus === READ_DONE)

  // Esc does what the × does (asks first once documents are uploaded); off once the claim is submitted.
  useEscapeToClose(() => (documents.length === 0 ? discard() : setCloseStep('ask')), !submitted && !busy)

  // ---------------------------------------------------------------- submitted
  if (submitted) {
    const pending = (submitted.pendingDocuments ?? []).filter((p) => !p.receivedAt)
    const names = { 0: 'police report', 1: 'damage photos', 2: 'repair estimate' }
    return (
      <div className="report-claim-backdrop">
        <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card report-claim-success">
          <h2 className="text-h2">Claim Submitted Successfully</h2>
          <p className="report-claim-success-number">Claim #{submitted.claimNumber}</p>
          <p className="page-subtext">Your documents are attached. An adjuster will review your claim.</p>
          {pending.length > 0 && (
            <div className="si-notice si-notice-info">
              Still to come:{' '}
              {pending
                .map((p) => `${names[p.documentType]} (by ${new Date(p.dueAt).toLocaleDateString([], { day: 'numeric', month: 'short' })})`)
                .join(', ')}
              . Upload {pending.length > 1 ? 'them' : 'it'} from your claim page. Your claim can&apos;t be decided until then.
            </div>
          )}
          <div className="report-claim-success-actions">
            <button
              type="button"
              onClick={() => {
                onClose({ submitted: true })
                navigate(`/customer/claims/${submitted.id}`)
              }}
            >
              View Claim
            </button>
            <button
              type="button"
              className="button-secondary"
              onClick={() => {
                onClose({ submitted: true })
                navigate('/customer')
              }}
            >
              Back to Dashboard
            </button>
          </div>
        </div>
      </div>
    )
  }

  // ---------------------------------------------------------------- frame
  return (
    <div className="report-claim-backdrop">
      <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card si-modal" onClick={(event) => event.stopPropagation()}>
        <button
          type="button"
          className="report-claim-close"
          aria-label="Close"
          onClick={() => (documents.length === 0 ? discard() : setCloseStep('ask'))}
        >
          &times;
        </button>
        <h2 className="text-h2">Report a Claim</h2>
        <Stepper current={step} />

        {closeStep ? (
          <div className="report-claim-leave">
            <div className="report-claim-leave-panel">
              <h3 className="report-claim-leave-title">
                {closeStep === 'confirmDiscard' ? 'Discard this claim?' : 'Leave this claim for now?'}
              </h3>
              <p className="report-claim-leave-text">
                {closeStep === 'confirmDiscard'
                  ? "This deletes your answers and uploaded files. This can't be undone."
                  : `Your answers and ${documents.length} uploaded ${documents.length === 1 ? 'file are' : 'files are'} saved. You can finish this claim any time from your Dashboard.`}
              </p>
            </div>
            <div className="report-claim-leave-actions">
              {closeStep === 'confirmDiscard' ? (
                <>
                  <button type="button" className="button-danger" onClick={discard} disabled={busy}>
                    {busy ? 'Discarding...' : 'Yes, discard'}
                  </button>
                  <button type="button" className="button-secondary" onClick={() => setCloseStep('ask')}>
                    Cancel
                  </button>
                </>
              ) : (
                <>
                  <button type="button" onClick={() => onClose()}>
                    Save and finish later
                  </button>
                  <button type="button" className="button-secondary" onClick={() => setCloseStep(null)}>
                    Keep editing
                  </button>
                  <span className="report-claim-leave-spacer" />
                  <button type="button" className="report-claim-leave-discard" onClick={() => setCloseStep('confirmDiscard')}>
                    Discard claim
                  </button>
                </>
              )}
            </div>
          </div>
        ) : !intake ? (
          <div className="report-claim-body">
            {error ? <p className="error-text">{error}</p> : <p className="page-subtext">Getting things ready...</p>}
          </div>
        ) : (
          <>
            <div className="report-claim-body">
              {error && (
                <p className="error-text" role="alert">
                  {error}
                </p>
              )}
              {step === 0 && renderUpload()}
              {step === 1 && renderReview()}
              {step === 2 && renderConfirm()}
            </div>
            {renderFooter()}
          </>
        )}
      </div>
    </div>
  )

  // ---------------------------------------------------------------- step 1: upload
  function renderUpload() {
    const rowsDone = DOCUMENT_ROWS.every(
      (row) => documents.some((d) => d.documentType === row.type) || (field(row.key) && !isOpen(field(row.key))),
    )
    const nothingUploaded = documents.length === 0 && DOCUMENT_ROWS.every((row) => field(row.key)?.value)
    return (
      <>
        <p className="report-claim-question">Upload your documents</p>
        <p className="page-subtext">
          We read them and fill in your claim. Upload what you have now; anything missing can be added after you submit.
        </p>
        {DOCUMENT_ROWS.map((row) => {
          const rowDocs = documents.filter((d) => d.documentType === row.type)
          const choice = field(row.key)?.status === STATUS.FROM_CUSTOMER ? field(row.key)?.value : null
          return (
            <div key={row.key} className="si-doc">
              <div className="si-doc-head">
                <span className="si-doc-title">
                  {row.title} <small>{row.hint}</small>
                </span>
                <button
                  type="button"
                  className="button-secondary si-small"
                  disabled={uploading != null || busy}
                  onClick={() => fileInputs.current[row.key]?.click()}
                >
                  {uploading === row.key ? 'Uploading...' : rowDocs.length && !row.multiple ? 'Replace' : 'Add file'}
                </button>
                <input
                  ref={(el) => (fileInputs.current[row.key] = el)}
                  type="file"
                  hidden
                  accept={row.accept}
                  multiple={Boolean(row.multiple)}
                  onChange={(e) => upload(row, Array.from(e.target.files ?? []))}
                />
              </div>
              {row.help && <p className="si-help">{row.help}</p>}
              {rowDocs.length > 0 ? (
                <ul className="si-files">
                  {rowDocs.map((d) => (
                    <li key={d.id}>
                      <span className="si-file">{d.fileName}</span>
                      <span className="si-read">
                        {reading[d.id] ? (
                          <>
                            <span className="si-spin" /> Reading…
                          </>
                        ) : d.readStatus === READ_FAILED || d.readStatus == null ? (
                          <span className="si-read-failed">{d.readError ?? "Couldn't be read. You'll answer the questions yourself."}</span>
                        ) : (
                          <span className="si-read-ok">✓ Read</span>
                        )}
                      </span>
                      <button type="button" className="si-link" onClick={() => removeDocument(d.id)} disabled={busy}>
                        Remove
                      </button>
                    </li>
                  ))}
                </ul>
              ) : (
                <div className="si-seg">
                  {row.choices.map(([value, label]) => (
                    <button
                      key={value}
                      type="button"
                      className={choice === value ? 'si-seg-selected' : ''}
                      disabled={busy}
                      onClick={() => answer(row.key, choice === value ? null : value)}
                    >
                      {label}
                    </button>
                  ))}
                </div>
              )}
              {!rowDocs.length && choice === 'Pending' && <p className="si-help">{row.later}</p>}
            </div>
          )
        })}
        {nothingUploaded && (
          <div className="si-notice si-notice-warn">
            Upload at least one document so we have something to read. If you have nothing yet,{' '}
            <button type="button" className="si-link" onClick={onUseForm}>
              fill in the form yourself
            </button>
            .
          </div>
        )}
        {noneRead && (
          <div className="si-notice si-notice-info">
            We couldn&apos;t read your documents right now. They&apos;re still attached; you&apos;ll answer the questions yourself on the
            next step.
          </div>
        )}
        {!rowsDone && !nothingUploaded && (
          <p className="si-help">For each document, add a file or tell us you don&apos;t have it.</p>
        )}
      </>
    )
  }

  // ---------------------------------------------------------------- step 2: check the details
  function renderReview() {
    const fields = intake.fields
    const open = fields.filter((f) => isOpen(f) && !DOCUMENT_FIELDS.includes(f.id))
    const verified = fields.filter((f) => f.status === STATUS.VERIFIED && f.id !== 'description').length
    const description = field('description')
    const groups = [...new Set(fields.map((f) => f.group))]
    return (
      <>
        <p className="report-claim-question">
          {open.length ? `${open.length} detail${open.length > 1 ? 's' : ''} need${open.length > 1 ? '' : 's'} you` : 'Everything is filled in'}
        </p>
        <div className="si-pills">
          <span className="si-pill si-pill-ok">{verified} filled from your documents</span>
          {open.filter((f) => f.status === STATUS.MISSING).length > 0 && (
            <span className="si-pill si-pill-miss">{open.filter((f) => f.status === STATUS.MISSING).length} not in your documents</span>
          )}
          {open.filter((f) => f.status !== STATUS.MISSING).length > 0 && (
            <span className="si-pill si-pill-warn">{open.filter((f) => f.status !== STATUS.MISSING).length} to check</span>
          )}
        </div>

        {open.length > 0 && (
          <>
            <p className="si-label">Needs your answer</p>
            <div className="si-asks">
              {open.map((f) => (
                <Question key={f.id} field={f} onAnswer={answer} busy={busy} />
              ))}
            </div>
          </>
        )}

        {description && (
          <>
            <p className="si-label">Description</p>
            <div className="si-desc">
              {descEditing ? (
                <>
                  <textarea value={descText} onChange={(e) => setDescText(e.target.value)} rows={4} aria-label="Description" />
                  <div className="si-desc-actions">
                    <button
                      type="button"
                      className="si-small"
                      disabled={busy || !descText.trim()}
                      onClick={() => {
                        setDescEditing(false)
                        answer('description', descText.trim())
                      }}
                    >
                      Save
                    </button>
                    <button type="button" className="button-secondary si-small" onClick={() => setDescEditing(false)}>
                      Cancel
                    </button>
                  </div>
                </>
              ) : (
                <>
                  <p>{description.value}</p>
                  <div className="si-desc-actions">
                    <span className={`si-pill ${description.status === STATUS.FROM_CUSTOMER ? 'si-pill-you' : 'si-pill-ok'}`}>
                      {description.source}
                    </span>
                    <button
                      type="button"
                      className="si-link"
                      onClick={() => {
                        setDescText(description.value ?? '')
                        setDescEditing(true)
                      }}
                    >
                      Edit
                    </button>
                    {description.status === STATUS.FROM_CUSTOMER && (
                      <button type="button" className="si-link" onClick={() => answer('description', null)} disabled={busy}>
                        Use the written-for-you version
                      </button>
                    )}
                  </div>
                </>
              )}
            </div>
          </>
        )}

        {groups.map((group) => {
          const rows = fields.filter((f) => f.group === group && !isOpen(f) && f.id !== 'description')
          return rows.length ? (
            <div key={group}>
              <p className="si-label">{group}</p>
              <div className="si-rows">
                {rows.map((f) => (
                  <DetailRow key={`${f.id}-${f.value}`} field={f} onAnswer={answer} busy={busy} />
                ))}
              </div>
            </div>
          ) : null
        })}

        {intake.eligibility?.length > 0 && (
          <ul className="si-checks" aria-label="Can this claim go ahead">
            {intake.eligibility.map((c) => (
              <li key={c.label} className={c.passed ? 'si-check-ok' : 'si-check-no'}>
                <span aria-hidden="true">{c.passed ? '✓' : '✕'}</span>
                <span>
                  {c.label}
                  {!c.passed && c.message && <small>{c.message}</small>}
                </span>
              </li>
            ))}
          </ul>
        )}
        {intake.coverage.length > 0 && (
          <div className="si-cover">
            <strong>Covered under</strong> {intake.coverage.join(' · ')}
          </div>
        )}
        {intake.blockers.length > 0 && <div className="si-notice si-notice-warn">{intake.blockers[0]}</div>}
      </>
    )
  }

  // ---------------------------------------------------------------- step 3: confirm
  function renderConfirm() {
    const d = (id) => field(id)?.display ?? '—'
    const location = ['street', 'city', 'state', 'zip'].map((id) => field(id)?.display).filter(Boolean)
    const pending = DOCUMENT_FIELDS.filter((id) => field(id)?.value === 'Pending').map((id) => field(id).label.toLowerCase())
    const conflicts = intake.fields.filter((f) => f.source?.startsWith('You chose this')).length
    const changed = intake.fields.filter((f) => f.source === 'Changed by you').length
    return (
      <>
        <p className="report-claim-question">Confirm and submit</p>
        <p className="page-subtext">A last look at the essentials. Go back to change anything.</p>
        <dl className="si-summary">
          <dt>Vehicle</dt>
          <dd>{d('vehicle')}</dd>
          <dt>What happened</dt>
          <dd>
            {d('incidentType')} · {d('damagedArea')}
          </dd>
          <dt>When</dt>
          <dd>
            {d('incidentDate')}, {d('incidentTime')}
          </dd>
          <dt>Where</dt>
          <dd>{location.join(', ')}</dd>
          <dt>Covered under</dt>
          <dd>{intake.coverage.join(' · ') || '—'}</dd>
          <dt>Repair estimate</dt>
          <dd>{d('estimate')}</dd>
          <dt>Damage photos</dt>
          <dd>{d('photos')}</dd>
          <dt>Police report</dt>
          <dd>{d('policeReport')}</dd>
        </dl>
        {pending.length > 0 && (
          <div className="si-notice si-notice-info">
            Still to come: {pending.join(', ')}. You&apos;ll see a reminder on your dashboard; your claim can&apos;t be decided
            until {pending.length > 1 ? 'they arrive' : 'it arrives'}.
          </div>
        )}
        {conflicts > 0 && (
          <div className="si-notice si-notice-warn">
            Your documents disagreed on {conflicts} detail{conflicts > 1 ? 's' : ''}. Your adjuster will see both versions and your
            choice, and may ask you about it.
          </div>
        )}
        {changed > 0 && (
          <div className="si-notice si-notice-info">
            You changed {changed} detail{changed > 1 ? 's' : ''} we read from your documents. Your adjuster sees the original and your
            change.
          </div>
        )}
        <label className="si-confirm">
          <input type="checkbox" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
          <span>
            <strong>I confirm these details are accurate to the best of my knowledge.</strong>
            <br />
            <span className="page-subtext">Giving false information on a claim can lead to it being denied.</span>
          </span>
        </label>
      </>
    )
  }

  function renderFooter() {
    const rowsDone = DOCUMENT_ROWS.every(
      (row) => documents.some((d) => d.documentType === row.type) || (field(row.key) && !isOpen(field(row.key))),
    )
    const openCount = intake.fields.filter((f) => isOpen(f)).length
    return (
      <div className="report-claim-footer">
        {step > 0 ? (
          <button type="button" className="button-secondary" onClick={() => setStep(step - 1)} disabled={busy}>
            Back
          </button>
        ) : (
          <button type="button" className="si-link" onClick={onUseForm}>
            Fill in the form myself instead
          </button>
        )}
        {step === 0 && (
          <button type="button" onClick={() => setStep(1)} disabled={documents.length === 0 || anyReading || !rowsDone || uploading != null}>
            {anyReading ? 'Reading your documents…' : 'Check the details'}
          </button>
        )}
        {step === 1 && (
          <button type="button" onClick={() => setStep(2)} disabled={busy || openCount > 0 || intake.blockers.length > 0}>
            {openCount > 0 ? `Answer ${openCount} more to continue` : 'Continue'}
          </button>
        )}
        {step === 2 && (
          <button type="button" onClick={submit} disabled={busy || !confirmed || !intake.readyToSubmit}>
            {busy ? 'Submitting...' : 'Submit Claim'}
          </button>
        )}
      </div>
    )
  }
}
