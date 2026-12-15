// Fictional sample documents for home claims (LOB Phase 4b): Jordan's kitchen fire at 48 Maple Avenue.
// The two photos are attached to the seeded home claim; the fire department report and the contractor's
// estimate are for uploading by hand (the report is the document Jordan promised to send later). The final
// invoice and the replacement receipts are proof of repair, uploaded after the first payment (LOB Phase 4c).
// Run: node sample-documents/home-documents.mjs   (uses the e2e Playwright browser, like generate.mjs)

import { dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { BASE_CSS, esc, money, writeDocuments } from './templates.mjs'

const ROOT = dirname(fileURLToPath(import.meta.url))
const FOLDER = 'home/1-jordan-kitchen-fire'
const HOME = { owner: 'Jordan Rivera', street: '48 Maple Avenue', city: 'Edison', state: 'NJ', zip: '08817', policy: 'PH01' }

function fireReport({ number, date, time, cause, origin, narrative, officer }) {
  const html = `<style>${BASE_CSS}</style><div class="page" style="--c:#8a1c1c">
    <div class="brand"><h1>Edison Township Fire Department</h1><div class="meta">Fire Prevention Bureau<br>(555) 010-4400</div></div>
    <div class="title"><h2>INCIDENT REPORT · STRUCTURE FIRE</h2><div>Report no.: <b>${number}</b><br>Date: ${date} &nbsp; Alarm time: ${time}</div></div>
    <div class="boxes">
      <div class="box"><b>LOCATION</b>${esc(`${HOME.street}, ${HOME.city}, ${HOME.state} ${HOME.zip}`)}</div>
      <div class="box"><b>OCCUPANT / OWNER</b>${esc(HOME.owner)} (owner-occupied, single family)</div>
    </div>
    <div class="boxes" style="grid-template-columns:1fr 1fr 1fr">
      <div class="box"><b>AREA OF ORIGIN</b>${esc(origin)}</div>
      <div class="box"><b>CAUSE</b>${esc(cause)}</div>
      <div class="box"><b>INJURIES</b>None</div>
    </div>
    <div class="boxes" style="grid-template-columns:1fr 1fr 1fr">
      <div class="box"><b>FIRE CONFINED TO</b>Room of origin (kitchen)</div>
      <div class="box"><b>SMOKE SPREAD</b>Ground floor</div>
      <div class="box"><b>OCCUPANCY AFTER</b>Not habitable until cleaned and repaired</div>
    </div>
    <div class="box"><b>NARRATIVE</b>${narrative.map((s) => `<p style="margin:4px 0">${esc(s)}</p>`).join('')}</div>
    <p class="notes">Reporting officer: ${esc(officer)}</p>
    <div class="foot">Fictional document created for ClaimSphere training. Not a real agency, person or address.</div>
  </div>`
  return { kind: 'pdf', html }
}

function receipts({ date, lines }) {
  const total = lines.reduce((s, l) => s + l.amount, 0)
  const html = `<style>${BASE_CSS}</style><div class="page" style="--c:#3b4a7a">
    <div class="brand"><h1>Replacement receipts</h1><div class="meta">${esc(HOME.owner)}<br>${esc(`${HOME.street}, ${HOME.city}`)}</div></div>
    <div class="title"><h2>BELONGINGS REPLACED AFTER THE FIRE</h2><div>Policy: <b>${HOME.policy}</b><br>Collected: ${date}</div></div>
    <table><thead><tr><th>Item</th><th>Store</th><th>Date</th><th class="num">Paid</th></tr></thead>
      <tbody>${lines.map((l) => `<tr><td>${esc(l.item)}</td><td>${esc(l.store)}</td><td>${esc(l.date)}</td><td class="num">${money(l.amount)}</td></tr>`).join('')}</tbody>
      <tfoot><tr><td colspan="3">Total</td><td class="num">${money(total)}</td></tr></tfoot></table>
    <div class="foot">Fictional document created for ClaimSphere training. Not a real business, person or address.</div>
  </div>`
  return { kind: 'pdf', html }
}

function contractorEstimate({ number, date, lines, notes, title = 'REPAIR ESTIMATE', label = 'Estimate no.' }) {
  const total = lines.reduce((s, l) => s + l.amount, 0)
  const html = `<style>${BASE_CSS}</style><div class="page" style="--c:#2f5f45">
    <div class="brand"><h1>Raritan Home Restoration</h1><div class="meta">Fire, smoke &amp; water restoration<br>Metuchen, NJ · (555) 010-7720</div></div>
    <div class="title"><h2>${title}</h2><div>${label}: <b>${number}</b><br>Date: ${date}</div></div>
    <div class="boxes">
      <div class="box"><b>PROPERTY</b>${esc(`${HOME.street}, ${HOME.city}, ${HOME.state} ${HOME.zip}`)}<br>Owner: ${esc(HOME.owner)}</div>
      <div class="box"><b>INSURANCE</b>Policy: ${HOME.policy}<br>Type of loss: Fire / smoke<br>Date of loss: Oct 18, 2026</div>
    </div>
    <table><thead><tr><th>Item</th><th>Area</th><th class="num">Amount</th></tr></thead>
      <tbody>${lines.map((l) => `<tr><td>${esc(l.item)}</td><td>${esc(l.area)}</td><td class="num">${money(l.amount)}</td></tr>`).join('')}</tbody>
      <tfoot><tr><td colspan="2">Total</td><td class="num">${money(total)}</td></tr></tfoot></table>
    <div class="notes">${notes.map((n) => `<p>${esc(n)}</p>`).join('')}</div>
    <div class="foot">Fictional document created for ClaimSphere training. Not a real business, person or address.</div>
  </div>`
  return { kind: 'pdf', html }
}

// A simple kitchen scene with soot and burn marks (placeholder photo, like the car photos).
function kitchenPhoto(title, { variant, exif }) {
  const soot = variant === 1
    ? '<div class="soot" style="left:420px;top:60px;width:520px;height:260px"></div><div class="burn" style="left:560px;top:300px;width:220px;height:140px"></div>'
    : '<div class="soot" style="left:120px;top:40px;width:900px;height:200px;opacity:.55"></div><div class="burn" style="left:300px;top:420px;width:160px;height:90px"></div>'
  const html = `<style>
    body { margin: 0; } .scene { position: relative; width: 1200px; height: 800px; background: #d9d2c5; overflow: hidden; font-family: Helvetica, Arial, sans-serif; }
    .wall { position: absolute; inset: 0 0 260px 0; background: linear-gradient(#e8e0d0, #d6cbb7); }
    .floor { position: absolute; left: 0; right: 0; bottom: 0; height: 260px; background: repeating-linear-gradient(90deg, #8b6b4a 0 120px, #7d5f40 120px 240px); }
    .upper { position: absolute; top: 90px; height: 170px; width: 170px; background: #b9a07e; border: 6px solid #9c8463; }
    .lower { position: absolute; top: 430px; height: 200px; width: 190px; background: #b39a78; border: 6px solid #957d5d; }
    .counter { position: absolute; left: 60px; right: 60px; top: 410px; height: 26px; background: #6d6a66; }
    .stove { position: absolute; left: 560px; top: 410px; width: 220px; height: 220px; background: #3a3a3a; border: 6px solid #222; }
    .soot { position: absolute; border-radius: 50%; background: radial-gradient(rgba(25,22,20,.85), rgba(25,22,20,0) 70%); }
    .burn { position: absolute; border-radius: 40%; background: radial-gradient(#1a1410, #4a2c18 60%, rgba(74,44,24,0) 75%); }
    .cap { position: absolute; left: 0; right: 0; bottom: 0; padding: 10px 18px; background: rgba(0,0,0,.55); color: #fff; font-size: 20px; }
  </style><div class="scene"><div class="wall"></div><div class="floor"></div>
    ${[60, 250, 820, 1010].map((x) => `<div class="upper" style="left:${x - 40}px"></div>`).join('')}
    ${[60, 270, 820, 1010].map((x) => `<div class="lower" style="left:${x - 40}px"></div>`).join('')}
    <div class="counter"></div><div class="stove"></div>${soot}
    <div class="cap">${esc(title)} · ${HOME.street}, ${HOME.city} · ${HOME.policy}</div></div>`
  return { kind: 'photo', html, exif }
}

const FILES = {
  [`${FOLDER}/kitchen-fire-stove.jpg`]: kitchenPhoto('Kitchen after the fire: stove and cabinets', { variant: 1, exif: { takenAt: '2026-10-18 20:35', lat: 40.5187, lon: -74.3632 } }),
  [`${FOLDER}/kitchen-smoke-ceiling.jpg`]: kitchenPhoto('Smoke damage: kitchen ceiling and walls', { variant: 2, exif: { takenAt: '2026-10-18 20:37', lat: 40.5187, lon: -74.3632 } }),
  [`${FOLDER}/later/edison-fire-department-report.pdf`]: fireReport({
    number: 'EFD-2026-1184', date: '10/18/2026', time: '19:42', origin: 'Kitchen, cooking area (range)',
    cause: 'Unattended cooking (accidental)',
    narrative: [
      'Engine 3 arrived 19:49. Fire in the kitchen of a two-storey single-family home; occupants out on arrival.',
      'Fire involved the range and the adjacent upper and lower cabinets. Extinguished 19:58. Smoke spread through the ground floor.',
      'No injuries. Utilities secured. Occupants advised the home is not habitable until cleaned and repaired.',
    ],
    officer: 'Capt. R. Alvarez, Badge 311',
  }),
  [`${FOLDER}/later/maple-ave-contractor-estimate.pdf`]: contractorEstimate({
    number: 'RHR-5521', date: 'Oct 21, 2026',
    lines: [
      { item: 'Remove and replace upper and lower kitchen cabinets', area: 'Kitchen', amount: 7800 },
      { item: 'Replace countertop (laminate)', area: 'Kitchen', amount: 1650 },
      { item: 'Replace range hood and electrical outlet', area: 'Kitchen', amount: 980 },
      { item: 'Drywall repair and seal, walls and ceiling', area: 'Kitchen', amount: 2400 },
      { item: 'Smoke cleaning and deodorizing', area: 'Ground floor', amount: 2850 },
      { item: 'Prime and paint, kitchen and living room', area: 'Ground floor', amount: 1820 },
    ],
    notes: ['Belongings (food, small appliances, textiles) are not included in this estimate.', 'Estimated work: 3 weeks after approval.'],
  }),
  [`${FOLDER}/later/raritan-final-invoice.pdf`]: contractorEstimate({
    number: 'RHR-INV-5521', date: 'Nov 30, 2026', title: 'FINAL INVOICE · WORK COMPLETED', label: 'Invoice no.',
    lines: [
      { item: 'New upper and lower kitchen cabinets, installed', area: 'Kitchen', amount: 7800 },
      { item: 'New laminate countertop, installed', area: 'Kitchen', amount: 1650 },
      { item: 'Range hood and electrical outlet replaced', area: 'Kitchen', amount: 980 },
      { item: 'Drywall repaired and sealed, walls and ceiling', area: 'Kitchen', amount: 2400 },
      { item: 'Smoke cleaning and deodorizing', area: 'Ground floor', amount: 2850 },
      { item: 'Primed and painted, kitchen and living room', area: 'Ground floor', amount: 1820 },
    ],
    notes: ['All work under estimate RHR-5521 is completed. Final inspection passed Nov 28, 2026.', 'Paid in full by the owner.'],
  }),
  [`${FOLDER}/later/replacement-receipts.pdf`]: receipts({
    date: 'Nov 30, 2026',
    lines: [
      { item: 'Microwave and toaster', store: 'Edison Home Goods', date: 'Oct 25, 2026', amount: 450 },
      { item: 'Groceries to restock fridge and pantry', store: 'Maple Market', date: 'Nov 29, 2026', amount: 300 },
      { item: 'Kitchen curtains and towels', store: 'Edison Home Goods', date: 'Oct 25, 2026', amount: 250 },
    ],
  }),
}

await writeDocuments(ROOT, FILES)
console.log(`Wrote ${Object.keys(FILES).length} home sample documents to ${ROOT}/${FOLDER}`)
