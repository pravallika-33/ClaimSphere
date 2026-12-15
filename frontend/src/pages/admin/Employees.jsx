import { useEffect, useState } from 'react'
import { apiFetch } from '../../api/apiClient'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import { EMPLOYEE_ROLE_LABELS, ADJUSTER_LEVEL_LABELS, PRODUCT_FAMILY, PRODUCT_FAMILY_LABELS } from '../../api/enums'

// The kinds of claim an adjuster handles (LOB Phase 4b; Liability and Workers' Comp from stage 5). Only car
// and home claims are reported in the app, so only those lines warn when nobody can take them.
const CLAIM_FAMILIES = [
  { family: PRODUCT_FAMILY.AUTO, label: 'Auto', claims: 'car claims', warn: true },
  { family: PRODUCT_FAMILY.PROPERTY, label: 'Property', claims: 'home claims', warn: true },
  { family: PRODUCT_FAMILY.LIABILITY, label: 'Liability', claims: 'liability claims', warn: false },
  { family: PRODUCT_FAMILY.WORKERS_COMP, label: "Workers' Comp", claims: "workers' comp claims", warn: false },
]
const ADJUSTER = 0
const SENIOR = 1

// A line with no active adjuster can't take new claims; one with no senior can't take High claims.
function routingWarnings(employees) {
  const active = employees.filter((e) => e.role === ADJUSTER && e.isActive)
  return CLAIM_FAMILIES.filter((f) => f.warn).flatMap(({ family, label, claims }) => {
    const handlers = active.filter((e) => (e.specialties ?? []).includes(family))
    if (handlers.length === 0) return [`No active adjuster handles ${label} claims: new ${claims} will wait until someone does.`]
    if (!handlers.some((e) => e.adjusterLevel === SENIOR))
      return [`No active senior adjuster handles ${label} claims: High-severity ${claims} will wait until one does.`]
    return []
  })
}
import './Employees.css'

const initialForm = {
  firstName: '',
  lastName: '',
  email: '',
  role: 0,
  adjusterLevel: 1,
  departmentId: '',
  dailyCapacity: 5,
  isActive: true,
}

