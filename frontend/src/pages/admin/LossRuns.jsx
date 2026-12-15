import { useEffect, useRef, useState } from 'react'
import { flushSync } from 'react-dom'
import { useSearchParams } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import { CLAIM_STATUS_LABELS, POLICY_STATUS_LABELS, PRODUCT_LINE_LABELS, TERM_TYPE_LABELS } from '../../api/enums'
import { formatIncidentDate } from '../../utils/formatDate'
import './LossRuns.css'

// Stage 7: loss runs. A policy's or customer's claims history as it stood on a valuation date. Summary first: the
// totals, then one row per term (earned premium, claims, total cost, premium − losses, ratio); a term opens to its
// claims and a claim to its details. Printing opens everything. The numbers come from the server
// (LossRunService); the CSV has the same, with every column.

const dollars = (n) => (n == null ? '—' : `${n < 0 ? '−' : ''}$${Math.abs(Math.round(n)).toLocaleString('en-US')}`)
const percent = (n) => (n == null ? '—' : `${Math.round(n).toLocaleString('en-US')}%`)

function isoToday() {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

const STATUS_TONE = { 0: 'lr-amber', 1: 'lr-teal', 2: 'lr-teal', 3: 'lr-amber', 4: 'lr-green', 5: 'lr-red', 6: 'lr-green', 7: 'lr-grey' }

export default function LossRuns() {
  const [params, setParams] = useSearchParams()
  const [run, setRun] = useState(null)
  const [error, setError] = useState(null)

  const mode = params.get('customer') || params.get('for') === 'customer' ? 'customer' : 'policy'
  const selected = params.get(mode) ?? ''
  const asOf = params.get('asOf') ?? isoToday()
  const period = params.get('period') ?? '5'
  const from = params.get('from') ?? ''

  // The query the page shows, also used for the CSV link.
  const query = new URLSearchParams({ [mode === 'customer' ? 'customerId' : 'policyId']: selected, asOf })
  if (period === 'dates' && from) query.set('from', from)
  else if (period !== 'dates') query.set('years', period)
  const queryString = selected ? query.toString() : ''

  useEffect(() => {
    if (!queryString) return undefined
    let active = true
    apiFetch(`/admin/loss-runs?${queryString}`)
      .then((result) => active && (setRun(result), setError(null)))
      .catch((err) => active && setError(err.message))
    return () => {
      active = false
    }
  }, [queryString])

  function update(changes) {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(changes)) {
      if (v == null || v === '') next.delete(k)
      else next.set(k, v)
    }
    setParams(next, { replace: true })
  }

  function chooseMode(next) {
    if (next === mode) return
    setRun(null)
    update({ policy: null, customer: null, for: next === 'customer' ? 'customer' : null })
  }

  const shown = selected && run ? run : null
  // What the search box shows for the loss run on screen.
  const chosenLabel = !shown ? '' : mode === 'customer' ? shown.insured : `${shown.policyNumbers[0]} · ${shown.insured}`

  return (
    <div className="admin-page lr-page">
      <div className="cs-ph lr-noprint">
        <div>
          <h1>Loss runs</h1>
          <div className="cs-ph-sub">
            A policyholder&apos;s claims history as it stood on a chosen date: every claim with what was paid and what is still set aside,
            and the loss ratio for each policy term. Insurers send it when a customer renews or moves.
          </div>
        </div>
      </div>

      <div className="lr-controls lr-noprint" role="group" aria-label="Loss run options">
        <div className="lr-ctl">
          <span>For</span>
          <div className="lr-seg" role="group" aria-label="For">
            <button type="button" aria-pressed={mode === 'customer'} onClick={() => chooseMode('customer')}>A customer</button>
            <button type="button" aria-pressed={mode === 'policy'} onClick={() => chooseMode('policy')}>A policy</button>
          </div>
        </div>
        <FindBox key={mode} mode={mode} chosenLabel={chosenLabel} onPick={(id) => update({ [mode]: id, for: null })} />
        <label className="lr-ctl">
          <span>Period</span>
          <select value={period} onChange={(e) => update({ period: e.target.value === '5' ? null : e.target.value })}>
            <option value="5">Last 5 years</option>
            <option value="3">Last 3 years</option>
            <option value="dates">From a date…</option>
          </select>
        </label>
        {period === 'dates' && (
          <label className="lr-ctl">
            <span>From</span>
            <input type="date" value={from} onChange={(e) => update({ from: e.target.value })} />
          </label>
        )}
        <label className="lr-ctl">
          <span>Valuation date (&quot;as of&quot;)</span>
          <input type="date" value={asOf} max={isoToday()} onChange={(e) => update({ asOf: e.target.value || null })} />
        </label>
        <div className="lr-actions">
          <button type="button" className="cs-btn cs-btn-ghost" disabled={!shown} onClick={() => window.print()}>Print</button>
          {shown ? (
            <a className="cs-btn" href={`/api/admin/loss-runs/csv?${queryString}`} download>Download CSV</a>
          ) : (
            <button type="button" className="cs-btn" disabled>Download CSV</button>
          )}
        </div>
      </div>

      {error && <p className="error-text">{error}</p>}
      {!selected && (
        <p className="cs-hint lr-noprint">Search for a {mode === 'customer' ? 'customer' : 'policy'} to see the loss run.</p>
      )}
      {/* A new policy or customer starts with only the latest terms open; a new date keeps what is open. */}
      {shown && <LossRunSheet key={`${mode}-${selected}`} run={shown} />}
    </div>
  )
}

