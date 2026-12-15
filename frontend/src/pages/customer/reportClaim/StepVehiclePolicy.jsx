import { PRODUCT_LINE_LABELS, VEHICLE_CLASS_LABELS, formatHome, formatVehicle, policyVehicles } from '../../../api/enums'

// One choice per insured vehicle on each active policy, so a policy covering two cars
// shows both and the customer picks the one involved. A Homeowners policy adds its home
// (LOB Phase 4b), chosen with no vehicle.
export default function StepVehiclePolicy({ policies, loading, selectedPolicyId, selectedVehicleId, onSelect }) {
  if (loading) {
    return <p className="page-subtext">Loading your policies...</p>
  }

  const options = policies.flatMap((policy) => policyVehicles(policy).map((vehicle) => ({ policy, vehicle })))
  const homes = policies.filter((policy) => policy.insuredProperty)

  if (options.length === 0 && homes.length === 0) {
    return <p className="page-subtext">You don't have an active policy to submit a claim against.</p>
  }

  return (
    <div>
      <h3 className="report-claim-question">
        {homes.length > 0 ? 'What is this claim for?' : 'Which insured vehicle is this claim for?'}
      </h3>
      <ul className="report-claim-policy-list">
        {options.map(({ policy, vehicle }) => {
          const selected = selectedPolicyId === policy.id && selectedVehicleId === vehicle.id
          return (
            <li key={`${policy.id}-${vehicle.id}`}>
              <label className={`report-claim-policy-option ${selected ? 'report-claim-policy-option-selected' : ''}`}>
                <input type="radio" name="vehicle" checked={selected} onChange={() => onSelect(policy.id, vehicle.id)} />
                <span className="report-claim-policy-info">
                  <span className="report-claim-policy-vehicle">{formatVehicle(vehicle)}</span>
                  <span className="report-claim-policy-number">
                    Policy #{policy.policyNumber} &bull; {VEHICLE_CLASS_LABELS[vehicle.vehicleClass]} &bull; {vehicle.licensePlate}
                  </span>
                </span>
                <span className="badge badge-success">Active</span>
              </label>
            </li>
          )
        })}
        {homes.map((policy) => {
          const selected = selectedPolicyId === policy.id && selectedVehicleId == null
          return (
            <li key={`${policy.id}-home`}>
              <label className={`report-claim-policy-option ${selected ? 'report-claim-policy-option-selected' : ''}`}>
                <input type="radio" name="vehicle" checked={selected} onChange={() => onSelect(policy.id, null)} />
                <span className="report-claim-policy-info">
                  <span className="report-claim-policy-vehicle">⌂ {formatHome(policy.insuredProperty)}</span>
                  <span className="report-claim-policy-number">Policy #{policy.policyNumber} &bull; {PRODUCT_LINE_LABELS[policy.productLine]}</span>
                </span>
                <span className="badge badge-success">Active</span>
              </label>
            </li>
          )
        })}
      </ul>
    </div>
  )
}
