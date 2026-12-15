import { useCallback, useEffect, useState } from 'react'
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { apiFetch } from '../../api/apiClient'
import {
  POLICY_END_REASON_LABELS,
  POLICY_STATUS,
  POLICY_STATUS_BADGE,
  POLICY_STATUS_LABELS,
  PRODUCT_FAMILY_LABELS,
  PRODUCT_LINE_LABELS,
  familyOf,
  formatCurrency,
} from '../../api/enums'
import LoadingState from '../../components/states/LoadingState'
import ErrorState from '../../components/states/ErrorState'
import './Policies.css'

function day(iso) {
  return new Date(`${iso}T00:00:00`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
}

const count = (n) => n.toLocaleString('en-US')

// Stage 6: filter by status (Active, Cancelled, Expired, Not renewed); "Waiting for sign-up" is a separate toggle.
const STATUS_FILTERS = ['all', ...POLICY_STATUS_LABELS.map((_, value) => String(value))]

// Under the status: when and why a policy was cancelled or not renewed.
function statusDetail(p) {
  const reason = p.endReason != null ? POLICY_END_REASON_LABELS[p.endReason] : null
  if (p.status === POLICY_STATUS.CANCELLED && p.cancelledOn) return [day(p.cancelledOn), reason].filter(Boolean).join(' · ')
  if (p.status === POLICY_STATUS.NOT_RENEWED) return reason
  return null
}

// Product badge colour by family (stage 5): Auto, Property, Liability, Workers' Comp.
const FAMILY_BADGE = ['ap-badge-auto', 'ap-badge-home', 'ap-badge-liability', 'ap-badge-wc']

// Stage 8d: the columns that sort (key sent to the server) and the ones that don't (null).
const COLUMNS = [
  ['number', 'Policy no.'],
  ['product', 'Product'],
  ['holder', 'Holder'],
  [null, 'Date of birth'],
  ['start', 'Period'],
  [null, 'Insured'],
  [null, 'Account'],
  ['premium', 'Premium', 'cs-num'],
  ['claims', 'Claims', 'cs-num'],
  ['status', 'Status'],
]

const PAGE_SIZES = [25, 50, 100]
// What the web address leaves out when it's the default (decision P5: the page and filters live in the address).
const DEFAULTS = { page: '1', size: '25', status: 'all', waiting: '', product: 'all', q: '', sort: 'number', dir: 'asc' }

// The page buttons: the first, the last, and the ones either side of this page.
function pageNumbers(page, pages) {
  return [...new Set([1, page - 1, page, page + 1, pages])].filter((n) => n >= 1 && n <= pages).sort((a, b) => a - b)
}

// Policies the insurer has issued. A new one waits until its holder signs up and adds it with
// the policy number and their date of birth. Stage 8d: the server searches, filters, sorts and
// sends one page at a time.
export default function Policies() {
  const location = useLocation()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const issued = location.state?.issued ?? null

  const value = (key) => params.get(key) ?? DEFAULTS[key]
  const page = Math.max(1, Number(value('page')) || 1)
  const size = PAGE_SIZES.includes(Number(value('size'))) ? Number(value('size')) : 25
  const status = value('status')
  const waiting = value('waiting') === '1'
  const product = value('product')
  const q = value('q')
  const sort = value('sort')
  const dir = value('dir')

  // The last answer and the question it answered: while they differ, a newer page is on its way.
  const [answer, setAnswer] = useState({ query: null, data: null, error: null })
  const [searchText, setSearchText] = useState(q)
  const [shownQ, setShownQ] = useState(q)
  // Back or a link changed the search: show it in the box (unless it's only the box's own words, trimmed).
  if (q !== shownQ) {
    setShownQ(q)
    if (q !== searchText.trim()) setSearchText(q)
  }

  // Changes the web address; any change but the page itself starts again on page 1.
  const update = useCallback(
    (changes, { replace = false } = {}) => {
      setParams(
        (previous) => {
          const next = new URLSearchParams(previous)
          Object.entries(changes).forEach(([key, v]) => {
            const text = v == null ? '' : String(v)
            if (text === '' || text === DEFAULTS[key]) next.delete(key)
            else next.set(key, text)
          })
          if (!('page' in changes)) next.delete('page')
          return next
        },
        { replace }
      )
    },
    [setParams]
  )

  // Searches a quarter of a second after typing stops.
  useEffect(() => {
    if (searchText.trim() === q) return undefined
    const timer = setTimeout(() => update({ q: searchText.trim() }, { replace: true }), 250)
    return () => clearTimeout(timer)
  }, [searchText, q, update])

  const query = new URLSearchParams({ page, pageSize: size, sort, dir })
  if (q) query.set('q', q)
  if (status !== 'all') query.set('status', status)
  if (waiting) query.set('waiting', 'true')
  if (product !== 'all') query.set('product', product)
  const queryString = query.toString()

  const [attempt, setAttempt] = useState(0)
  function retry() {
    setAnswer((previous) => ({ ...previous, query: null, error: null }))
    setAttempt((n) => n + 1)
  }

  // Only the newest question's answer is shown, even if an older one arrives later.
  useEffect(() => {
    let current = true
    apiFetch(`/admin/policies?${queryString}`)
      .then((result) => current && setAnswer({ query: queryString, data: result, error: null }))
      .catch((err) => current && setAnswer((previous) => ({ query: queryString, data: previous.data, error: err.message })))
    return () => {
      current = false
    }
  }, [queryString, attempt])
  const { data, error } = answer
  const loading = answer.query !== queryString

  function sortBy(key) {
    if (sort === key) update({ dir: dir === 'asc' ? 'desc' : 'asc' })
    else update({ sort: key, dir: 'asc' })
  }

  function goTo(n) {
    update({ page: n })
    window.scrollTo({ top: 0 })
  }

  const rows = data?.items ?? []
  const total = data?.total ?? 0
  const pages = Math.max(1, Math.ceil(total / size))
  const stats = data?.stats

  return (
    <div className="admin-page">
      <div className="cs-ph">
        <div>
          <h1>Policies</h1>
          <div className="cs-ph-sub">
            Policies the insurer has issued. A new policy waits here until its holder creates an account and adds it with the policy number.
          </div>
        </div>
        <Link to="/admin/policies/new" className="cs-go">
          + New policy
        </Link>
      </div>

      {issued && (
        <div className="ap-issued" role="status">
          <span className="ap-issued-num">{issued.policyNumber}</span>
          {issued.addedToAccount ? (
            <span>
              <b>✓ Policy added to {issued.holder}&apos;s account.</b> It&apos;s on their dashboard now, and we emailed {issued.email}. No{' '}
              <b>Add a policy</b> needed.
            </span>
          ) : (
            <span>
              <b>✓ Policy issued for {issued.holder}.</b> {issued.email ? `We emailed the policy number to ${issued.email}.` : 'Give them this number.'} They
              sign up, choose <b>Add a policy</b> and enter it with their date of birth.
            </span>
          )}
        </div>
      )}

      {stats && (
        <div className="cs-stats">
          {[
            ['Policies', stats.policies],
            ['Active', stats.active],
            ['Waiting for sign-up', stats.waiting],
            ['Products', stats.products],
          ].map(([label, number]) => (
            <div className="cs-stat" key={label}>
              <div className="cs-stat-k">{label}</div>
              <div className="cs-stat-v cs-stat-big">{count(number)}</div>
            </div>
          ))}
        </div>
      )}

      <div className="cs-toolbar">
        <input
          className="cs-search"
          type="search"
          placeholder="Search number, name, business, car, VIN or address"
          aria-label="Search policies"
          value={searchText}
          onChange={(e) => setSearchText(e.target.value)}
        />
        {STATUS_FILTERS.map((id) => (
          <button key={id} type="button" className={`cs-filter${status === id ? ' cs-filter-on' : ''}`} aria-pressed={status === id} onClick={() => update({ status: id })}>
            {id === 'all' ? 'All' : POLICY_STATUS_LABELS[id]}
          </button>
        ))}
        <span className="ap-sep" aria-hidden="true" />
        <button type="button" className={`cs-filter${waiting ? ' cs-filter-on' : ''}`} aria-pressed={waiting} onClick={() => update({ waiting: waiting ? '' : '1' })}>
          Waiting for sign-up
        </button>
        <span className="ap-sep" aria-hidden="true" />
        <label className="ap-pick">
          Product
          <select className="ap-select" aria-label="Product" value={product} onChange={(e) => update({ product: e.target.value })}>
            <option value="all">All products</option>
            {PRODUCT_FAMILY_LABELS.map((family, f) => (
              <optgroup key={family} label={family}>
                {PRODUCT_LINE_LABELS.map((label, p) =>
                  familyOf(p) === f ? (
                    <option key={p} value={String(p)}>
                      {label}
                    </option>
                  ) : null
                )}
              </optgroup>
            ))}
          </select>
        </label>
      </div>

      {error ? (
        <ErrorState message={error} onRetry={retry} />
      ) : !data ? (
        <LoadingState label="Loading policies..." />
      ) : (
        <>
          <div className={`cs-table-wrap${loading ? ' ap-busy' : ''}`} aria-busy={loading}>
            <table className="cs-table" data-testid="policies-table">
              <thead>
                <tr>
                  {COLUMNS.map(([key, label, className]) => (
                    <th key={label} className={className} aria-sort={key ? (sort === key ? (dir === 'asc' ? 'ascending' : 'descending') : 'none') : undefined}>
                      {key ? (
                        <button type="button" className={`ap-sort${sort === key ? ' ap-sort-on' : ''}`} onClick={() => sortBy(key)}>
                          {label}
                          <span className="ap-arrow" aria-hidden="true">
                            {sort === key && dir === 'desc' ? '▼' : '▲'}
                          </span>
                        </button>
                      ) : (
                        label
                      )}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.length === 0 && (
                  <tr>
                    <td colSpan={10}>No policies match.</td>
                  </tr>
                )}
                {rows.map((p) => (
                  <tr
                    key={p.id}
                    className={`ap-row${issued?.policyNumber === p.policyNumber ? ' ap-new' : ''}`}
                    onClick={() => navigate(`/admin/policies/${p.id}`)}
                  >
                    <td className="cs-strong">
                      <Link to={`/admin/policies/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.policyNumber}</Link>
                    </td>
                    <td>
                      <span className={`cs-badge ${FAMILY_BADGE[familyOf(p.productLine)]}`}>{PRODUCT_LINE_LABELS[p.productLine]}</span>
                      {p.state && <span className="cs-second">{p.state}</span>}
                    </td>
                    <td>{p.holderName}</td>
                    <td className="ap-nowrap">{p.dateOfBirth ? day(p.dateOfBirth) : <span className="cs-second">Not on file</span>}</td>
                    <td className="ap-nowrap">
                      {day(p.effectiveDate)} –<span className="cs-second">{day(p.expirationDate)}</span>
                    </td>
                    <td>
                      {p.businessName ? (
                        <span className="ap-car">{p.businessName}</span>
                      ) : p.homeAddress ? (
                        <span className="ap-car">⌂ {p.homeAddress}</span>
                      ) : p.cars.length === 0 ? (
                        <span className="cs-second">None</span>
                      ) : (
                        p.cars.map((c) => (
                          <span key={c.vin} className="ap-car">
                            {c.name}
                          </span>
                        ))
                      )}
                    </td>
                    <td>
                      {p.accountEmail ? (
                        <>
                          <span className="cs-badge cs-badge-green">Linked</span>
                          <span className="cs-second">{p.accountEmail}</span>
                        </>
                      ) : p.fromHistory ? (
                        <span className="cs-badge cs-badge-grey">No online account</span>
                      ) : (
                        <span className="cs-badge cs-badge-amber">Waiting for sign-up</span>
                      )}
                    </td>
                    <td className="cs-num">{p.premium != null ? formatCurrency(p.premium) : '—'}</td>
                    <td className="cs-num">{p.claimCount}</td>
                    <td>
                      <span className={`cs-badge ${POLICY_STATUS_BADGE[p.status]}`}>{POLICY_STATUS_LABELS[p.status]}</span>
                      {statusDetail(p) && <span className="cs-second">{statusDetail(p)}</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <nav className="ap-pager" aria-label="Pages">
            <span className="ap-count">
              {total === 0 ? '0 policies' : `${count((page - 1) * size + 1)}–${count(Math.min(page * size, total))} of ${count(total)} policies`}
            </span>
            <span className="ap-pages">
              <button type="button" className="ap-pg" disabled={page <= 1} onClick={() => goTo(page - 1)}>
                ‹ Previous
              </button>
              {pageNumbers(page, pages).map((n, i, list) => (
                <span key={n} className="ap-pages">
                  {i > 0 && n - list[i - 1] > 1 && <span className="ap-dots">…</span>}
                  <button type="button" className={`ap-pg${n === page ? ' ap-pg-on' : ''}`} aria-current={n === page ? 'page' : undefined} onClick={() => goTo(n)}>
                    {n}
                  </button>
                </span>
              ))}
              <button type="button" className="ap-pg" disabled={page >= pages} onClick={() => goTo(page + 1)}>
                Next ›
              </button>
            </span>
            <label className="ap-pick">
              Rows per page
              <select className="ap-select" aria-label="Rows per page" value={size} onChange={(e) => update({ size: e.target.value })}>
                {PAGE_SIZES.map((n) => (
                  <option key={n} value={n}>
                    {n}
                  </option>
                ))}
              </select>
            </label>
          </nav>
        </>
      )}
    </div>
  )
}
