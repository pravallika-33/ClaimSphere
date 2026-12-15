import {
  CLAIM_SEVERITY_LABELS,
  CLAIM_STATUS_LABELS,
  LIABILITY_ALLEGATION_LABELS,
  PRODUCT_LINE_LABELS,
  RESERVE_BUCKET_LABELS,
  TRANSACTION_TYPE_LABELS,
  WORK_INJURY_LABELS,
  formatCurrency,
} from '../../api/enums'
import { formatIncidentDate, formatIncidentTime } from '../../utils/formatDate'
import './ClaimRecord.css'

const day = (iso) => new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
const signed = (row) =>
  row.type === 0 || row.type === 1 ? `${row.amount < 0 ? '−' : '+'}${formatCurrency(Math.abs(row.amount))}` : formatCurrency(row.amount)

// Stage 5: a claim's facts, its money record (each pot, then each dated row) and its status history,
// read-only. The numbers a loss run adds up; for the admin, and for adjusters on Liability and
// Workers' Comp claims (which have no review steps).
export default function ClaimRecordView({ record, readOnlyNote }) {
  const liability = record.liability
  const injury = record.workersComp
  const stats = [
    ['Insured', record.businessName ?? record.customerName],
    liability || record.claimant ? ['Claimant', record.claimant?.name ?? '—'] : null,
    injury ? ['Injured employee', injury.injuredEmployeeName] : null,
    !liability && !injury && record.subject ? ['Insured item', record.subject] : null,
    ['Coverage', record.coverages.join(', ') || '—'],
    ['Adjuster', record.adjusterName ?? '—'],
    ['Total cost', formatCurrency(record.incurred)],
  ].filter(Boolean)

  return (
    <div className="cr-record">
      <div className="cs-ph">
        <div>
          <h1>
            {record.claimNumber} <span className="cs-badge cs-badge-grey">{CLAIM_STATUS_LABELS[record.status]}</span>
          </h1>
          <div className="cs-ph-sub">
            {record.incidentTypeLabel} · reported {day(record.reportedAt)} · {record.policyNumber}
            {record.termNumber != null && ` term ${record.termNumber}`} · {PRODUCT_LINE_LABELS[record.productLine]}
          </div>
        </div>
      </div>

      <div className="cs-stats">
        {stats.map(([label, value]) => (
          <div className="cs-stat" key={label}>
            <div className="cs-stat-k">{label}</div>
            <div className="cs-stat-v">{value}</div>
          </div>
        ))}
      </div>

      <div className="cs-with-rail">
        <div className="cs-panel">
          <div className="cs-panel-section">
            <p className="cs-label">What happened</p>
            <div className="cs-kv">
              <div>
                <span>Date of loss</span>
                <b>
                  {formatIncidentDate(record.incidentDate)} · {formatIncidentTime(record.incidentTime)}
                </b>
              </div>
              <div>
                <span>Severity</span>
                <b>{CLAIM_SEVERITY_LABELS[record.severity]}</b>
              </div>
              <div>
                <span>Where</span>
                <b>{record.incidentLocation || '—'}</b>
              </div>
              {liability && (
                <>
                  <div>
                    <span>Alleged</span>
                    <b>{LIABILITY_ALLEGATION_LABELS[liability.allegation]}</b>
                  </div>
                  <div>
                    <span>Lawsuit</span>
                    <b>{liability.lawsuitFiled ? `Filed ${liability.lawsuitFiledOn ? formatIncidentDate(liability.lawsuitFiledOn) : ''}` : 'None'}</b>
                  </div>
                  <div>
                    <span>Defence counsel</span>
                    <b>{liability.defenseCounsel ?? '—'}</b>
                  </div>
                </>
              )}
              {record.claimant && (
                <>
                  <div>
                    <span>Claimant&apos;s attorney</span>
                    <b>{record.claimant.representedByAttorney ? record.claimant.attorneyName ?? 'Yes' : 'None'}</b>
                  </div>
                  <div>
                    <span>Demand</span>
                    <b>{record.claimant.demandAmount != null ? formatCurrency(record.claimant.demandAmount) : '—'}</b>
                  </div>
                </>
              )}
              {injury && (
                <>
                  <div>
                    <span>Job</span>
                    <b>{injury.jobTitle ?? '—'}</b>
                  </div>
                  <div>
                    <span>Injury</span>
                    <b>
                      {WORK_INJURY_LABELS[injury.injury]}
                      {injury.bodyPart ? ` · ${injury.bodyPart.toLowerCase()}` : ''}
                    </b>
                  </div>
                  <div>
                    <span>Medical only or lost time</span>
                    <b>{injury.lostTime ? `Lost time${injury.lostTimeDays != null ? ` · ${injury.lostTimeDays} days` : ''}` : 'Medical only'}</b>
                  </div>
                  <div>
                    <span>Back to work</span>
                    <b>{injury.backToWorkOn ? formatIncidentDate(injury.backToWorkOn) : '—'}</b>
                  </div>
                </>
              )}
            </div>
            <p className="cs-prose">{record.incidentDescription}</p>
          </div>

          <div className="cs-panel-section">
            <p className="cs-label">Money record</p>
            {record.money.length === 0 ? (
              <p className="cs-hint">No money recorded yet.</p>
            ) : (
              <>
                <div className="crr-pots">
                  {record.pots.map((pot) => (
                    <div className="crr-pot" key={pot.bucket}>
                      <b>{RESERVE_BUCKET_LABELS[pot.bucket]}</b>
                      <div><span>Set aside</span><span>{formatCurrency(pot.setAside)}</span></div>
                      <div><span>Paid</span><span>{formatCurrency(pot.paid)}</span></div>
                      {pot.recovered !== 0 && <div><span>Recovered</span><span>{formatCurrency(pot.recovered)}</span></div>}
                      <div><span>Still set aside</span><span>{formatCurrency(pot.outstanding)}</span></div>
                    </div>
                  ))}
                </div>
                <div className="cs-table-wrap">
                  <table className="cs-table" aria-label="Money record">
                    <thead>
                      <tr><th>Date</th><th>What</th><th>Pot</th><th className="cs-num">Amount</th><th>Why</th></tr>
                    </thead>
                    <tbody>
                      {record.money.map((row, i) => (
                        <tr key={i}>
                          <td>{formatIncidentDate(row.effectiveDate)}</td>
                          <td>{TRANSACTION_TYPE_LABELS[row.type]}</td>
                          <td>{RESERVE_BUCKET_LABELS[row.bucket]}</td>
                          <td className={`cs-num${row.amount < 0 ? ' crr-neg' : ''}`}>{signed(row)}</td>
                          <td>
                            {row.reason}
                            {row.isReconstructed && <span className="cs-second">rebuilt from older data</span>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <p className="cs-hint">
                  Paid {formatCurrency(record.paid)} · still set aside {formatCurrency(record.outstanding)} · total cost {formatCurrency(record.incurred)}
                </p>
              </>
            )}
          </div>
        </div>

        <aside className="cs-panel cs-rail">
          <div className="cs-panel-section">
            <p className="cs-label">Status history</p>
            <ul className="crr-history">
              {record.statusHistory.map((h, i) => (
                <li key={i}>
                  <span>{day(h.changedAt)}</span>
                  <span>
                    {CLAIM_STATUS_LABELS[h.to]}
                    {h.isReconstructed && <small> (rebuilt)</small>}
                  </span>
                </li>
              ))}
            </ul>
          </div>
          {readOnlyNote && <div className="cs-panel-section cs-hint">{readOnlyNote}</div>}
        </aside>
      </div>
    </div>
  )
}