// The search box: as the admin types, the server sends the best 8 policies (number, holder, business name) or
// customers (name, email, policy number). Arrow keys and Enter pick one; Escape puts back the current one.
function FindBox({ mode, chosenLabel, onPick }) {
  const [text, setText] = useState(null)   // null: not typing, the box shows the chosen one
  const [matches, setMatches] = useState([])
  const [active, setActive] = useState(0)
  const [loading, setLoading] = useState(false)
  const inputRef = useRef(null)
  const open = text != null
  const label = mode === 'customer' ? 'Customer' : 'Policy'

  useEffect(() => {
    if (text == null) return undefined
    let current = true
    const timer = setTimeout(() => {
      apiFetch(`/admin/loss-runs/search?for=${mode}&q=${encodeURIComponent(text.trim())}`)
        .then((found) => current && (setMatches(found), setActive(0)))
        .catch(() => current && setMatches([]))
        .finally(() => current && setLoading(false))
    }, 200)
    return () => {
      current = false
      clearTimeout(timer)
    }
  }, [text, mode])

  function type(value) {
    setText(value)
    setLoading(true)
  }

  function pick(match) {
    setText(null)
    onPick(match.id)
    inputRef.current?.blur()
  }

  function onKeyDown(e) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      if (!matches.length) return
      setActive((i) => (i + (e.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length)
    } else if (e.key === 'Enter' && open && !loading && matches[active]) {
      e.preventDefault()
      pick(matches[active])
    } else if (e.key === 'Escape') {
      setText(null)
      inputRef.current?.blur()
    }
  }

  const query = (text ?? '').trim()
  return (
    <div className="lr-ctl lr-find">
      <label htmlFor="lr-find">{label}</label>
      <input
        ref={inputRef}
        id="lr-find"
        type="text"
        role="combobox"
        aria-autocomplete="list"
        aria-expanded={open}
        aria-controls="lr-find-list"
        aria-activedescendant={open && matches[active] ? `lr-find-${matches[active].id}` : undefined}
        autoComplete="off"
        spellCheck={false}
        placeholder={mode === 'customer' ? 'Search by name, email or policy number' : 'Search by policy number, holder or business name'}
        value={text ?? chosenLabel}
        onFocus={(e) => {
          type('')
          e.target.select()
        }}
        onChange={(e) => type(e.target.value)}
        onBlur={() => setText(null)}
        onKeyDown={onKeyDown}
      />
      {open && (
        <ul id="lr-find-list" role="listbox" aria-label={`${label} matches`}>
          {matches.map((m, i) => (
            <li
              key={m.id}
              id={`lr-find-${m.id}`}
              role="option"
              aria-selected={i === active}
              onMouseDown={(e) => {
                e.preventDefault()
                pick(m)
              }}
            >
              <span className="lr-find-main"><Marked text={m.title} query={query} /></span>
              <span className="lr-find-sub"><Marked text={m.detail} query={query} /></span>
            </li>
          ))}
          {!loading && matches.length === 0 && (
            <li className="lr-find-info">No {mode === 'customer' ? 'customer' : 'policy'} matches &quot;{query}&quot;.</li>
          )}
          <li className="lr-find-info">{query ? 'Best matches first' : 'Start typing to search'} · up to 8 shown</li>
        </ul>
      )}
    </div>
  )
}

