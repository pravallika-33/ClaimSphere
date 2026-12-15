import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { apiFetch } from '../../../api/apiClient'
import { useAuth } from '../../../context/AuthContext'
import useEscapeToClose from '../../../utils/useEscapeToClose'
import {
  CLAIM_DOCUMENT_TYPE,
  HOME_DOCUMENT_TYPES,
  HOME_FACTS,
  INCIDENT_FACTS,
  INCIDENT_TYPE_FIRE,
  INCIDENT_TYPE_LABELS,
  NO_HOME_FACTS,
  NO_INCIDENT_FACTS,
  formatHome,
  formatVehicle,
  policyVehicles,
} from '../../../api/enums'
import { isStateCode } from '../../../utils/usStates'
import Stepper from './Stepper'
import StepVehiclePolicy from './StepVehiclePolicy'
import StepIncident from './StepIncident'
import StepWhatHappened from './StepWhatHappened'
import StepDetails from './StepDetails'
import StepDocuments from './StepDocuments'
import StepHomeIncident from './StepHomeIncident'
import StepHomeDetails from './StepHomeDetails'
import StepReview from './StepReview'
import SmartIntake from './SmartIntake'
import './ReportClaimModal.css'

// A home claim's own answers (LOB Phase 4b), saved with the draft as `home`.
const NO_HOME_ANSWERS = {
  ...NO_HOME_FACTS,
  stayedElsewhereSince: '',
  safeToLiveIn: null,
  fireDepartmentCalled: false,
  fireReportNumber: '',
  fireReportPending: false,
}
const POLICE_REPORT_NOT_AVAILABLE = 2

