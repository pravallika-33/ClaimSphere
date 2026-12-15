import useEscapeToClose from '../utils/useEscapeToClose'
import './InfoModal.css'

export default function InfoModal({ title, children, onClose }) {
  useEscapeToClose(onClose)
  return (
    <div className="info-modal-backdrop" onClick={onClose}>
      <div className="info-modal card" role="dialog" aria-modal="true" aria-labelledby="info-modal-title" onClick={(event) => event.stopPropagation()}>
        <button type="button" className="info-modal-close" onClick={onClose} aria-label="Close">
          &times;
        </button>
        <h2 className="text-h2" id="info-modal-title">{title}</h2>
        <p className="info-modal-body">{children}</p>
      </div>
    </div>
  )
}
