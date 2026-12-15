import { useState } from 'react'
import { apiFetch } from '../../api/apiClient'
import { formatHome, formatVehicle, policyVehicles } from '../../api/enums'
import './UnfinishedClaimRow.css'

// The customer's saved-but-not-submitted claim (at most one), with Resume and Discard.
// It isn't a claim yet, so it has no claim number and isn't counted with real claims.
export default function UnfinishedClaimRow({ draft, policies, onResume, onDiscarded }) {
  const [confirming, setConfirming] = useState(false)
  const [discarding, setDiscarding] = useState(false)

  const policy = policies.find((p) => p.id === draft.policyId)
  const vehicle = policyVehicles(policy).find((v) => v.id === draft.vehicleId)
  // A claim started from documents has no vehicle or policy until it's checked and submitted.
  const fileCount = draft.documents?.length ?? 0
  const title = draft.isIntake
    ? `Claim from your documents · ${fileCount} ${fileCount === 1 ? 'file' : 'files'}`
    : [
        draft.home && policy?.insuredProperty ? `⌂ ${formatHome(policy.insuredProperty)}` : formatVehicle(vehicle) || 'Vehicle not chosen yet',
        policy && `Policy ${policy.policyNumber}`,
      ]
        .filter(Boolean)
        .join(' · ')
  const savedAt = new Date(draft.updatedAt).toLocaleString([], {
    month: 'short',
    day: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
  })
  const detail = [draft.incidentTypeLabel, `last saved ${savedAt}`].filter(Boolean).join(' · ')

  async function discard() {
    setDiscarding(true)
    try {
      await apiFetch(`/claimdrafts/${draft.id}`, { method: 'DELETE' })
    } catch {
      // Already gone — either way there's nothing left to show.
    }
    onDiscarded()
  }

  return (
    <div className="unfinished-claim" data-testid="unfinished-claim">
      <span className="unfinished-claim-tag">Unfinished claim</span>
      <div className="unfinished-claim-info">
        <span className="unfinished-claim-title">{title}</span>
        <span className="unfinished-claim-detail">
          {confirming ? "This deletes your answers and uploaded files. This can't be undone." : detail}
        </span>
      </div>
      {confirming ? (
        <div className="unfinished-claim-actions">
          <button type="button" className="button-danger" onClick={discard} disabled={discarding}>
            {discarding ? 'Discarding...' : 'Yes, discard'}
          </button>
          <button type="button" className="button-secondary" onClick={() => setConfirming(false)} disabled={discarding}>
            Cancel
          </button>
        </div>
      ) : (
        <div className="unfinished-claim-actions">
          <button type="button" className="unfinished-claim-resume" onClick={onResume}>
            Resume
          </button>
          <button type="button" className="unfinished-claim-discard" onClick={() => setConfirming(true)}>
            Discard
          </button>
        </div>
      )}
    </div>
  )
}
