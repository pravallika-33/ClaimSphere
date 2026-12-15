import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import { CLAIM_SEVERITY, CLAIM_SEVERITY_LABELS, CLAIM_STATUS, formatCurrency } from '../../api/enums'
import { CLAIM_STAGES, claimStage, daysOpen, isOpenClaim, stageLabel } from '../../api/claimStages'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import VehicleRequestsPanel from './VehicleRequestsPanel'
import './AdjusterDashboard.css'

// Open claims older than this are called out (the dashed line and "Needs attention").
const AGE_LIMIT_DAYS = 14
const WEEKS = 8
const DAY_MS = 86400000

// One hue, lighter to darker as severity rises (Low, Medium, High).
const SEVERITY_FILL = ['#9a7fcf', '#6b4fa0', '#34175f']

function customerName(claim) {
  return claim.customer ? `${claim.customer.firstName} ${claim.customer.lastName}` : ''
}

function shortDate(date) {
  return date.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
}

// Why an open claim is on the "Needs attention" list, or null if it isn't.
function attentionReason(claim) {
  if (claimStage(claim) === 'finish') {
    return claim.status === CLAIM_STATUS.DENIED ? 'To finish: close' : 'To finish: settle'
  }
  if (claim.severity === CLAIM_SEVERITY.HIGH) return 'High severity'
  if (daysOpen(claim) > AGE_LIMIT_DAYS) return `Over ${AGE_LIMIT_DAYS} days`
  return null
}

