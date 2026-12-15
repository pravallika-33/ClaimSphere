import {
  CONSTRUCTION_TYPE_LABELS,
  COVERAGE_TYPE_LABELS,
  HOME_FACTS,
  OCCUPANCY_LABELS,
  POLICE_REPORT_STATUS_LABELS,
  ROOF_MATERIAL_LABELS,
  VEHICLE_CLASS_LABELS,
  formatCurrency,
} from '../../../api/enums'
import { formatIncidentDate, formatIncidentTime } from '../../../utils/formatDate'
import AiSummaryCard from './AiSummaryCard'
import WorkflowProgress from './WorkflowProgress'
import ActivityFeed from './ActivityFeed'
import NotesPanel from './NotesPanel'

// What happened and where the claim stands. Identity facts (customer, policy, vehicle,
// coverage, severity, reported loss) are in the page header; coverage and documents are
// worked on the Verification tab. Only fields that exist in the data model are shown.
export default function OverviewTab({ claim, activity, notes, reload }) {
  const vehicle = claim.vehicle
  const home = claim.property

  return (
    <div className="cs-with-rail">
      <div className="ev-main">
        {home ? <HomeOverview claim={claim} home={home} /> : <AiSummaryCard claim={claim} />}

        {!home && (
        <div className="cs-panel">
          <div className="cs-panel-section">
            <p className="cs-label">Incident</p>
            <div className="cs-kv">
              <div>
                <span>Date &amp; time</span>
                <b>
                  {formatIncidentDate(claim.incidentDate)} · {formatIncidentTime(claim.incidentTime)}
                </b>
              </div>
              <div>
                <span>Location</span>
                <b>{claim.incidentLocation}</b>
              </div>
              <div>
                <span>Police report</span>
                <b>{POLICE_REPORT_STATUS_LABELS[claim.policeReportStatus]}</b>
              </div>
            </div>
            <p className="cs-prose">{claim.incidentDescription}</p>
          </div>
          <div className="cs-panel-section">
            <p className="cs-label">Vehicle &amp; contact</p>
            <div className="cs-kv">
              <div>
                <span>Class · value</span>
                <b>{vehicle ? `${VEHICLE_CLASS_LABELS[vehicle.vehicleClass]} · ${formatCurrency(vehicle.vehicleValue)}` : '—'}</b>
              </div>
              <div>
                <span>VIN · plate</span>
                <b>{vehicle ? `${vehicle.vin ?? '—'} · ${vehicle.licensePlate ?? '—'}` : '—'}</b>
              </div>
              <div>
                <span>Customer email</span>
                <b>{claim.customer?.email ?? '—'}</b>
              </div>
            </div>
          </div>
        </div>
        )}
      </div>

      <aside className="cs-panel cs-rail">
        <div className="cs-panel-section">
          <WorkflowProgress claim={claim} activity={activity} />
        </div>
        <div className="cs-panel-section">
          <ActivityFeed activity={activity} />
        </div>
        <div className="cs-panel-section">
          <NotesPanel claim={claim} notes={notes} reload={reload} />
        </div>
      </aside>
    </div>
  )
}

function yesNo(value) {
  return value == null ? 'Not answered' : value ? 'Yes' : 'No'
}

// A home claim (LOB Phase 4b): the fire, what was damaged with its coverage and terms, and the home's
// facts from the policy. The AI summary is built for car claims, so it isn't shown here.
function HomeOverview({ claim, home }) {
  const property = home.insuredProperty
  const coverageOf = (type) => (claim.claimCoverages ?? []).find((cc) => cc.policyCoverage?.coverageType === type)?.policyCoverage
  const damaged = HOME_FACTS.filter((f) => home[f.field])

  return (
    <div className="cs-panel">
      {home.homeWasVacant && (
        <div className="cs-panel-section">
          <div className="cs-notice cs-notice-warn">
            <div>
              <b>The home is recorded as empty (no one lives there).</b> Fire cover may be limited for a home that has been empty more than
              60 days. Check how long it was empty before deciding.
            </div>
          </div>
        </div>
      )}
      <div className="cs-panel-section">
        <p className="cs-label">Incident</p>
        <div className="cs-kv">
          <div>
            <span>Date &amp; time</span>
            <b>
              {formatIncidentDate(claim.incidentDate)} · {formatIncidentTime(claim.incidentTime)}
            </b>
          </div>
          <div>
            <span>Cause</span>
            <b>{claim.incidentTypeLabel}</b>
          </div>
          <div>
            <span>Fire department</span>
            <b>{home.fireDepartmentCalled ? `Called${home.fireReportNumber ? ` · report ${home.fireReportNumber}` : ''}` : 'Not called'}</b>
          </div>
          <div>
            <span>Safe to live in now</span>
            <b>{yesNo(home.safeToLiveIn)}</b>
          </div>
          <div>
            <span>Staying somewhere else</span>
            <b>{home.stayedElsewhere ? `Yes${home.stayedElsewhereSince ? `, since ${formatIncidentDate(home.stayedElsewhereSince)}` : ''}` : 'No'}</b>
          </div>
        </div>
        <p className="cs-prose">{claim.incidentDescription}</p>
      </div>
      <div className="cs-panel-section">
        <p className="cs-label">What was damaged</p>
        <div className="cs-kv">
          {damaged.map((f) => {
            const coverage = coverageOf(f.coverageType)
            const terms = coverage
              ? [coverage.limit != null && `${formatCurrency(coverage.limit)} limit`, coverage.deductible != null && `${formatCurrency(coverage.deductible)} deductible`]
                  .filter(Boolean)
                  .join(' · ')
              : 'not on this policy'
            return (
              <div key={f.field}>
                <span>{f.label}</span>
                <b>
                  {COVERAGE_TYPE_LABELS[f.coverageType]}
                  {terms && ` · ${terms}`}
                </b>
              </div>
            )
          })}
        </div>
      </div>
      {property && (
        <div className="cs-panel-section">
          <p className="cs-label">The home</p>
          <div className="cs-kv">
            <div>
              <span>Address</span>
              <b>
                {property.street}, {property.city}, {property.state} {property.zip}
              </b>
            </div>
            <div>
              <span>Built · construction</span>
              <b>
                {property.yearBuilt} · {CONSTRUCTION_TYPE_LABELS[property.constructionType]}
                {property.squareFeet ? ` · ${property.squareFeet.toLocaleString('en-US')} sq ft` : ''}
              </b>
            </div>
            <div>
              <span>Roof</span>
              <b>
                {ROOF_MATERIAL_LABELS[property.roofMaterial]} · {property.roofYear}
              </b>
            </div>
            <div>
              <span>Who lives there</span>
              <b>{OCCUPANCY_LABELS[property.occupancy]}</b>
            </div>
            <div>
              <span>Cost to rebuild</span>
              <b>{formatCurrency(property.replacementCost)}</b>
            </div>
            <div>
              <span>Mortgage company</span>
              <b>{property.mortgageCompany ?? 'None'}</b>
            </div>
            <div>
              <span>Customer email</span>
              <b>{claim.customer?.email ?? '—'}</b>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
