import { useEffect, useState } from 'react'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import { ADJUSTER_LEVEL_LABELS } from '../../api/enums'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import ChangePassword from '../../components/ChangePassword'
import '../../components/Profile.css'

export default function AdjusterProfile() {
  const { user } = useAuth()
  const [employee, setEmployee] = useState(null)
  const [departmentName, setDepartmentName] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const initial = user?.displayName ? user.displayName[0].toUpperCase() : '?'

  function load() {
    if (user?.employeeId == null) {
      return
    }

    setLoading(true)
    setError(null)
    Promise.all([apiFetch('/employees'), apiFetch('/departments')])
      .then(([employees, departments]) => {
        const me = employees.find((e) => e.id === user.employeeId)
        setEmployee(me ?? null)
        const dept = departments.find((d) => d.id === me?.departmentId)
        setDepartmentName(dept?.name ?? 'Unknown')
      })
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(load, [user?.employeeId])

  return (
    <div>
      <h2 className="page-heading">Profile</h2>
      <p className="page-subtext">Your account details.</p>

      <div className="card profile-header-card">
        <div className="profile-avatar">{initial}</div>
        <div>
          <p className="profile-name">{user?.displayName}</p>
          <p className="page-subtext profile-role">{user?.role}</p>
        </div>
      </div>

      {loading ? (
        <LoadingState label="Loading your profile..." />
      ) : error ? (
        <ErrorState message={error} onRetry={load} />
      ) : (
        <div className="profile-sections">
          <div className="card profile-card">
            <h3>Employee Details</h3>
            <p className="claim-detail">
              <span>Email</span>
              <strong>{employee?.email ?? 'Not available'}</strong>
            </p>
            <p className="claim-detail">
              <span>Department</span>
              <strong>{departmentName}</strong>
            </p>
            <p className="claim-detail">
              <span>Adjuster Level</span>
              <strong>
                {employee?.adjusterLevel != null ? ADJUSTER_LEVEL_LABELS[employee.adjusterLevel] : 'Not applicable'}
              </strong>
            </p>
            <p className="claim-detail">
              <span>Daily Capacity</span>
              <strong>{employee?.dailyCapacity ?? 'Not available'}</strong>
            </p>
          </div>
          <ChangePassword />
        </div>
      )}
    </div>
  )
}