export default function Employees() {
  const [employees, setEmployees] = useState([])
  const [departments, setDepartments] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const [form, setForm] = useState(initialForm)
  const [formError, setFormError] = useState(null)
  const [submitting, setSubmitting] = useState(false)

  const [editingId, setEditingId] = useState(null)
  const [editForm, setEditForm] = useState({})
  const [editError, setEditError] = useState(null)
  const [savingEdit, setSavingEdit] = useState(false)
  const [attempt, setAttempt] = useState(0)

  function retry() {
    setError(null)
    setLoading(true)
    setAttempt((n) => n + 1)
  }

  useEffect(() => {
    Promise.all([apiFetch('/employees'), apiFetch('/departments')])
      .then(([employeesData, departmentsData]) => {
        setEmployees(employeesData)
        setDepartments(departmentsData)
        if (departmentsData.length > 0) {
          setForm((prev) => ({ ...prev, departmentId: departmentsData[0].id }))
        }
      })
      .catch((err) => setError(err.message))
      .finally(() => setLoading(false))
  }, [attempt])

  function departmentName(id) {
    const dept = departments.find((d) => d.id === id)
    return dept ? dept.name : `Department ${id}`
  }

  function handleFormChange(event) {
    const { name, value, type, checked } = event.target
    setForm((prev) => ({ ...prev, [name]: type === 'checkbox' ? checked : value }))
  }

  function handleAddEmployee(event) {
    event.preventDefault()
    setFormError(null)
    setSubmitting(true)

    apiFetch('/employees', {
      method: 'POST',
      body: JSON.stringify({
        firstName: form.firstName,
        lastName: form.lastName,
        email: form.email,
        role: Number(form.role),
        adjusterLevel: Number(form.role) === 1 ? null : Number(form.adjusterLevel),
        departmentId: Number(form.departmentId),
        dailyCapacity: Number(form.dailyCapacity),
        isActive: form.isActive,
      }),
    })
      .then((employee) => {
        setEmployees((prev) => [...prev, employee])
        setForm((prev) => ({ ...initialForm, departmentId: prev.departmentId }))
      })
      .catch((err) => setFormError(err.message))
      .finally(() => setSubmitting(false))
  }

  function startEdit(employee) {
    setEditingId(employee.id)
    setEditError(null)
    setEditForm({
      adjusterLevel: employee.adjusterLevel ?? '',
      dailyCapacity: employee.dailyCapacity,
      isActive: employee.isActive,
      specialties: employee.specialties ?? [],
    })
  }

  function cancelEdit() {
    setEditingId(null)
    setEditError(null)
  }

  function handleEditChange(event) {
    const { name, value, type, checked } = event.target
    setEditForm((prev) => ({ ...prev, [name]: type === 'checkbox' ? checked : value }))
  }

  function toggleSpecialty(family) {
    setEditForm((prev) => ({
      ...prev,
      specialties: prev.specialties.includes(family) ? prev.specialties.filter((f) => f !== family) : [...prev.specialties, family],
    }))
  }

  function saveEdit(employee) {
    const employeeId = employee.id
    const specialtiesChanged =
      employee.role === ADJUSTER && [...editForm.specialties].sort().join() !== [...(employee.specialties ?? [])].sort().join()
    if (employee.role === ADJUSTER && editForm.specialties.length === 0) {
      setEditError('Choose at least one kind of claim this adjuster handles.')
      return
    }
    setEditError(null)
    setSavingEdit(true)

    apiFetch(`/employees/${employeeId}`, {
      method: 'PATCH',
      body: JSON.stringify({
        adjusterLevel: editForm.adjusterLevel === '' ? null : Number(editForm.adjusterLevel),
        dailyCapacity: Number(editForm.dailyCapacity),
        isActive: editForm.isActive,
      }),
    })
      .then((updated) =>
        specialtiesChanged
          ? apiFetch(`/employees/${employeeId}/specialties`, {
              method: 'PUT',
              body: JSON.stringify({ families: editForm.specialties }),
            })
          : updated,
      )
      .then((updatedEmployee) => {
        setEmployees((prev) => prev.map((e) => (e.id === employeeId ? updatedEmployee : e)))
        setEditingId(null)
      })
      .catch((err) => setEditError(err.message))
      .finally(() => setSavingEdit(false))
  }

  if (loading) {
    return (
      <div className="admin-page">
      <div className="cs-ph">
        <div>
          <h1>Employees</h1>
          <div className="cs-ph-sub">
            Adjusters and admins, their level, department and capacity. Capacity is in points: a Low claim is 1, Medium 2, High 3, and
            half while it waits on the customer. Setting an adjuster inactive moves their open claims to colleagues.
          </div>
        </div>
      </div>
        <LoadingState label="Loading employees..." />
      </div>
    )
  }

  if (error) {
    return (
      <div className="admin-page">
      <div className="cs-ph">
        <div>
          <h1>Employees</h1>
          <div className="cs-ph-sub">
            Adjusters and admins, their level, department and capacity. Capacity is in points: a Low claim is 1, Medium 2, High 3, and
            half while it waits on the customer. Setting an adjuster inactive moves their open claims to colleagues.
          </div>
        </div>
      </div>
        <ErrorState message={error} onRetry={retry} />
      </div>
    )
  }

  const warnings = routingWarnings(employees)

  return (
    <div className="admin-page">
      <div className="cs-ph">
        <div>
          <h1>Employees</h1>
          <div className="cs-ph-sub">
            Adjusters and admins, their level, department and capacity. Capacity is in points: a Low claim is 1, Medium 2, High 3, and
            half while it waits on the customer. Setting an adjuster inactive moves their open claims to colleagues. A new claim goes only
            to an adjuster who handles its kind (Auto for cars, Property for homes, Liability, Workers' Comp); claims they already have stay with them.
          </div>
        </div>
      </div>

      {warnings.map((warning) => (
        <div className="cs-notice cs-notice-warn" key={warning} role="status">
          <div>{warning}</div>
        </div>
      ))}

      <div className="cs-table-wrap">
        <table className="cs-table employees-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Email</th>
              <th>Role</th>
              <th>Level</th>
              <th>Department</th>
              <th title="The kinds of claim this adjuster is given: Auto (cars), Property (homes)">Handles</th>
              <th title="Most open work at once, in points: Low claim 1, Medium 2, High 3, half while waiting on the customer">Capacity (points)</th>
              <th>Status</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            {employees.map((employee) => {
              const isEditing = editingId === employee.id
              return (
                <tr key={employee.id}>
                  <td>
                    {employee.firstName} {employee.lastName}
                  </td>
                  <td>{employee.email}</td>
                  <td>{EMPLOYEE_ROLE_LABELS[employee.role]}</td>
                  <td>
                    {isEditing && employee.role === 0 ? (
                      <select
                        name="adjusterLevel"
                        value={editForm.adjusterLevel}
                        onChange={handleEditChange}
                      >
                        {ADJUSTER_LEVEL_LABELS.map((label, index) => (
                          <option key={label} value={index}>
                            {label}
                          </option>
                        ))}
                      </select>
                    ) : employee.adjusterLevel !== null && employee.adjusterLevel !== undefined ? (
                      ADJUSTER_LEVEL_LABELS[employee.adjusterLevel]
                    ) : (
                      '—'
                    )}
                  </td>
                  <td>{departmentName(employee.departmentId)}</td>
                  <td>
                    {employee.role !== ADJUSTER ? (
                      '—'
                    ) : isEditing ? (
                      <span className="employee-specialties">
                        {CLAIM_FAMILIES.map(({ family, label }) => (
                          <label className="inline-checkbox" key={family}>
                            <input
                              type="checkbox"
                              checked={editForm.specialties.includes(family)}
                              onChange={() => toggleSpecialty(family)}
                              aria-label={`${employee.firstName} handles ${label} claims`}
                            />
                            {label}
                          </label>
                        ))}
                      </span>
                    ) : (
                      (employee.specialties ?? []).map((f) => PRODUCT_FAMILY_LABELS[f]).join(', ') || '—'
                    )}
                  </td>
                  <td>
                    {isEditing ? (
                      <input
                        type="number"
                        name="dailyCapacity"
                        value={editForm.dailyCapacity}
                        onChange={handleEditChange}
                        min="0"
                        className="capacity-input"
                      />
                    ) : (
                      employee.dailyCapacity
                    )}
                  </td>
                  <td>
                    {isEditing ? (
                      <label className="inline-checkbox">
                        <input
                          type="checkbox"
                          name="isActive"
                          checked={editForm.isActive}
                          onChange={handleEditChange}
                        />
                        Active
                      </label>
                    ) : (
                      <span className={`cs-badge ${employee.isActive ? 'cs-badge-green' : 'cs-badge-grey'}`}>
                        {employee.isActive ? 'Active' : 'Inactive'}
                      </span>
                    )}
                  </td>
                  <td>
                    {isEditing ? (
                      <div className="employee-row-actions">
                        <button onClick={() => saveEdit(employee)} disabled={savingEdit}>
                          Save
                        </button>
                        <button className="button-secondary" onClick={cancelEdit}>
                          Cancel
                        </button>
                      </div>
                    ) : (
                      <button type="button" className="cs-link" onClick={() => startEdit(employee)}>
                        Edit
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
        {editError && <p className="error-text">{editError}</p>}
      </div>

      <section className="cs-panel cs-panel-section add-employee-card">
        <p className="cs-label">Add employee</p>
        <form className="add-employee-form" onSubmit={handleAddEmployee}>
          {formError && <p className="error-text">{formError}</p>}

          <div className="form-row">
            <label>
              First Name
              <input
                type="text"
                name="firstName"
                value={form.firstName}
                onChange={handleFormChange}
                required
              />
            </label>
            <label>
              Last Name
              <input
                type="text"
                name="lastName"
                value={form.lastName}
                onChange={handleFormChange}
                required
              />
            </label>
          </div>

          <label>
            Email
            <input type="email" name="email" value={form.email} onChange={handleFormChange} required />
          </label>

          <div className="form-row">
            <label>
              Role
              <select name="role" value={form.role} onChange={handleFormChange}>
                {EMPLOYEE_ROLE_LABELS.map((label, index) => (
                  <option key={label} value={index}>
                    {label}
                  </option>
                ))}
              </select>
            </label>

            {Number(form.role) === 0 && (
              <label>
                Adjuster Level
                <select name="adjusterLevel" value={form.adjusterLevel} onChange={handleFormChange}>
                  {ADJUSTER_LEVEL_LABELS.map((label, index) => (
                    <option key={label} value={index}>
                      {label}
                    </option>
                  ))}
                </select>
              </label>
            )}
          </div>

          <div className="form-row">
            <label>
              Department
              <select
                name="departmentId"
                value={form.departmentId}
                onChange={handleFormChange}
                required
              >
                {departments.map((dept) => (
                  <option key={dept.id} value={dept.id}>
                    {dept.name}
                  </option>
                ))}
              </select>
            </label>

            <label>
              Capacity (points)
              <input
                type="number"
                name="dailyCapacity"
                value={form.dailyCapacity}
                onChange={handleFormChange}
                min="0"
                required
              />
            </label>
          </div>

          <label className="inline-checkbox">
            <input
              type="checkbox"
              name="isActive"
              checked={form.isActive}
              onChange={handleFormChange}
            />
            Active
          </label>

          <button type="submit" className="cs-btn ae-submit" disabled={submitting}>
            {submitting ? 'Adding...' : 'Add Employee'}
          </button>
        </form>
      </section>
    </div>
  )
}
