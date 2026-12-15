import { useCallback, useEffect, useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import {
  CLAIM_STATUS,
  CLAIM_STATUS_LABELS,
  CLAIM_SEVERITY_LABELS,
  COVERAGE_TYPE_LABELS,
  VEHICLE_CLASS_LABELS,
  formatHome,
  formatLoss,
  formatVehicle,
  isHomeClaim,
  isCommercialClaim,
  ACTIVITY_ACTION,
} from '../../api/enums'
import { formatEventDate } from '../../utils/formatDate'
import OverviewTab from './claimReview/OverviewTab'
import RiskTab from './claimReview/RiskTab'
import VerificationTab from './claimReview/VerificationTab'
import EvaluationTab from './claimReview/EvaluationTab'
import HomeEvaluationTab from './claimReview/HomeEvaluationTab'
import DecisionTab from './claimReview/DecisionTab'
import RequestInfoModal from './claimReview/RequestInfoModal'
import { RiskPill } from './claimReview/RiskLevel'
import ClaimRecordView from '../admin/ClaimRecordView'
import usePageTitle from '../../utils/usePageTitle'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import './ClaimReview.css'

const TABS = [
  { id: 'overview', label: 'Overview' },
  { id: 'risk', label: 'Risk' },
  { id: 'verification', label: 'Verification' },
  { id: 'evaluation', label: 'Evaluation' },
  { id: 'decision', label: 'Decision' },
]

const SEVERITY_DOT = ['cs-dot-low', 'cs-dot-med', 'cs-dot-high']

const STATUS_BADGE = {
  [CLAIM_STATUS.UNDER_REVIEW]: 'cs-badge-purple',
  [CLAIM_STATUS.MORE_INFO_REQUIRED]: 'cs-badge-teal',
  [CLAIM_STATUS.APPROVED]: 'cs-badge-green',
  [CLAIM_STATUS.SETTLEMENT_IN_PROGRESS]: 'cs-badge-green',
  [CLAIM_STATUS.DENIED]: 'cs-badge-red',
}

function loadClaimReview(claimId) {
  // All endpoints are server-scoped to the assigned adjuster. Documents are filtered to this
  // claim by the server (?claimId); notes and requests are narrowed to it here.
  return Promise.all([
    apiFetch(`/claims/${claimId}`),
    apiFetch(`/claims/${claimId}/activity`),
    apiFetch('/claimnotes'),
    apiFetch('/informationrequests'),
    apiFetch(`/claimdocuments?claimId=${claimId}`),
  ]).then(([claim, activity, notes, infoRequests, documents]) => ({
    claim,
    activity,
    notes: notes.filter((n) => n.claimId === claimId),
    infoRequests: infoRequests.filter((r) => r.claimId === claimId),
    documents,
  }))
}

export default function ClaimReview() {
  const { id } = useParams()
  const claimId = Number(id)

  const [data, setData] = useState(null)
  usePageTitle(data?.claim ? `Review ${data.claim.claimNumber}` : 'Claim review')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  const [actionError, setActionError] = useState(null)
  const [actionLoading, setActionLoading] = useState(false)
  const [activeTab, setActiveTab] = useState('overview')
  // null = closed; otherwise the request form's starting values ({} from the header button).
  const [requesting, setRequesting] = useState(null)
  // The risk level (B2b): worked out again whenever the claim reloads.
  const [risk, setRisk] = useState(null)
  const [referring, setReferring] = useState(false)
  const [preferDeny, setPreferDeny] = useState(false)

  const reload = useCallback(
    () =>
      loadClaimReview(claimId)
        .then(setData)
        .catch((err) => setError(err.message)),
    [claimId]
  )

  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    loadClaimReview(claimId)
      .then(setData)
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }, [claimId, attempt])

  function retry() {
    setError(null)
    setLoading(true)
    setAttempt((n) => n + 1)
  }

  useEffect(() => {
    // Home claims (LOB Phase 4b) have no risk level yet.
    if (!data?.claim || isHomeClaim(data.claim) || isCommercialClaim(data.claim)) return
    let current = true
    apiFetch(`/claims/${claimId}/risk`)
      .then((r) => current && setRisk(r))
      .catch(() => {})
    return () => {
      current = false
    }
  }, [claimId, data?.claim])

  // Every workflow action goes through the existing endpoints, then reloads the full claim
  // (action responses are the bare entity, without customer/policy/coverages).
  const runAction = useCallback(
    (path, body) => {
      setActionError(null)
      setActionLoading(true)
      return apiFetch(`/claims/${claimId}/${path}`, {
        method: 'POST',
        body: body ? JSON.stringify(body) : undefined,
      })
        .then(reload)
        .catch((err) => {
          setActionError(err.message)
          throw err
        })
        .finally(() => setActionLoading(false))
    },
    [claimId, reload]
  )

  if (loading) {
    return <LoadingState label="Loading claim..." />
  }

  if (error || !data) {
    return (
      <div className="cr-page">
        <ErrorState message={error ?? 'Claim not found.'} onRetry={retry} />
        <Link to="/adjuster/claims" className="cs-back">&larr; Back to claims</Link>
      </div>
    )
  }

  const { claim } = data
  const isHome = isHomeClaim(claim)

  // Stage 5: Liability and Workers' Comp claims have no review steps; the adjuster sees them read-only.
  if (isCommercialClaim(claim)) {
    return <CommercialClaim claimId={claimId} />
  }
  const customerName = claim.customer ? `${claim.customer.firstName} ${claim.customer.lastName}` : 'Unknown customer'
  const coverageNames = (claim.claimCoverages ?? [])
    .map((cc) => COVERAGE_TYPE_LABELS[cc.policyCoverage?.coverageType])
    .filter(Boolean)

  // A repair estimate read after submitting can change severity (and move a still-New claim to
  // a senior adjuster). The latest such change, from the claim's activity (newest first).
  const severityChange = data.activity.find((a) => a.action === ACTIVITY_ACTION.SEVERITY_CHANGED)
  const movedToSenior = data.activity.find((a) => a.action === ACTIVITY_ACTION.CLAIM_ASSIGNED && a.reason?.startsWith('Severity raised'))
  const movedForRisk = data.activity.find((a) => a.action === ACTIVITY_ACTION.CLAIM_ASSIGNED && a.reason?.startsWith('High risk'))
  const canRefer =
    risk && !risk.underInvestigation && [CLAIM_STATUS.NEW, CLAIM_STATUS.UNDER_REVIEW, CLAIM_STATUS.MORE_INFO_REQUIRED].includes(claim.status)

  // Identity facts appear once, here, for every tab.
  const stats = [
    ['Customer', customerName],
    ['Policy', claim.policy?.policyNumber ?? '—'],
    isHome
      ? ['Home', `⌂ ${formatHome(claim.property.insuredProperty)}`]
      : [
          'Vehicle',
          claim.vehicle ? (
            <>
              {formatVehicle(claim.vehicle)}
              <span className="cs-tag">{VEHICLE_CLASS_LABELS[claim.vehicle.vehicleClass]}</span>
            </>
          ) : (
            '—'
          ),
        ],
    ['Coverage', coverageNames.join(', ') || 'None recorded'],
    [
      'Severity',
      <>
        <span className={`cs-dot ${SEVERITY_DOT[claim.severity]}`} />
        {CLAIM_SEVERITY_LABELS[claim.severity]}
        {severityChange && <span className="cs-tag">was {severityChange.previousState}</span>}
      </>,
    ],
    [
      'Reported loss',
      <>
        {formatLoss(claim.estimatedLossAmount)}
        {claim.lossFromEstimate && <span className="cs-tag">from estimate</span>}
      </>,
    ],
  ]

  function handleRequestInfo(body) {
    // A request about an evidence-check finding is linked to it, so the answer shows there.
    runAction('request-more-info', requesting?.evidenceFindingKey ? { ...body, evidenceFindingKey: requesting.evidenceFindingKey } : body)
      .then(() => setRequesting(null))
      .catch(() => {})
  }

  return (
    <div className="cr-page">
      <Link to="/adjuster/claims" className="cs-back">&larr; Back to claims</Link>

      <div className="cs-ph">
        <div>
          <h1>
            {claim.claimNumber}{' '}
            <span className={`cs-badge ${STATUS_BADGE[claim.status] ?? 'cs-badge-grey'}`}>{CLAIM_STATUS_LABELS[claim.status]}</span>{' '}
            <RiskPill risk={risk} open={activeTab === 'risk'} onToggle={() => setActiveTab('risk')} />
          </h1>
          <div className="cs-ph-sub">
            {claim.incidentTypeLabel} · reported {formatEventDate(claim.createdAt)}
          </div>
        </div>
        <div className="cs-row">
          {claim.status === CLAIM_STATUS.UNDER_REVIEW && (
            <button type="button" className="cs-btn cs-btn-ghost" onClick={() => setRequesting({})}>
              Request information
            </button>
          )}
          {canRefer && !referring && (
            <button type="button" className="cs-btn cs-btn-ghost" onClick={() => {
              setReferring(true)
              setActiveTab('risk')
            }}>
              Refer for investigation
            </button>
          )}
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

      {risk?.openInvestigation && activeTab !== 'risk' && (
        <div className="cs-notice cs-notice-info">
          <div>
            <b>Under investigation.</b> Approval is blocked until it&apos;s closed.
          </div>
          <div className="cs-row">
            <button type="button" className="cs-link" onClick={() => setActiveTab('risk')}>
              Open the Risk tab
            </button>
          </div>
        </div>
      )}

      {movedForRisk && claim.status === CLAIM_STATUS.NEW && (
        <div className="cs-notice cs-notice-info">
          <div>
            The claim moved from {movedForRisk.previousState} to {movedForRisk.newState}, because high-risk claims go to a senior adjuster.
          </div>
        </div>
      )}

      {severityChange && (
        <div className="cs-notice cs-notice-info">
          <div>
            <b>
              Severity changed from {severityChange.previousState} to {severityChange.newState}
              {severityChange.reason ? `: ${severityChange.reason}.` : '.'}
            </b>{' '}
            {movedToSenior &&
              `The claim moved from ${movedToSenior.previousState} to ${movedToSenior.newState}, because High claims go to a senior adjuster.`}
          </div>
        </div>
      )}

      {actionError && <p className="error-text">{actionError}</p>}

      {claim.status === CLAIM_STATUS.NEW && (
        <div className="cs-notice cs-notice-info">
          <div>This claim has not been reviewed yet. Start the review to begin verification.</div>
          <div className="cs-row">
            <button className="cs-btn" onClick={() => runAction('start-review').catch(() => {})} disabled={actionLoading}>
              Start review
            </button>
          </div>
        </div>
      )}
      {claim.status === CLAIM_STATUS.MORE_INFO_REQUIRED && (
        <div className="cs-notice cs-notice-info">
          <div>Waiting on the customer for more information. Resume the review to continue.</div>
          <div className="cs-row">
            <button className="cs-btn" onClick={() => runAction('resume-review').catch(() => {})} disabled={actionLoading}>
              Resume review
            </button>
          </div>
        </div>
      )}

      <div>
        <nav className="cs-tabs" role="tablist" aria-label="Claim review">
          {TABS.map((tab) => (
            <button
              key={tab.id}
              type="button"
              role="tab"
              aria-selected={activeTab === tab.id}
              className={`cs-tab${activeTab === tab.id ? ' cs-tab-on' : ''}`}
              onClick={() => setActiveTab(tab.id)}
            >
              {tab.label}
            </button>
          ))}
        </nav>
      </div>

      {activeTab === 'overview' && (
        <OverviewTab claim={claim} activity={data.activity} notes={data.notes} documents={data.documents} reload={reload} />
      )}
      {activeTab === 'risk' && isHome && (
        <NotForHomesYet>
          <b>The risk checks are built for car claims.</b> The evidence check, risk signals, the risk level and automatic approval
          aren&apos;t available for home claims yet. Review the documents and the story yourself on the Verification tab.
        </NotForHomesYet>
      )}
      {activeTab === 'evaluation' && isHome && (
        <HomeEvaluationTab
          claim={claim}
          documents={data.documents}
          infoRequests={data.infoRequests}
          reload={reload}
          onContinue={() => setActiveTab('decision')}
          onOpenVerification={() => setActiveTab('verification')}
        />
      )}
      {activeTab === 'risk' && !isHome && (
        <RiskTab
          claim={claim}
          documents={data.documents}
          risk={risk}
          referring={referring}
          onReferring={setReferring}
          onRiskChanged={(next) => {
            setRisk(next)
            reload()
          }}
          onFraudConfirmed={() => {
            setPreferDeny(true)
            setActiveTab('decision')
          }}
          onRequestCorrection={(prefill) => setRequesting(prefill)}
          reload={reload}
        />
      )}
      {activeTab === 'verification' && (
        <VerificationTab
          claim={claim}
          documents={data.documents}
          infoRequests={data.infoRequests}
          runAction={runAction}
          actionLoading={actionLoading}
          onContinue={() => setActiveTab('evaluation')}
          onRequestCorrection={(prefill) => setRequesting(prefill)}
          reload={reload}
        />
      )}
      {activeTab === 'evaluation' && !isHome && (
        <EvaluationTab
          claim={claim}
          documents={data.documents}
          infoRequests={data.infoRequests}
          reload={reload}
          onContinue={() => setActiveTab('decision')}
          onOpenVerification={() => setActiveTab('verification')}
          initialChoice={preferDeny ? 'deny' : null}
        />
      )}
      {activeTab === 'decision' && (
        <DecisionTab
          claim={claim}
          infoRequests={data.infoRequests}
          runAction={runAction}
          actionLoading={actionLoading}
          onOpenVerification={() => setActiveTab('verification')}
        />
      )}

      {requesting && (
        <RequestInfoModal
          onSubmit={handleRequestInfo}
          onClose={() => setRequesting(null)}
          submitting={actionLoading}
          initialMessage={requesting.message}
          initialDocTypes={requesting.documentTypes}
          isHome={isHome}
        />
      )}
    </div>
  )
}

function NotForHomesYet({ children }) {
  return (
    <div className="cs-notice cs-notice-info">
      <div>{children}</div>
    </div>
  )
}

// A Liability or Workers' Comp claim (stage 5), read-only: its facts, money record and status history.
function CommercialClaim({ claimId }) {
  const [record, setRecord] = useState(null)
  const [error, setError] = useState(null)
  useEffect(() => {
    apiFetch(`/claims/${claimId}/record`)
      .then(setRecord)
      .catch((err) => setError(err.message))
  }, [claimId])
  return (
    <div className="cr-page">
      <Link to="/adjuster/claims" className="cs-back">&larr; Back to claims</Link>
      {error && <p className="error-text">{error}</p>}
      {!record && !error && <p>Loading claim...</p>}
      {record && (
        <ClaimRecordView
          record={record}
          readOnlyNote="Read-only: Liability and Workers' Comp claims have no review steps in ClaimSphere yet."
        />
      )}
    </div>
  )
}