// The typed text highlighted in a result.
function Marked({ text, query }) {
  const i = query ? text.toLowerCase().indexOf(query.toLowerCase()) : -1
  if (i < 0) return text
  return (
    <>
      {text.slice(0, i)}
      <mark>{text.slice(i, i + query.length)}</mark>
      {text.slice(i + query.length)}
    </>
  )
}

const termKey = (policy, term) => `term:${policy.id}-${term.termNumber}`

function LossRunSheet({ run }) {
  // What is open: 'term:<policy>-<n>', 'claim:<id>', 'cov:<policy>-<n>', 'how'. The latest term of each policy starts open.
  const [opened, setOpened] = useState(() => new Set(run.policies.map((p) => termKey(p, p.terms[0]))))
  const [printing, setPrinting] = useState(false)

  // Printing (the Print button or the browser's own) shows every term and claim.
  useEffect(() => {
    const before = () => flushSync(() => setPrinting(true))
    const after = () => setPrinting(false)
    window.addEventListener('beforeprint', before)
    window.addEventListener('afterprint', after)
    return () => {
      window.removeEventListener('beforeprint', before)
      window.removeEventListener('afterprint', after)
    }
  }, [])

  const isOpen = (key) => (printing && !key.startsWith('cov:') && key !== 'how') || opened.has(key)
  const toggle = (key) =>
    setOpened((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  const everything = run.policies.flatMap((p) => p.terms.flatMap((t) => [termKey(p, t), ...t.claims.map((c) => `claim:${c.id}`)]))
  const allOpen = run.policies.every((p) => p.terms.every((t) => opened.has(termKey(p, t))))

  const t = run.totals
  const date = formatIncidentDate(run.asOf)
  const allLiability = run.policies.length > 0 && run.policies.every((p) => p.includesDefence)
  const ratioLabel = allLiability ? 'Loss & defence ratio' : 'Loss ratio'
  const claimedLabel = allLiability ? 'Claimant demanded' : 'Customer claimed'
  const net = t.earnedPremium == null ? null : t.earnedPremium - t.totalCost
  return (
    <article className="lr-sheet" aria-label="Loss run">
      <div className="lr-sheet-head">
        <div>
          <h2>Loss run</h2>
          <div className="lr-asof">
            Valued as of <b>{date}</b> · produced {formatIncidentDate(run.producedOn)} · ClaimSphere Insurance
          </div>
        </div>
        <dl className="lr-meta">
          <div><dt>Insured</dt><dd>{run.insured}</dd></div>
          <div><dt>{run.policyNumbers.length === 1 ? 'Policy' : 'Policies'}</dt><dd>{run.policyNumbers.join(', ') || '—'}</dd></div>
          <div><dt>Period</dt><dd>{formatIncidentDate(run.from)} – {date}</dd></div>
        </dl>
      </div>

      {run.leftOut.map((l) => (
        <p key={l.policyNumber} className="lr-note">{l.policyNumber} {l.reason}, so it isn&apos;t on this loss run.</p>
      ))}

      {run.policies.length > 0 && (
        <>
          <div className="lr-stats">
            <Stat label="Earned premium" value={dollars(t.earnedPremium)} sub={`${dollars(t.writtenPremium)} written`} />
            <Stat
              label="Claims"
              value={t.claims}
              sub={`${t.open} open · ${t.closed} closed${t.closedWithoutPayment ? ` (${t.closedWithoutPayment} without payment)` : ''}`}
            />
            <Stat
              label="Total cost (losses)"
              value={dollars(t.totalCost)}
              sub={`paid ${dollars(t.paid - t.recovered)}${t.recovered ? ' after recoveries' : ''} · still to pay ${dollars(t.outstanding)}`}
            />
            <Stat
              label={ratioLabel}
              value={percent(t.lossRatio)}
              tone={t.lossRatio > 100 ? 'high' : null}
              sub={
                <>
                  premium − losses <b className={net < 0 ? 'lr-neg' : undefined}>{dollars(net)}</b>
                </>
              }
            />
          </div>
          <div className="lr-tools lr-noprint">
            <button type="button" className="lr-link" onClick={() => setOpened(allOpen ? new Set() : new Set(everything))}>
              {allOpen ? 'Show summary only' : 'Show everything (as printed)'}
            </button>
          </div>
        </>
      )}

      {run.policies.map((p) => (
        <section key={p.id} className="lr-policy">
          <h3>
            {p.policyNumber} <span className="cs-badge cs-badge-grey">{PRODUCT_LINE_LABELS[p.productLine]}</span>
            <span className="lr-small">{p.state} · {POLICY_STATUS_LABELS[p.status]}{p.cancelledOn ? ` on ${formatIncidentDate(p.cancelledOn)}` : ''}</span>
          </h3>
          <div className="cs-table-wrap">
            <table className="lr-terms" aria-label={`${p.policyNumber} terms`}>
              <thead>
                <tr>
                  <th>Term</th>
                  <th>Dates</th>
                  <th className="lr-num">Earned premium</th>
                  <th className="lr-num">Claims</th>
                  <th className="lr-num">Total cost</th>
                  <th className="lr-num">Premium − losses</th>
                  <th className="lr-num">{p.ratioLabel}</th>
                </tr>
              </thead>
              <tbody>
                {p.terms.map((term) => (
                  <Term key={term.termNumber} policy={p} term={term} asOf={run.asOf} isOpen={isOpen} toggle={toggle} />
                ))}
              </tbody>
            </table>
          </div>
        </section>
      ))}

      <div className="lr-foot">
        Valued as of {date}: claims reported later aren&apos;t listed, and the numbers never change afterwards.{' '}
        <button type="button" className="lr-link lr-noprint" aria-expanded={isOpen('how')} onClick={() => toggle('how')}>
          How these numbers work
        </button>
        {isOpen('how') && (
          <div className="lr-how">
            <p>
              <b>{claimedLabel}</b>: what {allLiability ? 'the claimant asked for' : 'the customer reported when filing'}
              {!allLiability && run.includesDefence ? ' (on liability claims, what the claimant demanded)' : ''}; it can differ from what
              is paid after review.
            </p>
            <p>
              <b>Paid</b>: what ClaimSphere Insurance has paid out (to the customer, a repair shop, the claimant or, for defence, the
              lawyers). <b>Still to pay</b>: what it has set aside but not paid yet.
            </p>
            <p>
              <b>Total cost (losses)</b> = paid + still to pay − anything recovered. <b>Premium − losses</b> = earned premium − total
              cost (running costs aren&apos;t included).
            </p>
            <p>
              <b>Earned premium</b>: the share of the written premium for the days each term was in force up to {date} (or its
              cancellation). <b>{ratioLabel}</b> = total cost ÷ earned premium
              {run.includesDefence ? '; on liability policies the total cost includes defence costs' : ''}.
            </p>
          </div>
        )}
      </div>
    </article>
  )
}

function Stat({ label, value, sub, tone }) {
  return (
    <div className="lr-stat">
      <div className="lr-stat-k">{label}</div>
      <div className={`lr-stat-v${tone === 'high' ? ' lr-neg' : ''}`}>{value}</div>
      {sub && <div className="lr-stat-s">{sub}</div>}
    </div>
  )
}

// One term: its summary row, and when open its extras (term type, written premium, coverages) and its claims.
function Term({ policy, term, asOf, isOpen, toggle }) {
  const key = termKey(policy, term)
  const open = isOpen(key)
  const covKey = `cov:${policy.id}-${term.termNumber}`
  const totals = term.totals
  const date = formatIncidentDate(asOf)
  const net = term.earnedPremium == null ? null : term.earnedPremium - totals.totalCost
  const days = Math.round((Date.parse(asOf) - Date.parse(term.effectiveDate)) / 86400000) + 1
  const young = term.earnedPremium != null && term.writtenPremium && term.earnedPremium < term.writtenPremium * 0.1 && term.claims.length > 0
  return (
    <>
      <tr className={`lr-term-row${open ? ' lr-open' : ''}`}>
        <td>
          <button type="button" className="lr-row-btn" aria-expanded={open} onClick={() => toggle(key)}>
            <span className="lr-chev" aria-hidden="true">▸</span>Term {term.termNumber}
          </button>
        </td>
        <td>{formatIncidentDate(term.effectiveDate)} – {formatIncidentDate(term.expirationDate)}</td>
        <td className="lr-num">{dollars(term.earnedPremium)}</td>
        <td className="lr-num">{totals.claims}</td>
        <td className="lr-num">{dollars(totals.totalCost)}</td>
        <td className={`lr-num${net < 0 ? ' lr-neg' : ''}`}>{dollars(net)}</td>
        <td className={`lr-num${totals.lossRatio > 100 ? ' lr-neg' : ''}`}>{percent(totals.lossRatio)}</td>
      </tr>
      {open && (
        <tr className="lr-term-detail">
          <td colSpan={7}>
            <div className="lr-term-extra">
              <span>
                {TERM_TYPE_LABELS[term.termType]} term · written premium {term.writtenPremium == null ? 'not recorded' : dollars(term.writtenPremium)}
                {term.cutShort ? ` · cut short: cancelled ${formatIncidentDate(policy.cancelledOn)}` : ''}
              </span>
              {term.coverages.length > 0 && (
                <button type="button" className="lr-link lr-noprint" aria-expanded={isOpen(covKey)} onClick={() => toggle(covKey)}>
                  {isOpen(covKey) ? 'Hide coverages' : 'Show coverages'}
                </button>
              )}
            </div>
            {isOpen(covKey) && <p className="lr-cov">{term.coverages.map((c) => `${c.name} ${c.limit}`).join(' · ')}</p>}
            {young && (
              <p className="lr-note">
                This term started {days <= 1 ? 'today' : `${days} days ago`} and has earned only {dollars(term.earnedPremium)} of its{' '}
                {dollars(term.writtenPremium)}, so its ratio stays very high for now.
              </p>
            )}
            {term.claims.length === 0 ? (
              <p className="lr-empty">No claims in this term.</p>
            ) : (
              <div className="cs-table-wrap">
                <table className="lr-claims" aria-label={`${policy.policyNumber} term ${term.termNumber} claims`}>
                  <thead>
                    <tr>
                      <th>Claim</th>
                      <th>Date of loss</th>
                      <th>What happened</th>
                      <th>Status on {date}</th>
                      <th className="lr-num">{policy.claimedLabel}</th>
                      <th className="lr-num">Total cost</th>
                    </tr>
                  </thead>
                  <tbody>
                    {term.claims.map((c) => (
                      <ClaimRows key={c.id} policy={policy} claim={c} isOpen={isOpen} toggle={toggle} />
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </td>
        </tr>
      )}
    </>
  )
}

const notKnown = <span className="lr-muted">not known yet</span>

function ClaimRows({ policy, claim: c, isOpen, toggle }) {
  const key = `claim:${c.id}`
  const open = isOpen(key)
  return (
    <>
      <tr>
        <td>
          <button type="button" className="lr-row-btn" aria-expanded={open} onClick={() => toggle(key)}>
            <span className="lr-chev" aria-hidden="true">▸</span>{c.claimNumber}
          </button>
        </td>
        <td>{formatIncidentDate(c.incidentDate)}</td>
        <td>{c.whatHappened}</td>
        <td><span className={`lr-status ${STATUS_TONE[c.status] ?? ''}`}>{CLAIM_STATUS_LABELS[c.status]}</span></td>
        <td className="lr-num">{c.claimed == null ? notKnown : dollars(c.claimed)}</td>
        <td className="lr-num"><b>{c.note === 'Cost not known yet' ? notKnown : dollars(c.totalCost)}</b></td>
      </tr>
      {open && (
        <tr className="lr-claim-detail">
          <td colSpan={6}>
            <dl className="lr-facts">
              <div><dt>Coverage and limit</dt><dd>{c.coverage ?? '—'}</dd></div>
              {c.person && <div><dt>{policy.personLabel ?? 'Claimant'}</dt><dd>{c.person}</dd></div>}
              <div><dt>Reported</dt><dd>{formatIncidentDate(c.reportedOn)}</dd></div>
              {policy.paidColumns.map((label, i) => (
                <div key={label}><dt>{label}</dt><dd>{dollars(c.paid[i])}</dd></div>
              ))}
              {c.recovered !== 0 && <div><dt>Recovered</dt><dd>{dollars(c.recovered)}</dd></div>}
              <div><dt>Still to pay</dt><dd>{dollars(c.outstanding)}</dd></div>
              {c.closedOn && <div><dt>Closed</dt><dd>{formatIncidentDate(c.closedOn)}</dd></div>}
              {c.note && <div><dt>Note</dt><dd>{c.note}</dd></div>}
            </dl>
          </td>
        </tr>
      )}
    </>
  )
}
