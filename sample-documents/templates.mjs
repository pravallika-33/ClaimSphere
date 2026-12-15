// Shared templates for ClaimSphere's fictional sample documents, used by generate.mjs (the
// seeded claims) and make-documents.mjs (a claim created live). Rendered to PDF/JPEG by Playwright.

import { createRequire } from 'node:module'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'

// The Playwright browser the e2e tests already use (no extra dependencies).
const require = createRequire(new URL('../e2e/package.json', import.meta.url))
const { chromium } = require('@playwright/test')

export const VEHICLES = {
  camry: { name: '2024 Toyota Camry', vin: '4T1CS24C5RU000001', plate: 'NJ-CM2401' },
  altima: { name: '2023 Nissan Altima', vin: '1N4CS23B7PC000002', plate: 'NJ-AL2302' },
  bmw: { name: '2025 BMW X5', vin: '5UXCS25X9S0000003', plate: 'NJ-BX2503' },
  modely: { name: '2024 Tesla Model Y', vin: '7SACS24Y2RF000004', plate: 'NJ-TY2404' },
  civic: { name: '2023 Honda Civic', vin: '2HGCS23C4PH000005', plate: 'NJ-CV2305' },
  gle: { name: '2025 Mercedes-Benz GLE', vin: '4JGCS25E6SB000006', plate: 'NJ-MG2506' },
  ioniq: { name: '2024 Hyundai Ioniq 5', vin: 'KM8CS24K8RU000007', plate: 'NJ-HI2407' },
}

// A seeded vehicle key ('camry') or the details themselves ({ name, vin, plate }).
const vehicleDetails = (vehicle) => (typeof vehicle === 'string' ? VEHICLES[vehicle] : vehicle)

export const SHOPS = {
  bayside: { name: 'Bayside Auto Body', address: '410 Harbor Rd, Edison, NJ 08817', phone: '(555) 010-2244', color: '#1f4e79' },
  northgate: { name: 'Northgate Collision Center', address: '88 Route 27, Metuchen, NJ 08840', phone: '(555) 010-3890', color: '#7a2e2e' },
  quickfix: { name: 'Route 1 Quick Fix Auto', address: '1290 US-1, Edison, NJ 08837', phone: '(555) 010-7712', color: '#3d5a40' },
  clearview: { name: 'ClearView Glass & Calibration', address: '15 Lake Ave, Woodbridge, NJ 07095', phone: '(555) 010-4471', color: '#1d6b5a' },
}