export default function AdjusterDashboard() {
  const { user } = useAuth()
  const [claims, setClaims] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  function load() {
    if (user?.employeeId == null) {
      return
    }

    setLoading(true)
    setError(null)
    apiFetch('/claims')
      .then((data) => setClaims(data))
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(load, [user?.employeeId])

  if (loading) {
    return <LoadingState label="Loading dashboard..." />
  }

  if (error) {
    return <ErrorState message={error} onRetry={load} />
  }

  const openClaims = claims.filter(isOpenClaim)
  const attention = openClaims
    .map((claim) => ({ claim, reason: attentionReason(claim) }))
    .filter((row) => row.reason)
    .sort((a, b) => daysOpen(b.claim) - daysOpen(a.claim))
    .slice(0, 5)

  return (
    <div className="adjuster-dashboard">
      <div className="cs-ph">
        <div>
          <h1>Dashboard</h1>
          <div className="cs-ph-sub">
            Your {claims.length} assigned {claims.length === 1 ? 'claim' : 'claims'} at a glance · click a number to open those
            claims
          </div>
        </div>
      </div>

      <div className="cs-stats">
        <Link className="cs-stat ad-stat" to="/adjuster/claims?stage=all">
          <div className="cs-stat-k">Assigned</div>
          <div className="cs-stat-v cs-stat-big">{claims.length}</div>
        </Link>
        {CLAIM_STAGES.map((stage) => (
          <Link className="cs-stat ad-stat" key={stage.id} to={`/adjuster/claims?stage=${stage.id}`} data-testid={`stage-${stage.id}`}>
            <div className="cs-stat-k">{stage.label}</div>
            <div className="cs-stat-v cs-stat-big">{claims.filter((c) => claimStage(c) === stage.id).length}</div>
          </Link>
        ))}
      </div>

      <VehicleRequestsPanel />

      <WaitingChart claims={openClaims} />

      <div className="ad-grid">
        <OpenOverTimeChart claims={claims} />

        <section className="cs-panel cs-panel-section ad-attention">
          <p className="cs-label">Needs attention</p>
          {attention.length === 0 ? (
            <p className="ad-muted">Nothing needs attention right now.</p>
          ) : (
            <ul className="ad-attention-list">
              {attention.map(({ claim, reason }) => (
                <li key={claim.id}>
                  <Link to={`/adjuster/review/${claim.id}`} className="ad-attention-row">
                    <span className="ad-attention-main">
                      <b>
                        {claim.claimNumber} · {claim.incidentTypeLabel}
                        {claimStage(claim) === 'finish' && claim.payableAmount > 0 && ` · approved ${formatCurrency(claim.payableAmount)}`}
                      </b>
                      <span>
                        {customerName(claim)} · {stageLabel(claimStage(claim))} · {daysOpen(claim)} days since reported
                      </span>
                    </span>
                    <span className="ad-attention-reason">{reason}</span>
                  </Link>
                </li>
              ))}
            </ul>
          )}
          <p className="ad-muted">
            Claims to finish, High severity claims and open claims past {AGE_LIMIT_DAYS} days, oldest first.
          </p>
        </section>
      </div>
    </div>
  )
}

// Dot plot: one dot per open claim, a row per stage, x = days since reported, shade =
// severity. Its job is spotting claims that have been waiting too long.
function WaitingChart({ claims }) {
  const navigate = useNavigate()
  const [hovered, setHovered] = useState(null)
  const rows = CLAIM_STAGES.filter((stage) => stage.id !== 'closed')

  const width = 1000
  const left = 150
  const right = 20
  const rowGap = 40
  const top = 28
  const plotBottom = top + rowGap * (rows.length - 1) + 20
  const height = plotBottom + 36
  const maxDays = Math.max(30, Math.ceil(Math.max(0, ...claims.map((c) => daysOpen(c))) / 10) * 10)
  const x = (days) => left + (days / maxDays) * (width - left - right)
  const ticks = Array.from({ length: maxDays / 5 + 1 }, (_, i) => i * 5)

  // Claims on the same row and day are nudged apart so every dot stays visible.
  const seen = {}
  const dots = claims.map((claim) => {
    const rowIndex = rows.findIndex((r) => r.id === claimStage(claim))
    const days = daysOpen(claim)
    const key = `${rowIndex}-${days}`
    const n = (seen[key] = (seen[key] ?? -1) + 1)
    const offset = n === 0 ? 0 : (n % 2 ? -1 : 1) * Math.ceil(n / 2) * 10
    return { claim, days, cx: x(days), cy: top + rowIndex * rowGap + offset }
  })

  return (
    <section className="cs-panel cs-panel-section ad-chart">
      <div className="ad-chart-head">
        <p className="cs-label">How long have my open claims been waiting?</p>
        <span className="ad-legend" aria-label="Severity legend">
          Severity
          {CLAIM_SEVERITY_LABELS.map((label, i) => (
            <span key={label}>
              <i style={{ background: SEVERITY_FILL[i] }} />
              {label}
            </span>
          ))}
        </span>
      </div>
      {claims.length === 0 ? (
        <p className="ad-muted">No open claims.</p>
      ) : (
        <div className="ad-chart-box">
          <svg viewBox={`0 0 ${width} ${height}`} role="img" aria-label="Open claims by days since reported, one row per stage">
            {rows.map((row, i) => (
              <g key={row.id}>
                <text x="0" y={top + i * rowGap + 4} className="ad-axis-label">
                  {row.label}
                </text>
                <line x1={left} x2={width - right} y1={top + i * rowGap} y2={top + i * rowGap} className="ad-grid-line" />
              </g>
            ))}
            <line x1={x(AGE_LIMIT_DAYS)} x2={x(AGE_LIMIT_DAYS)} y1={8} y2={plotBottom} className="ad-limit-line" />
            <text x={x(AGE_LIMIT_DAYS) + 6} y={14} className="ad-limit-text">
              {AGE_LIMIT_DAYS} days
            </text>
            <line x1={left} x2={width - right} y1={plotBottom} y2={plotBottom} className="ad-axis-line" />
            {ticks.map((t) => (
              <text key={t} x={x(t)} y={plotBottom + 16} textAnchor="middle" className="ad-tick">
                {t}
              </text>
            ))}
            <text x={(left + width) / 2} y={plotBottom + 32} textAnchor="middle" className="ad-tick">
              days since the claim was reported
            </text>
            {dots.map(({ claim, cx, cy }) => (
              <g
                key={claim.id}
                className="ad-dot"
                role="link"
                tabIndex={0}
                aria-label={`${claim.claimNumber}, ${daysOpen(claim)} days, ${CLAIM_SEVERITY_LABELS[claim.severity]} severity`}
                onMouseEnter={() => setHovered(claim.id)}
                onMouseLeave={() => setHovered(null)}
                onFocus={() => setHovered(claim.id)}
                onBlur={() => setHovered(null)}
                onClick={() => navigate(`/adjuster/review/${claim.id}`)}
                onKeyDown={(e) => e.key === 'Enter' && navigate(`/adjuster/review/${claim.id}`)}
              >
                <circle cx={cx} cy={cy} r="16" className="ad-dot-hit" />
                <circle cx={cx} cy={cy} r={hovered === claim.id ? 10 : 8} fill={SEVERITY_FILL[claim.severity]} className="ad-dot-mark" />
              </g>
            ))}
          </svg>
          {dots
            .filter((d) => d.claim.id === hovered)
            .map(({ claim, days, cx, cy }) => (
              <div
                key={claim.id}
                className="ad-tooltip"
                style={{ left: `${(cx / width) * 100}%`, top: `${(cy / height) * 100}%` }}
              >
                <b>{claim.claimNumber}</b> · {customerName(claim)}
                <br />
                {stageLabel(claimStage(claim))} · {CLAIM_SEVERITY_LABELS[claim.severity]} · {days} days waiting
                <br />
                <span>Click to open</span>
              </div>
            ))}
        </div>
      )}
    </section>
  )
}

// Line: how many of the adjuster's claims were open at the end of each of the last 8 weeks
// (reported by then, not yet closed). Its job is showing whether the workload is growing.
function OpenOverTimeChart({ claims }) {
  const [hovered, setHovered] = useState(null)
  const now = new Date()
  const points = Array.from({ length: WEEKS }, (_, i) => {
    const end = new Date(now.getTime() - (WEEKS - 1 - i) * 7 * DAY_MS)
    const open = claims.filter(
      (c) => new Date(c.createdAt) <= end && (c.status !== CLAIM_STATUS.CLOSED || (c.closedAt && new Date(c.closedAt) > end))
    ).length
    return { end, open }
  })

  const width = 560
  const height = 180
  const left = 30
  const right = 16
  const top = 22
  const bottom = 146
  const maxOpen = Math.max(4, ...points.map((p) => p.open))
  const x = (i) => left + (i / (WEEKS - 1)) * (width - left - right)
  const y = (v) => bottom - (v / maxOpen) * (bottom - top)
  const yTicks = [0, Math.round(maxOpen / 2), maxOpen]
  const last = points[points.length - 1]

  return (
    <section className="cs-panel cs-panel-section ad-chart">
      <div className="ad-chart-head">
        <p className="cs-label">Open claims over time</p>
        <span className="ad-muted">at the end of each week · last {WEEKS} weeks</span>
      </div>
      <div className="ad-chart-box">
        <svg viewBox={`0 0 ${width} ${height}`} role="img" aria-label={`Open claims at the end of each of the last ${WEEKS} weeks`}>
          {yTicks.map((t) => (
            <g key={t}>
              <line x1={left} x2={width - right} y1={y(t)} y2={y(t)} className={t === 0 ? 'ad-axis-line' : 'ad-grid-line'} />
              <text x={left - 8} y={y(t) + 4} textAnchor="end" className="ad-tick">
                {t}
              </text>
            </g>
          ))}
          <polyline points={points.map((p, i) => `${x(i)},${y(p.open)}`).join(' ')} className="ad-line" />
          {hovered != null && <line x1={x(hovered)} x2={x(hovered)} y1={top - 8} y2={bottom} className="ad-crosshair" />}
          <circle cx={x(WEEKS - 1)} cy={y(last.open)} r="5" className="ad-line-end" />
          <text x={x(WEEKS - 1)} y={y(last.open) - 10} textAnchor="end" className="ad-line-label">
            {last.open} open
          </text>
          {points.map((p, i) =>
            i % 2 === 1 || i === WEEKS - 1 ? (
              <text key={i} x={x(i)} y={bottom + 18} textAnchor="middle" className="ad-tick">
                {shortDate(p.end)}
              </text>
            ) : null
          )}
          {points.map((p, i) => (
            <rect
              key={`hit-${i}`}
              x={x(i) - (width - left - right) / (WEEKS - 1) / 2}
              y={top - 10}
              width={(width - left - right) / (WEEKS - 1)}
              height={bottom - top + 10}
              className="ad-hit"
              onMouseEnter={() => setHovered(i)}
              onMouseLeave={() => setHovered(null)}
            />
          ))}
        </svg>
        {hovered != null && (
          <div
            className="ad-tooltip"
            style={{ left: `${(x(hovered) / width) * 100}%`, top: `${(y(points[hovered].open) / height) * 100}%` }}
          >
            <b>{shortDate(points[hovered].end)}</b>
            <br />
            {points[hovered].open} open {points[hovered].open === 1 ? 'claim' : 'claims'}
          </div>
        )}
      </div>
    </section>
  )
}
