import './states.css'

export default function LoadingState({ label = 'Loading...' }) {
  return (
    <div className="state-loading" aria-live="polite">
      <span className="state-spinner" aria-hidden="true" />
      <span>{label}</span>
    </div>
  )
}
