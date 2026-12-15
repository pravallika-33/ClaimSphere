import { formatHome } from '../../../api/enums'

// Claim details for a home (LOB Phase 4b): the description, the rough cost, and whether the home
// can be lived in now.
export default function StepHomeDetails({
  selectedPolicy,
  description,
  onDescriptionChange,
  estimatedLossAmount,
  onEstimatedLossAmountChange,
  answers,
  onAnswersChange,
}) {
  return (
    <div>
      <h3 className="report-claim-question">Claim Details</h3>

      <div className="report-claim-context-block">
        <span className="report-claim-context-label">Insured Home</span>
        <span className="report-claim-context-value">⌂ {formatHome(selectedPolicy?.insuredProperty)}</span>
        <span className="report-claim-context-sub">Policy #{selectedPolicy?.policyNumber}</span>
      </div>

      <label>
        Description
        <textarea
          value={description}
          onChange={(e) => onDescriptionChange(e.target.value)}
          rows={4}
          placeholder="Describe what happened: where the fire started, which rooms were damaged by fire or smoke, and anything else we should know."
          required
        />
      </label>

      <fieldset className="report-claim-choice-row">
        <legend>Is the home safe to live in now?</legend>
        <label>
          <input type="radio" name="safe-to-live-in" checked={answers.safeToLiveIn === true} onChange={() => onAnswersChange({ safeToLiveIn: true })} />
          Yes
        </label>
        <label>
          <input type="radio" name="safe-to-live-in" checked={answers.safeToLiveIn === false} onChange={() => onAnswersChange({ safeToLiveIn: false })} />
          No
        </label>
      </fieldset>

      <label>
        Estimated Loss Amount ($)
        <input
          type="number"
          value={estimatedLossAmount}
          onChange={(e) => onEstimatedLossAmountChange(e.target.value)}
          min="0.01"
          step="0.01"
          required
        />
        <span className="page-subtext">Your best guess for the repairs and damaged belongings. Your adjuster confirms the amount.</span>
      </label>
    </div>
  )
}
