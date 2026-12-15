import { INCIDENT_TYPE_FIRE, INCIDENT_TYPE_LABELS, formatHome } from '../../../api/enums'

// The incident for a home claim (LOB Phase 4b). Fire or smoke is the only cause for now; the place
// is the insured home, so there is no address to type.
export default function StepHomeIncident({ home, incidentDate, onIncidentDateChange, incidentTime, onIncidentTimeChange, answers, onAnswersChange, dateCheck }) {
  const dateBlocked = dateCheck != null && !dateCheck.eligible

  return (
    <div>
      <h3 className="report-claim-question">Tell us about the incident</h3>

      <label>
        What caused it?
        <select value={INCIDENT_TYPE_FIRE} disabled aria-describedby="home-cause-note">
          <option value={INCIDENT_TYPE_FIRE}>{INCIDENT_TYPE_LABELS[INCIDENT_TYPE_FIRE]}</option>
        </select>
        <span className="page-subtext" id="home-cause-note">
          Fire or smoke damage can be reported online. Storm, water and theft damage to a home are coming later.
        </span>
      </label>

      <div className="form-row">
        <label>
          Incident Date
          <input type="date" value={incidentDate} onChange={(e) => onIncidentDateChange(e.target.value)} required />
        </label>
        <label>
          Incident Time
          <input type="time" value={incidentTime} onChange={(e) => onIncidentTimeChange(e.target.value)} required />
        </label>
      </div>

      <div className="report-claim-context-block">
        <span className="report-claim-context-label">Where</span>
        <span className="report-claim-context-value">⌂ {formatHome(home)}</span>
        <span className="report-claim-context-sub">The insured home on this policy</span>
      </div>

      <fieldset className="report-claim-choice-row">
        <legend>Was the fire department called?</legend>
        <label>
          <input
            type="radio"
            name="fire-department"
            checked={answers.fireDepartmentCalled}
            onChange={() => onAnswersChange({ fireDepartmentCalled: true })}
          />
          Yes
        </label>
        <label>
          <input
            type="radio"
            name="fire-department"
            checked={!answers.fireDepartmentCalled}
            onChange={() => onAnswersChange({ fireDepartmentCalled: false, fireReportNumber: '', fireReportPending: false })}
          />
          No
        </label>
      </fieldset>

      {answers.fireDepartmentCalled && (
        <>
          <label>
            Fire department report number (optional)
            <input
              type="text"
              value={answers.fireReportNumber}
              onChange={(e) => onAnswersChange({ fireReportNumber: e.target.value })}
              maxLength={60}
              placeholder="e.g. EFD-2026-1184"
            />
          </label>
          <label className="report-claim-checkbox">
            <input
              type="checkbox"
              checked={answers.fireReportPending}
              onChange={(e) => onAnswersChange({ fireReportPending: e.target.checked })}
            />
            I&apos;ll send the fire department report later
          </label>
        </>
      )}

      {dateBlocked && (
        <div className="report-claim-block-notice" role="alert">
          <p>{dateCheck.message}</p>
        </div>
      )}
    </div>
  )
}
