import { TIMELINE_STAGES, getStageStates } from './progressSteps'
import './ClaimProgress.css'

export function ClaimTimeline({ claim, settlement }) {
  const states = getStageStates(claim, settlement)

  return (
    <ul className="claim-timeline">
      {TIMELINE_STAGES.map((stage, index) => {
        const state = states[index]
        return (
          <li key={stage} className={`claim-timeline-step claim-timeline-step-${state}`}>
            <span className="claim-timeline-circle">{state === 'done' ? '✓' : state === 'skipped' ? '–' : ''}</span>
            <span className="claim-timeline-label">{stage}</span>
            {state === 'skipped' && <span className="claim-timeline-note">Not applicable</span>}
          </li>
        )
      })}
    </ul>
  )
}