export const money = (n) => `$${n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
export const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')

export const BASE_CSS = `
  * { box-sizing: border-box; }
  body { margin: 0; font: 10.5pt/1.45 Helvetica, Arial, sans-serif; color: #1c1c1c; }
  .page { padding: 40px 48px 70px; }
  .brand { display: flex; justify-content: space-between; align-items: flex-end; border-bottom: 3px solid var(--c); padding-bottom: 10px; }
  .brand h1 { margin: 0; font-size: 20pt; color: var(--c); }
  .brand .meta { text-align: right; font-size: 9pt; color: #444; }
  .title { display: flex; justify-content: space-between; margin: 18px 0 14px; }
  .title h2 { margin: 0; font-size: 14pt; letter-spacing: .04em; }
  .boxes { display: grid; grid-template-columns: 1fr 1fr; gap: 14px; margin-bottom: 16px; }
  .box { border: 1px solid #ccc; border-radius: 4px; padding: 8px 10px; }
  .box b { display: block; font-size: 8pt; letter-spacing: .08em; color: #666; margin-bottom: 3px; }
  table { width: 100%; border-collapse: collapse; }
  th { text-align: left; font-size: 8.5pt; letter-spacing: .06em; background: #f0f0f0; padding: 6px 8px; border-bottom: 1px solid #999; }
  td { padding: 6px 8px; border-bottom: 1px solid #e3e3e3; }
  .num { text-align: right; white-space: nowrap; }
  tfoot td { font-weight: bold; border-top: 2px solid #333; border-bottom: 0; }
  .notes { margin-top: 14px; font-size: 9.5pt; color: #333; }
  .notes p { margin: 3px 0; }
  .foot { position: fixed; bottom: 22px; left: 48px; right: 48px; font-size: 7.5pt; color: #888; border-top: 1px solid #ddd; padding-top: 4px; }
`

function partyBoxes({ customer, claim, policy, vehicle, vinOverride, vehicleOverride }) {
  const v = vehicleDetails(vehicle)
  return `<div class="boxes">
    <div class="box"><b>CUSTOMER</b>${esc(customer)}<br>Insurance claim: ${claim ?? 'not yet assigned'}<br>Policy: ${policy}</div>
    <div class="box"><b>VEHICLE</b>${esc(vehicleOverride ?? v.name)}<br>VIN: ${vinOverride ?? v.vin}<br>Plate: ${vinOverride ? 'not recorded' : v.plate}</div>
  </div>`
}

function lineTable(lines) {
  const total = lines.reduce((sum, [, , amount]) => sum + amount, 0)
  const rows = lines
    .map(([description, type, amount], i) => `<tr><td>${i + 1}</td><td>${esc(description)}</td><td>${esc(type)}</td><td class="num">${money(amount)}</td></tr>`)
    .join('')
  return `<table>
    <thead><tr><th style="width:28px">#</th><th>Description</th><th style="width:150px">Type</th><th class="num" style="width:110px">Amount</th></tr></thead>
    <tbody>${rows}</tbody>
    <tfoot><tr><td></td><td></td><td>Total</td><td class="num">${money(total)}</td></tr></tfoot>
  </table>`
}

// Date, type and point of impact of the loss, as body shops record them on an estimate.
function lossBox(loss) {
  if (!loss) return ''
  return `<div class="boxes" style="grid-template-columns:1fr 1fr 1fr">
    <div class="box"><b>DATE OF LOSS</b>${esc(loss.date)}</div>
    <div class="box"><b>TYPE OF LOSS</b>${esc(loss.type)}</div>
    <div class="box"><b>POINT OF IMPACT</b>${esc(loss.impact)}</div>
  </div>`
}

function shopDocument({ shop, heading, numberLabel, number, date, lines, notes = [], intro = '', loss, ...party }) {
  const s = SHOPS[shop]
  return `<style>${BASE_CSS}</style><div class="page" style="--c:${s.color}">
    <div class="brand"><h1>${s.name}</h1><div class="meta">${s.address}<br>${s.phone}</div></div>
    <div class="title"><h2>${heading}</h2><div>${numberLabel}: <b>${number}</b><br>Date: ${date}</div></div>
    ${partyBoxes(party)}
    ${lossBox(loss)}
    ${intro ? `<p class="notes">${esc(intro)}</p>` : ''}
    ${lineTable(lines)}
    <div class="notes">
      <p>Amounts include parts, labor and applicable tax.</p>
      ${notes.map((n) => `<p>${esc(n)}</p>`).join('')}
      <p>Estimate valid for 30 days. Hidden damage found during repair may require a supplement.</p>
    </div>
    <div class="foot">Fictional document created for ClaimSphere training. Not a real business, person or vehicle.</div>
  </div>`
}

export const estimate = (o) => ({ kind: 'pdf', html: shopDocument({ ...o, heading: 'REPAIR ESTIMATE', numberLabel: 'Estimate no.' }) })

export const supplement = (o) => ({
  kind: 'pdf',
  html: shopDocument({
    ...o,
    heading: `SUPPLEMENT 1 TO ESTIMATE ${o.original}`,
    numberLabel: 'Supplement no.',
    intro: 'Additional damage found after teardown. The lines below are in addition to the original estimate.',
  }),
})

export function policeReport({
  number, date, time, location, customer, vehicle, crashType, otherParty, otherInsurer, narrative, officer,
  injuries = 'None reported', otherProperty = 'None', towed = 'No',
}) {
  const v = vehicleDetails(vehicle)
  const html = `<style>${BASE_CSS}</style><div class="page" style="--c:#23324a">
    <div class="brand"><h1>Middlesex County Police Department</h1><div class="meta">Records Division<br>(555) 010-9100</div></div>
    <div class="title"><h2>MOTOR VEHICLE CRASH REPORT</h2><div>Report no.: <b>${number}</b><br>Date: ${date} &nbsp; Time: ${time}</div></div>
    <div class="boxes">
      <div class="box"><b>LOCATION</b>${esc(location)}</div>
      <div class="box"><b>CRASH TYPE</b>${esc(crashType)}</div>
    </div>
    <div class="boxes">
      <div class="box"><b>VEHICLE 1</b>Driver/owner: ${esc(customer)}<br>${v.name}<br>VIN: ${v.vin}<br>Plate: ${v.plate}</div>
      <div class="box"><b>VEHICLE 2 / OTHER PARTY</b>${esc(otherParty)}<br>Insurer: ${esc(otherInsurer ?? 'Not known')}</div>
    </div>
    <div class="boxes" style="grid-template-columns:1fr 1fr 1fr">
      <div class="box"><b>INJURIES</b>${esc(injuries)}</div>
      <div class="box"><b>OTHER PROPERTY DAMAGED</b>${esc(otherProperty)}</div>
      <div class="box"><b>VEHICLE 1 TOWED</b>${esc(towed)}</div>
    </div>
    <div class="box"><b>NARRATIVE</b>${narrative.map((s) => `<p style="margin:4px 0">${esc(s)}</p>`).join('')}</div>
    <p class="notes">Reporting officer: ${esc(officer)}</p>
    <div class="foot">Fictional document created for ClaimSphere training. Not a real agency, person or vehicle.</div>
  </div>`
  return { kind: 'pdf', html }
}

// Placeholder damage photo: a car with damage markers and a caption, in its own scene. Each photo
// gets a scene picked from its title, car and claim (sky, horizon, background, car colour, size and
// position, close-up or not), so different photos look different the way real photos do; ClaimSphere's
// photo check (perceptual hashing) compares what pictures look like. The same arguments always give
// the same picture.
// Options: showPlate (default true) puts the plate in the caption; exif { takenAt: '2026-10-05 18:10',
// lat, lon } stores camera data (date, time, GPS) in the JPEG, as a phone would.
const CAR_COLOURS = {
  camry: '#7d1f24', altima: '#c7ccd2', bmw: '#1d2733', modely: '#f2f2ef', civic: '#2f5d8a', gle: '#3c3f44', ioniq: '#6f8f6a',
}
const SKIES = [['#a9bccd', '#d9dfe4'], ['#f2c48d', '#f7e6cf'], ['#5d7ea8', '#b8cbe0'], ['#cfd6dc', '#eef0f2'], ['#8fa7b3', '#e3c9a8'], ['#3d4f6b', '#8b98ad']]
const GROUNDS = ['#8d9197', '#6f7a63', '#a39b8b', '#55585e', '#b7b1a3']

function seeded(text) {
  let h = 2166136261
  for (const ch of text) h = Math.imul(h ^ ch.charCodeAt(0), 16777619) >>> 0
  return () => {
    h = Math.imul(h ^ (h >>> 15), 2246822507) >>> 0
    h = Math.imul(h ^ (h >>> 13), 3266489909) >>> 0
    return ((h ^= h >>> 16) >>> 0) / 4294967296
  }
}

export function photo(title, vehicle, claim, spots, { showPlate = true, exif } = {}) {
  const v = vehicleDetails(vehicle)
  const rnd = seeded(`${title}|${v.name}|${claim}`)
  const pick = (list) => list[Math.floor(rnd() * list.length)]
  const [skyTop, skyBottom] = pick(SKIES)
  const ground = pick(GROUNDS)
  const horizon = 380 + Math.round(rnd() * 220)
  const body = CAR_COLOURS[typeof vehicle === 'string' ? vehicle : ''] ?? pick(Object.values(CAR_COLOURS))
  const closeUp = /close-up|sensor|mirror|airbag/i.test(title)
  const scale = closeUp ? 1.6 + rnd() * 0.5 : 0.7 + rnd() * 0.45
  const dx = Math.round((rnd() - 0.5) * (closeUp ? 500 : 420))
  const dy = Math.round((rnd() - 0.5) * 120)
  const tilt = ((rnd() - 0.5) * 8).toFixed(1)
  // Buildings or trees along the horizon.
  const scenery = Array.from({ length: 3 + Math.floor(rnd() * 5) }, () => {
    const w = 80 + rnd() * 220, h = 60 + rnd() * 260, x = rnd() * 1200
    const shade = Math.round(70 + rnd() * 120)
    return rnd() < 0.5
      ? `<rect x="${x}" y="${horizon - h}" width="${w}" height="${h}" fill="rgb(${shade},${shade - 10},${shade - 20})"/>`
      : `<circle cx="${x}" cy="${horizon - h / 2}" r="${w / 2}" fill="rgb(${shade - 40},${shade},${shade - 50})"/>`
  }).join('')
  const marks = spots
    .map(([x, y, r]) => `<circle cx="${x}" cy="${y}" r="${r}" fill="none" stroke="#d23c3c" stroke-width="6"/>
      <line x1="${x - r * 0.6}" y1="${y - r * 0.6}" x2="${x + r * 0.6}" y2="${y + r * 0.6}" stroke="#d23c3c" stroke-width="4"/>`)
    .join('')
  const html = `<body style="margin:0"><svg width="1200" height="800" xmlns="http://www.w3.org/2000/svg">
    <defs><linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${skyTop}"/><stop offset="1" stop-color="${skyBottom}"/></linearGradient></defs>
    <rect width="1200" height="660" fill="url(#sky)"/>
    ${scenery}
    <rect y="${horizon}" width="1200" height="${660 - horizon}" fill="${ground}"/>
    <g transform="translate(${600 + dx} ${380 + dy}) rotate(${tilt}) scale(${scale.toFixed(2)}) translate(-600 -380)">
      <rect x="170" y="330" width="860" height="210" rx="60" fill="${body}"/>
      <polygon points="330,330 430,230 760,230 880,330" fill="${body}" opacity="0.85"/>
      <polygon points="360,325 445,250 590,250 590,325" fill="#aac8dc"/>
      <polygon points="610,325 610,250 750,250 840,325" fill="#aac8dc"/>
      <circle cx="330" cy="545" r="75" fill="#222228"/><circle cx="330" cy="545" r="35" fill="#9a9aa4"/>
      <circle cx="870" cy="545" r="75" fill="#222228"/><circle cx="870" cy="545" r="35" fill="#9a9aa4"/>
      ${marks}
    </g>
    <rect y="660" width="1200" height="140" fill="#1c1a28"/>
    <text x="30" y="708" font-family="Helvetica, Arial" font-size="34" fill="#fff">SAMPLE PHOTO - ${esc(title)}</text>
    <text x="30" y="748" font-family="Helvetica, Arial" font-size="24" fill="#d2cde6">${esc(v.name)}${showPlate ? `  |  ${v.plate}` : ''}  |  ${claim}</text>
    <text x="30" y="780" font-family="Helvetica, Arial" font-size="18" fill="#a09bb4">Fictional training image for ClaimSphere</text>
  </svg></body>`
  return { kind: 'photo', html, exif }
}

// Minimal EXIF (APP1) block: DateTimeOriginal plus GPS latitude/longitude, little-endian TIFF.
function exifSegment({ takenAt, lat, lon }) {
  const ascii = (text) => Buffer.from(text + '\0', 'ascii')
  const date = ascii(takenAt.replace(/-/g, ':') + ':00') // "2026:10:05 18:10:00"
  const dms = (value) => {
    const abs = Math.abs(value)
    const d = Math.floor(abs)
    const m = Math.floor((abs - d) * 60)
    const s = Math.round(((abs - d) * 60 - m) * 60 * 100)
    return [[d, 1], [m, 1], [s, 100]]
  }
  // Layout: header(8) | IFD0 (2 entries) | Exif IFD (1 entry) | GPS IFD (4 entries) | data
  const ifd0 = 8, exifIfd = ifd0 + 2 + 2 * 12 + 4, gpsIfd = exifIfd + 2 + 12 + 4
  const dataStart = gpsIfd + 2 + 4 * 12 + 4
  const dateAt = dataStart, latAt = dateAt + date.length, lonAt = latAt + 24
  const tiff = Buffer.alloc(lonAt + 24)
  tiff.write('II', 0, 'ascii'); tiff.writeUInt16LE(42, 2); tiff.writeUInt32LE(ifd0, 4)
  const entry = (at, tag, type, count, value) => {
    tiff.writeUInt16LE(tag, at); tiff.writeUInt16LE(type, at + 2); tiff.writeUInt32LE(count, at + 4)
    if (Buffer.isBuffer(value)) value.copy(tiff, at + 8); else tiff.writeUInt32LE(value, at + 8)
  }
  tiff.writeUInt16LE(2, ifd0)
  entry(ifd0 + 2, 0x8769, 4, 1, exifIfd)
  entry(ifd0 + 14, 0x8825, 4, 1, gpsIfd)
  tiff.writeUInt16LE(1, exifIfd)
  entry(exifIfd + 2, 0x9003, 2, date.length, dateAt)
  tiff.writeUInt16LE(4, gpsIfd)
  entry(gpsIfd + 2, 0x0001, 2, 2, Buffer.from(lat < 0 ? 'S\0' : 'N\0', 'ascii'))
  entry(gpsIfd + 14, 0x0002, 5, 3, latAt)
  entry(gpsIfd + 26, 0x0003, 2, 2, Buffer.from(lon < 0 ? 'W\0' : 'E\0', 'ascii'))
  entry(gpsIfd + 38, 0x0004, 5, 3, lonAt)
  date.copy(tiff, dateAt)
  for (const [at, value] of [[latAt, lat], [lonAt, lon]]) {
    dms(value).forEach(([n, d], i) => { tiff.writeUInt32LE(n, at + i * 8); tiff.writeUInt32LE(d, at + i * 8 + 4) })
  }
  const body = Buffer.concat([Buffer.from('Exif\0\0', 'binary'), tiff])
  const header = Buffer.alloc(4)
  header.writeUInt16BE(0xffe1, 0); header.writeUInt16BE(body.length + 2, 2)
  return Buffer.concat([header, body])
}

export const FRONT = [[1000, 450, 60], [960, 380, 40]]
export const REAR = [[200, 450, 60], [240, 380, 40]]
export const SIDE = [[520, 430, 70], [700, 430, 55]]
export const TOP = [[450, 280, 45], [650, 260, 45], [800, 320, 40]]
export const GLASS = [[620, 280, 70]]
export const HEAVY = [[1000, 440, 90], [900, 360, 70], [780, 460, 60]]

// Writes { 'relative/path.pdf': estimate(...), 'photo.jpg': photo(...) } under root.
export async function writeDocuments(root, files) {
  const browser = await chromium.launch()
  const page = await browser.newPage()
  for (const [relative, file] of Object.entries(files)) {
    const path = join(root, relative)
    mkdirSync(dirname(path), { recursive: true })
    await page.setContent(file.html)
    if (file.kind === 'pdf') {
      await page.pdf({ path, format: 'Letter', printBackground: true })
    } else {
      await page.setViewportSize({ width: 1200, height: 800 })
      await page.screenshot({ path, type: 'jpeg', quality: 85 })
      if (file.exif) {
        const jpeg = readFileSync(path)
        writeFileSync(path, Buffer.concat([jpeg.subarray(0, 2), exifSegment(file.exif), jpeg.subarray(2)]))
      }
    }
  }
  await browser.close()
}
