import './aiSummary.css'

// "AI [Hugging Face · model ▾]" — lists only what the server offers.
export default function AiPicker({ providers, chosen, onChoose, disabled }) {
  if (!providers || providers.length === 0) {
    return null
  }
  return (
    <label className="ai-pick">
      AI
      <select aria-label="Choose the AI" value={chosen ?? ''} onChange={(e) => onChoose(e.target.value)} disabled={disabled}>
        {providers.map((p) => (
          <option key={p.name} value={p.name} title={p.model}>
            {p.displayName}
          </option>
        ))}
      </select>
    </label>
  )
}
