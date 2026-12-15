import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { useAuth } from '../../context/AuthContext'
import { GENDER_LABELS } from '../../api/enums'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import { ArrowRightIcon, CarIcon } from '../../components/icons'
import ChangePassword from '../../components/ChangePassword'
import './PolicyList.css'
import '../../components/Profile.css'

// Backend DateOnly fields serialize as a bare "yyyy-MM-dd" string, which is exactly what
// <input type="date"> expects, so no conversion is needed for the edit form's value.
function computeAge(dateOfBirth) {
  const [year, month, day] = dateOfBirth.split('-').map(Number)
  const today = new Date()
  let age = today.getFullYear() - year
  const hasHadBirthdayThisYear =
    today.getMonth() + 1 > month || (today.getMonth() + 1 === month && today.getDate() >= day)
  if (!hasHadBirthdayThisYear) {
    age -= 1
  }
  return age
}

function PersonalDetails({ profile, onSaved }) {
  const [editing, setEditing] = useState(false)
  const [dateOfBirth, setDateOfBirth] = useState(profile.dateOfBirth ?? '')
  const [gender, setGender] = useState(profile.gender ?? '')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState(null)

  function handleEdit() {
    setDateOfBirth(profile.dateOfBirth ?? '')
    setGender(profile.gender ?? '')
    setError(null)
    setEditing(true)
  }

  function handleSave(event) {
    event.preventDefault()
    setSaving(true)
    setError(null)

    apiFetch('/customers/me', {
      method: 'PUT',
      body: JSON.stringify({
        dateOfBirth: dateOfBirth || null,
        gender: gender === '' ? null : Number(gender),
      }),
    })
      .then((updated) => {
        onSaved(updated)
        setEditing(false)
      })
      .catch((err) => setError(err.message))
      .finally(() => setSaving(false))
  }

  if (editing) {
    return (
      <div className="card profile-card">
        <h3>Personal Details</h3>
        <form onSubmit={handleSave}>
          {error && <p className="error-text">{error}</p>}
          <div className="form-row">
            <label>
              Date of Birth
              <input
                type="date"
                value={dateOfBirth}
                onChange={(e) => setDateOfBirth(e.target.value)}
              />
            </label>
            <label>
              Gender
              <select value={gender} onChange={(e) => setGender(e.target.value)}>
                <option value="">Prefer not to say</option>
                {GENDER_LABELS.map((label, index) => (
                  <option key={label} value={index}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <div className="profile-form-actions">
            <button type="submit" disabled={saving}>
              {saving ? 'Saving...' : 'Save'}
            </button>
            <button
              type="button"
              className="button-secondary"
              onClick={() => setEditing(false)}
              disabled={saving}
            >
              Cancel
            </button>
          </div>
        </form>
      </div>
    )
  }

  return (
    <div className="card profile-card">
      <div className="profile-card-heading-row">
        <h3>Personal Details</h3>
        <button type="button" className="button-secondary" onClick={handleEdit}>
          Edit
        </button>
      </div>
      <p className="claim-detail">
        <span>Email</span>
        <strong>{profile.email}</strong>
      </p>
      <p className="claim-detail">
        <span>Age</span>
        <strong>{profile.dateOfBirth ? `${computeAge(profile.dateOfBirth)}` : 'Not provided'}</strong>
      </p>
      <p className="claim-detail">
        <span>Gender</span>
        <strong>{profile.gender != null ? GENDER_LABELS[profile.gender] : 'Not provided'}</strong>
      </p>
    </div>
  )
}

function VehiclesCard({ vehicles }) {
  return (
    <div className="card profile-card">
      <h3>My Vehicles</h3>
      {vehicles.length === 0 ? (
        <p className="page-subtext">No vehicles on file.</p>
      ) : (
        <ul className="policy-row-list">
          {vehicles.map((vehicle) => (
            <li
              className={`policy-row ${vehicle.isActive ? 'policy-row-active' : 'policy-row-inactive'}`}
              key={vehicle.vehicleId}
            >
              <div className="policy-row-top">
                <CarIcon className="policy-row-icon" />
                <div className="policy-row-info">
                  <span className="policy-row-vehicle">{vehicle.vehicleName}</span>
                  <span className="policy-row-number">Policy #{vehicle.policyNumber}</span>
                </div>
                <span className={vehicle.isActive ? 'badge badge-success' : 'badge badge-warning'}>
                  {vehicle.isActive ? 'Active' : 'Inactive'}
                </span>
              </div>
              <div className="policy-row-bottom">
                <span />
                <Link className="policy-row-details-link" to={`/customer/policies/${vehicle.policyId}`}>
                  See Details
                  <ArrowRightIcon />
                </Link>
              </div>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

export default function Profile() {
  const { user } = useAuth()
  const [profile, setProfile] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const initial = user?.displayName ? user.displayName[0].toUpperCase() : '?'

  function load() {
    setLoading(true)
    setError(null)
    apiFetch('/customers/me')
      .then(setProfile)
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }

  useEffect(load, [])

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
          <PersonalDetails profile={profile} onSaved={setProfile} />
          <VehiclesCard vehicles={profile.vehicles} />
          <ChangePassword />
        </div>
      )}
    </div>
  )
}
