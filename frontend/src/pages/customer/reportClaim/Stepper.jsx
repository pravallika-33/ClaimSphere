import './Stepper.css'

const STEPS = ['Claim Details', 'Review & Submit']

export default function Stepper({ currentStep }) {
  return (
    <ul className="report-claim-stepper">
      {STEPS.map((label, index) => {
        const stepNumber = index + 1
        const state =
          stepNumber < currentStep ? 'done' : stepNumber === currentStep ? 'current' : 'future'
        return (
          <li key={label} className={`report-claim-step report-claim-step-${state}`}>
            <span className="report-claim-step-circle">{state === 'done' ? '✓' : ''}</span>
            <span className="report-claim-step-label">{label}</span>
          </li>
        )
      })}
    </ul>
  )
}
