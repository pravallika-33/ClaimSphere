import './states.css'

export default function EmptyState({ message, actionLabel, onAction }) {
  return (
    <div className="state-empty">
      <p>{message}</p>
      {actionLabel && onAction && (
        <button type="button" onClick={onAction}>
          {actionLabel}
        </button>
      )}
    </div>
  )
}
