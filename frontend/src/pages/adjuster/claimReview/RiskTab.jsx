import { useEffect, useState } from 'react'
import { apiFetch, apiFetchBlob } from '../../../api/apiClient'
import EvidenceCheckPanel from './EvidenceCheckPanel'
import IncidentTypeCorrection from './IncidentTypeCorrection'
import RiskSignalsPanel from './RiskSignalsPanel'
import { RiskPanel } from './RiskLevel'
import { topicWords } from './evidenceCheck'

// Risk: everything about whether a claim might not be genuine, in one place. The risk level with
// its reasons and any investigation, then the evidence check (this claim's story against its own
// documents), then the risk signals (rules and machine learning across all claims). Nothing here
// decides the claim; the adjuster does.
export default function RiskTab({ claim, documents, risk, referring, onReferring, onRiskChanged, onFraudConfirmed, onRequestCorrection, reload }) {
  const [evidence, setEvidence] = useState(null)
  const [signals, setSignals] = useState(null)
  const [correctingType, setCorrectingType] = useState(false)
  const [error, setError] = useState(null)

  useEffect(() => {
    let current = true
    apiFetch(`/claims/${claim.id}/evidence-check`)
      .then((e) => current && setEvidence(e))
      .catch((err) => current && setError(err.message))
    return () => {
      current = false
    }
  }, [claim.id, claim.status, documents])

  // Signals look across all claims (and may look a shop up), so they load on their own.
  useEffect(() => {
    let current = true
    apiFetch(`/claims/${claim.id}/risk-signals`)
      .then((r) => current && setSignals(r))
      .catch(() => current && setSignals({ signals: [], checks: [] }))
    return () => {
      current = false
    }
  }, [claim.id, claim.status, documents])

  function viewDocument(documentId) {
    setError(null)
    apiFetchBlob(`/claimdocuments/${documentId}/file`)
      .then((blob) => window.open(URL.createObjectURL(blob), '_blank', 'noopener'))
      .catch((err) => setError(err.message))
  }

  return (
    <div className="ev-main">
      {error && <p className="error-text">{error}</p>}

      <section className="cs-panel" aria-labelledby="rt-level">
        <div className="cs-panel-section">
          <p className="cs-label" id="rt-level">
            <span>Risk level</span>
          </p>
          {risk ? (
            <RiskPanel
              claim={claim}
              risk={risk}
              showReasons
              referring={referring}
              onReferring={onReferring}
              onChanged={onRiskChanged}
              onFraudConfirmed={onFraudConfirmed}
            />
          ) : (
            <p className="cs-hint">Working out the risk level…</p>
          )}
        </div>
      </section>

      {evidence ? (
        <>
          <EvidenceCheckPanel
            claim={claim}
            evidence={evidence}
            documents={documents}
            onChanged={(next) => (next ? setEvidence(next) : reload())}
            onViewDocument={viewDocument}
            onCorrectType={() => setCorrectingType(true)}
            onAskCustomer={(finding) =>
              onRequestCorrection({
                // Only the topic: the finding's wording is internal. The adjuster writes the question.
                message: `We're checking the documents for your claim and have a question about ${topicWords(finding.topic)}: `,
                documentTypes: [],
                evidenceFindingKey: finding.key,
              })
            }
          />
          {correctingType && (
            <IncidentTypeCorrection
              claim={claim}
              onCancel={() => setCorrectingType(false)}
              onDone={async (next) => {
                setEvidence(next)
                setCorrectingType(false)
                await reload()
              }}
            />
          )}
        </>
      ) : (
        !error && <p className="cs-hint">Loading the evidence check…</p>
      )}

      <RiskSignalsPanel
        claim={claim}
        risk={signals}
        documents={documents}
        onViewDocument={viewDocument}
        onAskCustomer={(message) => onRequestCorrection({ message, documentTypes: [] })}
      />
    </div>
  )
}