// resumeOnOpen: opened from an "Unfinished claim" Resume button, so load the saved draft
// straight away instead of asking "Resume or start over?".
export default function ReportClaimModal({ onClose, resumeOnOpen = false }) {
  const { user } = useAuth()
  const navigate = useNavigate()

  const [step, setStep] = useState(1)
  // null (asking how to report), 'form' (step-by-step) or 'documents' (smart intake).
  const [mode, setMode] = useState(null)
  const [intakeDraftId, setIntakeDraftId] = useState(null)

  const [policies, setPolicies] = useState([])
  const [policiesLoading, setPoliciesLoading] = useState(true)
  const [selectedPolicyId, setSelectedPolicyId] = useState(null)
  const [selectedVehicleId, setSelectedVehicleId] = useState(null)

  const [incidentType, setIncidentType] = useState('')
  const [incidentDate, setIncidentDate] = useState('')
  const [incidentTime, setIncidentTime] = useState('')
  const [address, setAddress] = useState({ street: '', city: '', state: '', zip: '' })
  const [dateCheck, setDateCheck] = useState(null)

  const [facts, setFacts] = useState(NO_INCIDENT_FACTS)
  // True when the claim is for the home on a Homeowners policy instead of a vehicle.
  const [forHome, setForHome] = useState(false)
  const [homeAnswers, setHomeAnswers] = useState(NO_HOME_ANSWERS)
  const [eligibility, setEligibility] = useState(null)
  const [eligibilityLoading, setEligibilityLoading] = useState(false)

  const [description, setDescription] = useState('')
  const [estimatedLossAmount, setEstimatedLossAmount] = useState('')
  const [policeReportStatus, setPoliceReportStatus] = useState(0)

  const [attachments, setAttachments] = useState([])
  const [uploadingDocument, setUploadingDocument] = useState(false)

  const [submitting, setSubmitting] = useState(false)
  const [submitError, setSubmitError] = useState(null)
  const [submittedClaim, setSubmittedClaim] = useState(null)

  // Draft (resume) state
  const [draftId, setDraftId] = useState(null)
  const [draftCheckDone, setDraftCheckDone] = useState(false)
  const [pendingDraft, setPendingDraft] = useState(null)
  const [showResumePrompt, setShowResumePrompt] = useState(false)
  const [discardingDraft, setDiscardingDraft] = useState(false)
  // Set when creating the draft fails; the customer can retry instead of silently
  // continuing with nothing saved behind the form.
  const [draftError, setDraftError] = useState(null)
  const autosaveTimer = useRef(null)
  // The in-flight "create draft" request, so closing can wait for its id instead of racing it.
  const draftCreation = useRef(null)

  // Close panel: null (form showing), 'ask' (save / keep editing / discard) or 'confirmDiscard'.
  const [closeStep, setCloseStep] = useState(null)
  const [closing, setClosing] = useState(false)
  const [closeError, setCloseError] = useState(null)

  const selectedPolicy = policies.find((p) => p.id === selectedPolicyId)
  const selectedVehicle = policyVehicles(selectedPolicy).find((v) => v.id === selectedVehicleId)
  const anyFact = forHome ? HOME_FACTS.some(({ field }) => homeAnswers[field]) : INCIDENT_FACTS.some(({ field }) => facts[field])
  // Only the ticked items change the eligibility check, not typing a report number.
  const homeFactsKey = HOME_FACTS.map(({ field }) => (homeAnswers[field] ? 1 : 0)).join('')

  useEffect(() => {
    if (user?.customerId == null) {
      return
    }
    setPoliciesLoading(true)
    apiFetch('/policies')
      // Stage 6: active policies, and ended ones still open for claims (up to 12 months after they ended).
      .then((data) => setPolicies(data.filter((policy) => policy.canReportClaims)))
      .catch(() => setPolicies([]))
      .finally(() => setPoliciesLoading(false))
  }, [user?.customerId])

  // Check once for an existing unfinished draft to offer resuming. A stale response (the
  // effect re-running, e.g. React StrictMode in development) is ignored so it can't reopen
  // the prompt after the customer has already chosen Resume or Start Over.
  useEffect(() => {
    if (user?.customerId == null) {
      return
    }
    let cancelled = false
    apiFetch('/claimdrafts/mine')
      .then((draft) => {
        if (cancelled) return
        if (resumeOnOpen) {
          openDraft(draft)
        } else {
          setPendingDraft(draft)
          setShowResumePrompt(true)
        }
      })
      .catch(() => {})
      .finally(() => {
        if (!cancelled) setDraftCheckDone(true)
      })
    return () => {
      cancelled = true
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [user?.customerId])

  // Create the draft as soon as the customer makes their first real choice.
  useEffect(() => {
    if (!draftCheckDone || showResumePrompt || selectedPolicyId == null || draftId != null || draftError != null) {
      return
    }
    const creation = apiFetch('/claimdrafts', { method: 'POST', body: JSON.stringify(draftPayload()) }).then((draft) => {
      setDraftId(draft.id)
      return draft.id
    })
    draftCreation.current = creation
    creation.catch((err) => setDraftError(err.message || 'Your progress could not be saved.'))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [draftCheckDone, showResumePrompt, selectedPolicyId, draftId, draftError])

  // Debounced autosave of everything else, once the draft exists.
  useEffect(() => {
    if (draftId == null) {
      return
    }
    clearTimeout(autosaveTimer.current)
    autosaveTimer.current = setTimeout(() => {
      apiFetch(`/claimdrafts/${draftId}`, { method: 'PUT', body: JSON.stringify(draftPayload()) }).catch(() => {})
    }, 1000)
    return () => clearTimeout(autosaveTimer.current)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [
    draftId,
    selectedPolicyId,
    selectedVehicleId,
    incidentType,
    incidentDate,
    incidentTime,
    address,
    facts,
    homeAnswers,
    description,
    estimatedLossAmount,
    policeReportStatus,
    step,
  ])

  useEffect(() => {
    if (!selectedPolicyId || !incidentDate) {
      setDateCheck(null)
      return
    }
    let cancelled = false
    apiFetch('/claimeligibility/check-incident-date', {
      method: 'POST',
      body: JSON.stringify({ policyId: selectedPolicyId, incidentDate }),
    })
      .then((result) => {
        if (!cancelled) setDateCheck(result)
      })
      .catch((err) => {
        if (!cancelled) setDateCheck({ eligible: false, message: err.message })
      })
    return () => {
      cancelled = true
    }
  }, [selectedPolicyId, incidentDate])

  useEffect(() => {
    if (!selectedPolicyId || !incidentDate || incidentType === '' || !anyFact) {
      setEligibility(null)
      return
    }
    let cancelled = false
    setEligibilityLoading(true)
    apiFetch('/claimeligibility/check-claim', {
      method: 'POST',
      body: JSON.stringify(
        forHome
          ? {
              policyId: selectedPolicyId,
              incidentDate,
              incidentType: INCIDENT_TYPE_FIRE,
              ...Object.fromEntries(HOME_FACTS.map(({ field }) => [field, homeAnswers[field]])),
            }
          : {
              policyId: selectedPolicyId,
              vehicleId: selectedVehicleId,
              incidentDate,
              incidentType: Number(incidentType),
              ...facts,
            },
      ),
    })
      .then((result) => {
        if (!cancelled) setEligibility(result)
      })
      .catch(() => {
        if (!cancelled) setEligibility(null)
      })
      .finally(() => {
        if (!cancelled) setEligibilityLoading(false)
      })
    return () => {
      cancelled = true
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selectedPolicyId, selectedVehicleId, incidentDate, incidentType, facts, forHome, homeFactsKey])

  function draftPayload() {
    return {
      policyId: selectedPolicyId,
      vehicleId: selectedVehicleId,
      incidentType: incidentType === '' ? null : Number(incidentType),
      incidentTypeLabel: incidentType === '' ? null : INCIDENT_TYPE_LABELS[incidentType],
      incidentDescription: description || null,
      incidentDate: incidentDate || null,
      incidentTime: incidentTime || null,
      street: address.street || null,
      city: address.city || null,
      state: address.state || null,
      zip: address.zip || null,
      ...(forHome ? NO_INCIDENT_FACTS : facts),
      estimatedLossAmount: estimatedLossAmount === '' ? null : Number(estimatedLossAmount),
      policeReportStatus: forHome ? POLICE_REPORT_NOT_AVAILABLE : policeReportStatus,
      currentStep: step,
      home: forHome ? homePayload() : null,
    }
  }

  function homePayload() {
    const number = homeAnswers.fireReportNumber.trim()
    return {
      ...Object.fromEntries(HOME_FACTS.map(({ field }) => [field, homeAnswers[field]])),
      stayedElsewhereSince: homeAnswers.stayedElsewhere && homeAnswers.stayedElsewhereSince ? homeAnswers.stayedElsewhereSince : null,
      safeToLiveIn: homeAnswers.safeToLiveIn,
      fireDepartmentCalled: homeAnswers.fireDepartmentCalled,
      fireReportNumber: homeAnswers.fireDepartmentCalled && number ? number : null,
      fireReportPending: homeAnswers.fireDepartmentCalled && homeAnswers.fireReportPending,
    }
  }

  // A saved claim reopens in the flow it was started in.
  function openDraft(d = pendingDraft) {
    if (d.isIntake) {
      setIntakeDraftId(d.id)
      setMode('documents')
      setShowResumePrompt(false)
    } else {
      resumeDraft(d)
    }
  }

  // From the document flow: nothing uploaded yet → start the form fresh; otherwise the form
  // takes over the same draft, uploaded files included.
  async function switchToForm() {
    const d = await apiFetch('/claimdrafts/mine').catch(() => null)
    if (d && d.documents.length === 0) {
      await apiFetch(`/claimdrafts/${d.id}`, { method: 'DELETE' }).catch(() => {})
      setMode('form')
    } else if (d) {
      resumeDraft(d)
    } else {
      setMode('form')
    }
  }

  function resumeDraft(d = pendingDraft) {
    setMode('form')
    setDraftId(d.id)
    setSelectedPolicyId(d.policyId)
    setSelectedVehicleId(d.vehicleId ?? null)
    setIncidentType(d.incidentType != null ? String(d.incidentType) : '')
    setIncidentDate(d.incidentDate ?? '')
    setIncidentTime(d.incidentTime ?? '')
    setAddress({ street: d.street ?? '', city: d.city ?? '', state: d.state ?? '', zip: d.zip ?? '' })
    setFacts(Object.fromEntries(INCIDENT_FACTS.map(({ field }) => [field, Boolean(d[field])])))
    setForHome(d.home != null)
    setHomeAnswers(
      d.home
        ? {
            ...NO_HOME_ANSWERS,
            ...d.home,
            stayedElsewhereSince: d.home.stayedElsewhereSince ?? '',
            fireReportNumber: d.home.fireReportNumber ?? '',
          }
        : NO_HOME_ANSWERS,
    )
    setDescription(d.incidentDescription ?? '')
    setEstimatedLossAmount(d.estimatedLossAmount != null ? String(d.estimatedLossAmount) : '')
    setPoliceReportStatus(d.policeReportStatus ?? 0)
    setAttachments(d.documents ?? [])
    setStep(d.currentStep ?? 1)
    setShowResumePrompt(false)
  }

  // Wait for the old draft to be deleted before leaving the prompt: the new draft is only
  // created after that, so the two requests can't race each other on the server.
  async function discardDraftAndStartOver() {
    setDiscardingDraft(true)
    try {
      await apiFetch(`/claimdrafts/${pendingDraft.id}`, { method: 'DELETE' })
    } catch {
      // Already gone (or failed to delete) — the server replaces it when the new draft is created.
    }
    setPendingDraft(null)
    setDraftId(null)
    setDiscardingDraft(false)
    setShowResumePrompt(false)
  }

  // Each choice is one insured vehicle on one policy, or the home on a Homeowners policy (no
  // vehicle): a home claim is for fire or smoke at the insured home's address.
  function selectVehicle(policyId, vehicleId) {
    setEligibility(null)
    setSelectedPolicyId(policyId)
    setSelectedVehicleId(vehicleId)
    const home = vehicleId == null ? policies.find((p) => p.id === policyId)?.insuredProperty : null
    if (home) {
      setForHome(true)
      setIncidentType(String(INCIDENT_TYPE_FIRE))
      setAddress({ street: home.street, city: home.city, state: home.state, zip: home.zip })
    } else if (forHome) {
      setForHome(false)
      setIncidentType('')
      setAddress({ street: '', city: '', state: '', zip: '' })
    }
  }

  function updateHomeAnswers(partial) {
    setHomeAnswers((prev) => ({ ...prev, ...partial }))
  }

  function toggleHomeFact(field) {
    setHomeAnswers((prev) => ({ ...prev, [field]: !prev[field] }))
  }

  function toggleFact(field) {
    setFacts((prev) => ({ ...prev, [field]: !prev[field] }))
  }

  function updateAddress(partial) {
    setAddress((prev) => ({ ...prev, ...partial }))
  }

  function isAddressValid() {
    return Boolean(
      /[a-zA-Z]/.test(address.street) &&
        /[a-zA-Z]/.test(address.city) &&
        isStateCode(address.state) &&
        /^\d{5}$/.test(address.zip.trim()),
    )
  }

  function composedLocation() {
    return `${address.street.trim()}, ${address.city.trim()}, ${address.state.trim()} ${address.zip.trim()}`
  }

  function addAttachment({ documentType, file }) {
    if (draftId == null) {
      return Promise.reject(new Error('Select a vehicle/policy first.'))
    }
    setUploadingDocument(true)
    const formData = new FormData()
    formData.append('DocumentType', documentType)
    formData.append('File', file)
    return apiFetch(`/claimdrafts/${draftId}/documents`, { method: 'POST', body: formData })
      .then((doc) => setAttachments((prev) => [...prev, doc]))
      .finally(() => setUploadingDocument(false))
  }

  function removeAttachment(id) {
    if (draftId == null) {
      return
    }
    apiFetch(`/claimdrafts/${draftId}/documents/${id}`, { method: 'DELETE' })
      .then(() => setAttachments((prev) => prev.filter((a) => a.id !== id)))
      .catch(() => {})
  }

  function isStepValid(n) {
    switch (n) {
      case 1:
        if (forHome) {
          return Boolean(
            selectedPolicyId != null &&
              incidentDate &&
              incidentTime &&
              !(dateCheck && !dateCheck.eligible) &&
              anyFact &&
              eligibility?.eligibleToContinue === true &&
              (!homeAnswers.stayedElsewhere || homeAnswers.stayedElsewhereSince) &&
              homeAnswers.safeToLiveIn != null &&
              description.trim() &&
              Number(estimatedLossAmount) > 0,
          )
        }
        return Boolean(
          selectedPolicyId != null &&
            selectedVehicleId != null &&
            incidentType !== '' &&
            incidentDate &&
            incidentTime &&
            isAddressValid() &&
            !(dateCheck && !dateCheck.eligible) &&
            anyFact &&
            eligibility?.eligibleToContinue === true &&
            description.trim() &&
            Number(estimatedLossAmount) > 0,
        )
      default:
        return true
    }
  }

  function handleContinue() {
    if (isStepValid(step)) {
      setStep((prev) => prev + 1)
    }
  }

  function handleBack() {
    setStep((prev) => Math.max(1, prev - 1))
  }

  // Nothing entered yet: just close. Otherwise ask whether to keep the claim for later.
  function handleClose() {
    const hasProgress = step > 1 || selectedPolicyId != null || incidentType !== '' || description.trim() !== ''
    if (!hasProgress) {
      onClose()
      return
    }
    setCloseError(null)
    setCloseStep('ask')
  }

  // The draft's id, waiting for the create request if it hasn't come back yet.
  async function currentDraftId() {
    if (draftId != null) return draftId
    return draftCreation.current ? draftCreation.current.catch(() => null) : null
  }

  // Flush the latest answers (autosave is debounced) so nothing typed in the last second is lost.
  async function saveAndClose() {
    setClosing(true)
    setCloseError(null)
    clearTimeout(autosaveTimer.current)
    try {
      const id = await currentDraftId()
      if (id == null) {
        throw new Error("Your progress couldn't be saved. Keep editing and try again in a moment.")
      }
      await apiFetch(`/claimdrafts/${id}`, { method: 'PUT', body: JSON.stringify(draftPayload()) })
      onClose()
    } catch (err) {
      setCloseError(err.message || "Your progress couldn't be saved.")
      setClosing(false)
    }
  }

  async function discardAndClose() {
    setClosing(true)
    clearTimeout(autosaveTimer.current)
    const id = await currentDraftId()
    if (id != null) {
      try {
        await apiFetch(`/claimdrafts/${id}`, { method: 'DELETE' })
      } catch {
        // Already gone — nothing left to discard.
      }
    }
    onClose()
  }

  async function handleSubmit() {
    if (draftId == null) {
      setSubmitError('Your claim has not been saved yet. Please wait a moment or retry saving, then submit.')
      return
    }
    setSubmitting(true)
    setSubmitError(null)

    try {
      // Finalize reads the server's last-saved draft, which the debounced autosave (1s)
      // may not have flushed yet — save synchronously first so a quick submit can never
      // race ahead of it and see stale/incomplete data.
      clearTimeout(autosaveTimer.current)
      await apiFetch(`/claimdrafts/${draftId}`, { method: 'PUT', body: JSON.stringify(draftPayload()) })

      const claim = await apiFetch(`/claimdrafts/${draftId}/finalize`, { method: 'POST' })
      setSubmittedClaim(claim)
    } catch (err) {
      setSubmitError(err.message)
    } finally {
      setSubmitting(false)
    }
  }

  // Esc does what the × does: on the choice screen it closes, in the form it asks before losing anything.
  // Off on the screens where a choice is needed (submitted, resume a draft) and while documents take over.
  const escapeHandled = !submittedClaim && draftCheckDone && !showResumePrompt && mode !== 'documents'
  useEscapeToClose(mode == null ? () => onClose() : handleClose, escapeHandled)

  if (submittedClaim) {
    return (
      <div className="report-claim-backdrop">
        <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card report-claim-success">
          <h2 className="text-h2">Claim Submitted Successfully</h2>
          <p className="report-claim-success-number">Claim #{submittedClaim.claimNumber}</p>
          <p className="page-subtext">Your claim has been received and will be reviewed.</p>
          <div className="report-claim-success-actions">
            <button
              type="button"
              onClick={() => {
                onClose({ submitted: true })
                navigate(`/customer/claims/${submittedClaim.id}`)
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

  // Don't show the form until we know whether a draft is waiting — otherwise the Resume
  // prompt could replace the form while the customer is already filling it in.
  if (!draftCheckDone) {
    return (
      <div className="report-claim-backdrop">
        <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card report-claim-resume">
          <p className="page-subtext">Loading...</p>
        </div>
      </div>
    )
  }

  if (showResumePrompt) {
    const updatedAt = pendingDraft?.updatedAt ? new Date(pendingDraft.updatedAt).toLocaleString() : ''
    return (
      <div className="report-claim-backdrop">
        <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card report-claim-resume">
          <h2 className="text-h2">Resume Your Claim?</h2>
          <p className="page-subtext">
            You have an unfinished claim from {updatedAt}. Would you like to pick up where you left off?
          </p>
          <div className="report-claim-success-actions">
            <button type="button" onClick={() => openDraft()}>
              Resume
            </button>
            <button type="button" className="button-secondary" onClick={discardDraftAndStartOver} disabled={discardingDraft}>
              {discardingDraft ? 'Starting over...' : 'Start Over'}
            </button>
          </div>
        </div>
      </div>
    )
  }

  if (mode === 'documents') {
    return <SmartIntake draftId={intakeDraftId} onClose={onClose} onUseForm={switchToForm} />
  }

  if (mode == null) {
    return (
      <div className="report-claim-backdrop">
        <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card" onClick={(event) => event.stopPropagation()}>
          <button type="button" className="report-claim-close" onClick={() => onClose()} aria-label="Close">
            &times;
          </button>
          <h2 className="text-h2">Report a Claim</h2>
          <p className="report-claim-question">How would you like to report it?</p>
          <p className="page-subtext">
            Upload the documents you already have and we&apos;ll fill in the claim for you. You only answer what they don&apos;t cover.
          </p>
          <div className="si-choices">
            <button type="button" className="si-choice" onClick={() => setMode('documents')}>
              <strong>
                Upload my documents <span className="si-tag">Fastest</span>
              </strong>
              <span>For car claims: damage photos, repair estimate and police report, whichever you have.</span>
            </button>
            <button type="button" className="si-choice" onClick={() => setMode('form')}>
              <strong>Fill in the form myself</strong>
              <span>Answer each question step by step. Use this for a home claim, or if you have no documents or photos yet.</span>
            </button>
          </div>
        </div>
      </div>
    )
  }

  return (
    <div className="report-claim-backdrop">
      <div role="dialog" aria-modal="true" aria-label="Report a claim" className="report-claim-modal card" onClick={(event) => event.stopPropagation()}>
        <button type="button" className="report-claim-close" onClick={handleClose} aria-label="Close">
          &times;
        </button>

        <h2 className="text-h2">Report a Claim</h2>
        <Stepper currentStep={step} />

        {closeStep != null ? (
          <div className="report-claim-leave">
            <div className="report-claim-leave-panel">
              <h3 className="report-claim-leave-title">
                {closeStep === 'confirmDiscard' ? 'Discard this claim?' : 'Leave this claim for now?'}
              </h3>
              {closeStep === 'confirmDiscard' ? (
                <p className="report-claim-leave-text">
                  This deletes your answers and uploaded files. This can&apos;t be undone.
                </p>
              ) : (
                <p className="report-claim-leave-text">
                  Your answers
                  {attachments.length > 0 &&
                    ` and ${attachments.length} uploaded ${attachments.length === 1 ? 'file' : 'files'}`}{' '}
                  are saved. You can finish this claim any time from your Dashboard, even after you log out.
                </p>
              )}
              {selectedPolicy && (
                <p className="report-claim-leave-summary">
                  <strong>
                    {forHome ? `⌂ ${formatHome(selectedPolicy.insuredProperty)}` : formatVehicle(selectedVehicle) || 'Vehicle not chosen yet'}
                  </strong>{' '}
                  · Policy{' '}
                  {selectedPolicy.policyNumber}
                  {incidentType !== '' && ` · ${INCIDENT_TYPE_LABELS[incidentType]}`}
                </p>
              )}
            </div>
            {closeError && (
              <p className="error-text" role="alert">
                {closeError}
              </p>
            )}
            {closeStep === 'confirmDiscard' ? (
              <div className="report-claim-leave-actions">
                <button type="button" className="button-danger" onClick={discardAndClose} disabled={closing}>
                  {closing ? 'Discarding...' : 'Yes, discard'}
                </button>
                <button type="button" className="button-secondary" onClick={() => setCloseStep('ask')} disabled={closing}>
                  Cancel
                </button>
              </div>
            ) : (
              <div className="report-claim-leave-actions">
                <button type="button" onClick={saveAndClose} disabled={closing}>
                  {closing ? 'Saving...' : 'Save and finish later'}
                </button>
                <button type="button" className="button-secondary" onClick={() => setCloseStep(null)} disabled={closing}>
                  Keep editing
                </button>
                <span className="report-claim-leave-spacer" />
                <button
                  type="button"
                  className="report-claim-leave-discard"
                  onClick={() => setCloseStep('confirmDiscard')}
                  disabled={closing}
                >
                  Discard claim
                </button>
              </div>
            )}
          </div>
        ) : (
          <>
          <div className="report-claim-body">
            {draftError && (
              <div className="report-claim-draft-error" role="alert">
                <span>Your progress couldn't be saved, so this claim can't be submitted yet. ({draftError})</span>
                <button type="button" className="button-secondary" onClick={() => setDraftError(null)}>
                  Retry
                </button>
              </div>
            )}
            {step === 1 && (
              <div className="report-claim-step1-sections">
                <StepVehiclePolicy
                  policies={policies}
                  loading={policiesLoading}
                  selectedPolicyId={selectedPolicyId}
                  selectedVehicleId={selectedVehicleId}
                  onSelect={selectVehicle}
                />
                {forHome ? (
                  <>
                    <StepHomeIncident
                      home={selectedPolicy?.insuredProperty}
                      incidentDate={incidentDate}
                      onIncidentDateChange={setIncidentDate}
                      incidentTime={incidentTime}
                      onIncidentTimeChange={setIncidentTime}
                      answers={homeAnswers}
                      onAnswersChange={updateHomeAnswers}
                      dateCheck={dateCheck}
                    />
                    <StepWhatHappened
                      title="What was damaged?"
                      factList={HOME_FACTS}
                      facts={homeAnswers}
                      onToggleFact={toggleHomeFact}
                      eligibility={eligibility}
                      eligibilityLoading={eligibilityLoading}
                      selectedPolicy={selectedPolicy}
                      incidentType={incidentType}
                      afterFact={(field) =>
                        field === 'stayedElsewhere' && (
                          <label className="report-claim-fact-since">
                            Since when?
                            <input
                              type="date"
                              aria-label="Staying elsewhere since"
                              value={homeAnswers.stayedElsewhereSince}
                              onChange={(e) => updateHomeAnswers({ stayedElsewhereSince: e.target.value })}
                            />
                          </label>
                        )
                      }
                    />
                    <StepHomeDetails
                      selectedPolicy={selectedPolicy}
                      description={description}
                      onDescriptionChange={setDescription}
                      estimatedLossAmount={estimatedLossAmount}
                      onEstimatedLossAmountChange={setEstimatedLossAmount}
                      answers={homeAnswers}
                      onAnswersChange={updateHomeAnswers}
                    />
                    <StepDocuments
                      attachments={attachments}
                      onAdd={addAttachment}
                      onRemove={removeAttachment}
                      uploading={uploadingDocument}
                      documentTypes={HOME_DOCUMENT_TYPES.filter((t) => t.value !== CLAIM_DOCUMENT_TYPE.REPAIR_INVOICE)}
                      hint="Optional. Attach photos of the damage, the fire department report, a contractor's estimate or receipts for a hotel and extra costs."
                    />
                  </>
                ) : (
                  <>
                <StepIncident
                  incidentType={incidentType}
                  onIncidentTypeChange={setIncidentType}
                  incidentDate={incidentDate}
                  onIncidentDateChange={setIncidentDate}
                  incidentTime={incidentTime}
                  onIncidentTimeChange={setIncidentTime}
                  address={address}
                  onAddressChange={updateAddress}
                  dateCheck={dateCheck}
                />
                <StepWhatHappened
                  facts={facts}
                  onToggleFact={toggleFact}
                  eligibility={eligibility}
                  eligibilityLoading={eligibilityLoading}
                  selectedPolicy={selectedPolicy}
                  incidentType={incidentType}
                />
                <StepDetails
                  selectedPolicy={selectedPolicy}
                  selectedVehicle={selectedVehicle}
                  description={description}
                  onDescriptionChange={setDescription}
                  estimatedLossAmount={estimatedLossAmount}
                  onEstimatedLossAmountChange={setEstimatedLossAmount}
                  policeReportStatus={policeReportStatus}
                  onPoliceReportStatusChange={setPoliceReportStatus}
                />
                <StepDocuments
                  attachments={attachments}
                  onAdd={addAttachment}
                  onRemove={removeAttachment}
                  uploading={uploadingDocument}
                />
                  </>
                )}
              </div>
            )}
            {step === 2 && (
              <StepReview
                selectedPolicy={selectedPolicy}
                selectedVehicle={selectedVehicle}
                incidentType={incidentType}
                incidentDate={incidentDate}
                incidentTime={incidentTime}
                incidentLocation={composedLocation()}
                facts={facts}
                eligibility={eligibility}
                description={description}
                estimatedLossAmount={estimatedLossAmount}
                policeReportStatus={policeReportStatus}
                attachments={attachments}
                onEdit={setStep}
                submitError={submitError}
                homeAnswers={forHome ? homeAnswers : null}
              />
            )}
          </div>

          <div className="report-claim-footer">
            {step > 1 ? (
              <button type="button" className="button-secondary" onClick={handleBack} disabled={submitting}>
                Back
              </button>
            ) : (
              <span />
            )}

            {step < 2 ? (
              <button type="button" onClick={handleContinue} disabled={!isStepValid(step)}>
                Continue
              </button>
            ) : (
              <button type="button" onClick={handleSubmit} disabled={submitting || draftId == null}>
                {submitting ? 'Submitting...' : 'Submit Claim'}
              </button>
            )}
          </div>
          </>
        )}
      </div>
    </div>
  )
}
