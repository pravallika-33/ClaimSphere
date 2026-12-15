import { POLICE_REPORT_STATUS_LABELS, formatVehicle } from '../../../api/enums'

export default function StepDetails({
  selectedPolicy,
  selectedVehicle,
  description,
  onDescriptionChange,
  estimatedLossAmount,
  onEstimatedLossAmountChange,
  policeReportStatus,
  onPoliceReportStatusChange,
}) {
  return (
    <div>
      <h3 className="report-claim-question">Claim Details</h3>

      <div className="report-claim-context-block">
        <span className="report-claim-context-label">Insured Vehicle</span>
        <span className="report-claim-context-value">{formatVehicle(selectedVehicle)}</span>
        <span className="report-claim-context-sub">Policy #{selectedPolicy?.policyNumber}</span>
      </div>

      <label>
        Description
        <textarea
          value={description}
          onChange={(e) => onDescriptionChange(e.target.value)}
          rows={4}
          placeholder="Describe what happened, including anything relevant (e.g. whether the vehicle is drivable, other vehicles involved, or anyone injured)."
          required
        />
      </label>

      <div className="form-row">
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
        </label>

        <label>
          Police Report
          <select value={policeReportStatus} onChange={(e) => onPoliceReportStatusChange(Number(e.target.value))}>
            {POLICE_REPORT_STATUS_LABELS.map((label, index) => (
              <option key={label} value={index}>
                {label}
              </option>
            ))}
          </select>
        </label>
      </div>
    </div>
  )
}
