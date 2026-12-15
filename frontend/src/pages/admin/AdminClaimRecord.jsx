import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import ClaimRecordView from './ClaimRecordView'
import usePageTitle from '../../utils/usePageTitle'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'

// Stage 5: any claim, read-only, for the admin: its facts, money record and status history.
export default function AdminClaimRecord() {
  const { id } = useParams()
  const [record, setRecord] = useState(null)
  const [error, setError] = useState(null)
  usePageTitle(record ? `Claim ${record.claimNumber}` : 'Claim')

  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    apiFetch(`/claims/${id}/record`)
      .then(setRecord)
      .catch((err) => setError(err.message))
  }, [id, attempt])

  function retry() {
    setError(null)
    setAttempt((n) => n + 1)
  }

  return (
    <div className="admin-page">
      {record ? (
        <Link to={`/admin/policies/${record.policyId}`} className="cs-back">&larr; Back to policy {record.policyNumber}</Link>
      ) : (
        <Link to="/admin/policies" className="cs-back">&larr; Back to policies</Link>
      )}
      {error && <ErrorState message={error} onRetry={retry} />}
      {!record && !error && <LoadingState label="Loading claim..." />}
      {record && <ClaimRecordView record={record} readOnlyNote="Read-only. These are the numbers the loss run adds up." />}
    </div>
  )
}
