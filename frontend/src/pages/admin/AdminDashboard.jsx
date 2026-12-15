import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import FraudPanel from './FraudPanel'
import { ADJUSTER_LEVEL_LABELS } from '../../api/enums'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'

const count = (n) => n.toLocaleString('en-US')

// Stage 8d: the numbers are counted by the server (/admin/dashboard) instead of downloading every
// customer, claim and policy. The adjuster workload uses the same points as the automatic
// assignment (C3): Low 1, Medium 2, High 3, half while waiting on the customer, and half a point to
// pay a claim approved automatically.
export default function AdminDashboard() {
  const [dashboard, setDashboard] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    apiFetch('/admin/dashboard')
      .then(setDashboard)
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }, [attempt])

  function retry() {
    setError(null)
    setLoading(true)
    setAttempt((n) => n + 1)
  }

  const header = (
    <div className="cs-ph">
      <div>
        <h1>Dashboard</h1>
        <div className="cs-ph-sub">A summary of employees, customers, policies and claims.</div>
      </div>
    </div>
  )

  if (loading || error) {
    return (
      <div className="admin-page">
        {header}
        {loading ? <LoadingState label="Loading dashboard..." /> : <ErrorState message={error} onRetry={retry} />}
      </div>
    )
  }

  const { workload, waitingForSignUp: waiting } = dashboard

  return (
    <div className="admin-page">
      {header}

      <div className="cs-stats">
        {[
          // Decision P3: every customer, and how many of them have an online account.
          ['Customers', dashboard.customers, `${count(dashboard.customersOnline)} with an online account`],
          ['Active adjusters', dashboard.activeAdjusters],
          ['Open claims', dashboard.openClaims],
          // Decision P4: open claims only.
          ['High severity', dashboard.openHighSeverity],
          ['Waiting for an adjuster', dashboard.waitingForAdjuster],
          ['Policies', dashboard.policies],
          ['Waiting for sign-up', waiting],
        ].map(([label, value, note]) => (
          <div className="cs-stat" key={label}>
            <div className="cs-stat-k">{label}</div>
            <div className="cs-stat-v cs-stat-big">{count(value)}</div>
            {note && <span className="cs-second">{note}</span>}
          </div>
        ))}
      </div>

      <FraudPanel />

      <section className="cs-panel">
        <div className="cs-panel-section">
          <p className="cs-label">Adjuster workload · points / capacity</p>
          <p className="cs-hint ad-workload-hint">A Low claim is 1 point, Medium 2, High 3, half while it waits on the customer, and half to pay a claim approved automatically. New claims go to the least busy adjuster; High severity or High risk to a senior.</p>
          {workload.length === 0 && <p className="cs-hint">No active adjusters yet.</p>}
          {workload.map((row) => (
            <div className="workload-row" key={row.employeeId}>
              <span>
                {row.name}
                <span className="cs-second">
                  {ADJUSTER_LEVEL_LABELS[row.level]} · {row.openClaims} {row.openClaims === 1 ? 'claim' : 'claims'}
                </span>
              </span>
              <span className={row.points >= row.capacity ? 'ad-full' : undefined}>
                {row.points} / {row.capacity}
                {row.points >= row.capacity && ' · full'}
              </span>
            </div>
          ))}
        </div>
        <div className="cs-panel-section">
          <p className="cs-label">
            Policies
            <Link to="/admin/policies" className="cs-link">
              See all →
            </Link>
          </p>
          <p className="cs-hint">
            {waiting === 0 ? 'Every policy is on a customer account.' : `${count(waiting)} ${waiting === 1 ? 'policy is' : 'policies are'} waiting for the holder to sign up and add it.`}
          </p>
        </div>
      </section>
    </div>
  )
}
