import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { MESSAGE_KIND_LABELS, messagesChanged } from '../../api/messages'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import './Messages.css'

const KIND = { ACCOUNT: 0, POLICY: 1, VEHICLE: 2, CLAIM: 3 }

const FILTERS = [
  { id: 'all', label: 'All', test: () => true },
  { id: 'unread', label: 'Unread', test: (m) => !m.readAt },
  { id: 'claims', label: 'Claims', test: (m) => m.kind === KIND.CLAIM },
  { id: 'policies', label: 'Policies & cars', test: (m) => m.kind === KIND.POLICY || m.kind === KIND.VEHICLE },
]

function when(iso) {
  const d = new Date(iso.endsWith('Z') ? iso : `${iso}Z`)
  const today = new Date()
  return d.toDateString() === today.toDateString()
    ? d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })
    : d.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
}

function fullWhen(iso) {
  const d = new Date(iso.endsWith('Z') ? iso : `${iso}Z`)
  return d.toLocaleString('en-US', { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
}

// One message, laid out like its email: heading, highlighted line, text, facts, button, note.
function MessageBody({ content }) {
  return (
    <div className="msg-body">
      <h2>{content.heading}</h2>
      {content.paragraphs?.map((p) => (
        <p key={p}>{p}</p>
      ))}
      {content.bigNumber && <div className="msg-big">{content.bigNumber}</div>}
      {content.highlight && <div className={`msg-hl msg-hl-${content.highlight.tone}`}>{content.highlight.text}</div>}
      {content.facts?.length > 0 && (
        <dl className="msg-facts">
          {content.facts.map((f) => (
            <div key={f.label}>
              <dt>{f.label}</dt>
              <dd>{f.value}</dd>
            </div>
          ))}
        </dl>
      )}
      {content.bullets?.length > 0 && (
        <ul>
          {content.bullets.map((b) => (
            <li key={b}>{b}</li>
          ))}
        </ul>
      )}
      {content.buttonPath && content.buttonLabel && content.buttonPath.startsWith('/customer') && (
        <Link to={content.buttonPath} className="msg-btn">
          {content.buttonLabel}
        </Link>
      )}
      {content.note && <p className="msg-note">{content.note}</p>}
    </div>
  )
}

// The customer's ClaimSphere inbox: updates on their claims, policies and cars. The same words
// are also emailed to them.
export default function Messages() {
  const [messages, setMessages] = useState(null)
  const [error, setError] = useState(null)
  const [filter, setFilter] = useState('all')
  const [openId, setOpenId] = useState(null)

  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    apiFetch('/customer/messages')
      .then(setMessages)
      .catch((err) => setError(err.message))
  }, [attempt])

  function retry() {
    setError(null)
    setAttempt((n) => n + 1)
  }

  function open(message) {
    setOpenId(message.id)
    if (!message.readAt) {
      const readAt = new Date().toISOString()
      setMessages((list) => list.map((m) => (m.id === message.id ? { ...m, readAt } : m)))
      apiFetch(`/customer/messages/${message.id}/read`, { method: 'POST' })
        .then(messagesChanged)
        .catch(() => {})
    }
  }

  function readAll() {
    const readAt = new Date().toISOString()
    setMessages((list) => list.map((m) => ({ ...m, readAt: m.readAt ?? readAt })))
    apiFetch('/customer/messages/read-all', { method: 'POST' })
      .then(messagesChanged)
      .catch(() => {})
  }

  const unread = messages?.filter((m) => !m.readAt).length ?? 0
  const rows = (messages ?? []).filter((m) => m.content && FILTERS.find((f) => f.id === filter).test(m))
  const opened = messages?.find((m) => m.id === openId)

  return (
    <div className="msgs-page">
      <div>
        <h1 className="msgs-title">Messages</h1>
        <p className="msgs-sub">Updates on your claims, policies and cars. We also email them to you.</p>
      </div>

      <div className="msgs-tools">
        {FILTERS.map((f) => (
          <button key={f.id} type="button" className={`msgs-filter${filter === f.id ? ' msgs-filter-on' : ''}`} onClick={() => setFilter(f.id)}>
            {f.label}
            {f.id === 'unread' && unread > 0 && ` · ${unread}`}
          </button>
        ))}
        <button type="button" className="msgs-readall" onClick={readAll} disabled={unread === 0}>
          Mark all as read
        </button>
      </div>

      {error ? (
        <ErrorState message={error} onRetry={retry} />
      ) : messages === null ? (
        <LoadingState label="Loading messages..." />
      ) : (
        <div className="msgs-box">
          <ul className="msgs-list" aria-label="Messages">
            {rows.length === 0 && <li className="msgs-empty">{messages.length === 0 ? 'No messages yet. Updates on your claims and cars will appear here.' : 'No messages here.'}</li>}
            {rows.map((m) => (
              <li key={m.id} className={`msgs-item${m.readAt ? '' : ' msgs-unread'}${m.id === openId ? ' msgs-sel' : ''}`}>
                <button type="button" onClick={() => open(m)} aria-pressed={m.id === openId}>
                  <span className="msgs-dot" aria-label={m.readAt ? undefined : 'Unread'} />
                  <span className="msgs-subject">{m.content.subject}</span>
                  <span className="msgs-when">{when(m.createdAt)}</span>
                  <span className="msgs-preview">{m.content.preview}</span>
                </button>
              </li>
            ))}
          </ul>

          <article className="msgs-reader" aria-live="polite">
            {opened?.content ? (
              <>
                <header>
                  <b>{opened.content.subject}</b>
                  <span>
                    From ClaimSphere · {fullWhen(opened.createdAt)} · <span className="msgs-kind">{MESSAGE_KIND_LABELS[opened.kind]}</span>
                  </span>
                </header>
                <MessageBody content={opened.content} />
              </>
            ) : (
              <p className="msgs-pick">Choose a message to read it.</p>
            )}
          </article>
        </div>
      )}
    </div>
  )
}
