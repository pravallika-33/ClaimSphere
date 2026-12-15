import {
  INCIDENT_TYPE_LABELS,
  COVERAGE_TYPE_LABELS,
  POLICE_REPORT_STATUS_LABELS,
  CLAIM_DOCUMENT_TYPE_LABELS,
  INCIDENT_FACTS,
  HOME_FACTS,
  formatHome,
  formatVehicle,
} from '../../../api/enums'
import { formatIncidentDate, formatIncidentTime } from '../../../utils/formatDate'

export default function StepReview({
  selectedVehicle,
  selectedPolicy,
  incidentType,
  incidentDate,
  incidentTime,
  incidentLocation,
  facts,
  eligibility,
  description,
  estimatedLossAmount,
  policeReportStatus,
  attachments,
  onEdit,
  submitError,
  homeAnswers = null,
}) {
  // A home claim (LOB Phase 4b): the home instead of the vehicle, "What was damaged", the fire
  // department and whether the home can be lived in.
  const isHome = homeAnswers != null
  const factList = isHome ? HOME_FACTS : INCIDENT_FACTS
  const ticked = isHome ? homeAnswers : facts
  return (
    <div>
      <h3 className="report-claim-question">Review &amp; Submit</h3>

      {submitError && <p className="error-text">{submitError}</p>}

      <div className="report-claim-review-section">
        <div className="report-claim-review-heading">
          <h4>{isHome ? 'Home' : 'Vehicle'} &amp; Policy</h4>
          <button type="button" className="report-claim-edit-link" onClick={() => onEdit(1)}>
            Edit
          </button>
        </div>
        <p>
          {isHome ? `⌂ ${formatHome(selectedPolicy?.insuredProperty)}` : formatVehicle(selectedVehicle)} &bull; Policy #
          {selectedPolicy?.policyNumber}
        </p>
      </div>

      <div className="report-claim-review-section">
        <div className="report-claim-review-heading">
          <h4>Incident</h4>
          <button type="button" className="report-claim-edit-link" onClick={() => onEdit(1)}>
            Edit
          </button>
        </div>
        <p>
          {INCIDENT_TYPE_LABELS[incidentType]} &bull; {formatIncidentDate(incidentDate)} at{' '}
          {formatIncidentTime(incidentTime)}
        </p>
        {isHome ? (
          <p className="page-subtext">
            {homeAnswers.fireDepartmentCalled
              ? `Fire department called${homeAnswers.fireReportNumber.trim() ? ` · Report ${homeAnswers.fireReportNumber.trim()}` : ''}${
                  homeAnswers.fireReportPending ? ' · Report to send later' : ''
                }`
              : 'Fire department not called'}
          </p>
        ) : (
          <p className="page-subtext">{incidentLocation}</p>
        )}
      </div>

      <div className="report-claim-review-section">
        <div className="report-claim-review-heading">
          <h4>{isHome ? 'What Was Damaged' : 'What Happened'}</h4>
          <button type="button" className="report-claim-edit-link" onClick={() => onEdit(1)}>
            Edit
          </button>
        </div>
        {factList.filter(({ field }) => ticked[field]).map(({ fact, field, label }) => {
          const component = eligibility?.components.find((c) => c.fact === fact)
          return (
            <div key={field} className="report-claim-review-coverage">
              <div className="report-claim-review-coverage-top">
                <span className="report-claim-review-coverage-name">{label}</span>
                {component?.coverageType != null && (
                  <span className={`badge ${component.isIncluded ? 'badge-success' : 'badge-warning'}`}>
                    {COVERAGE_TYPE_LABELS[component.coverageType]}: {component.isIncluded ? 'Included' : 'Not included'}
                  </span>
                )}
              </div>
              {field === 'stayedElsewhere' && homeAnswers?.stayedElsewhereSince && (
                <span className="page-subtext">Since {formatIncidentDate(homeAnswers.stayedElsewhereSince)}</span>
              )}
              {component && (component.coverageType == null || !component.isIncluded) && (
                <span className="page-subtext">{component.message}</span>
              )}
            </div>
          )
        })}
        <p className="page-subtext report-claim-disclaimer">
          Coverage shown here is an early check only. Final coverage and payment are determined after claim review.
        </p>
      </div>

      <div className="report-claim-review-section">
        <div className="report-claim-review-heading">
          <h4>Claim Details</h4>
          <button type="button" className="report-claim-edit-link" onClick={() => onEdit(1)}>
            Edit
          </button>
        </div>
        <p>{description}</p>
        <p className="page-subtext">
          Estimated Loss: ${Number(estimatedLossAmount || 0).toLocaleString()} &bull;{' '}
          {isHome
            ? `Safe to live in now: ${homeAnswers.safeToLiveIn ? 'Yes' : 'No'}`
            : `Police Report: ${POLICE_REPORT_STATUS_LABELS[policeReportStatus]}`}
        </p>
      </div>

      <div className="report-claim-review-section">
        <div className="report-claim-review-heading">
          <h4>Documents</h4>
          <button type="button" className="report-claim-edit-link" onClick={() => onEdit(1)}>
            Edit
          </button>
        </div>
        {attachments.length === 0 ? (
          <p className="page-subtext">No documents attached.</p>
        ) : (
          attachments.map((attachment) => (
            <p key={attachment.id} className="page-subtext">
              {attachment.fileName} ({CLAIM_DOCUMENT_TYPE_LABELS[attachment.documentType]})
            </p>
          ))
        )}
      </div>
    </div>
  )
}
