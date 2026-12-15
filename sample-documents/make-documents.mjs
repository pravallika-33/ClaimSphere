// Makes fictional documents for a claim you created yourself (one the seeder doesn't know about):
//   node sample-documents/make-documents.mjs CL15 [database] [--total 3200]
//   (or scripts/make-documents.sh CL15; a pre-Phase 1 number such as CLM-1015 works too)
//
// It reads the claim from the database (default ClaimSphere_Demo) and writes a repair estimate,
// a damage photo and, where it fits the incident, a police report to sample-documents/live/<claim>/.
// In real life the repair shop writes the estimate and the customer uploads it; this script plays
// the fictional shop and police department. It never changes the database or the app.

import { execFileSync } from 'node:child_process'
import { rmSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { estimate, policeReport, photo, writeDocuments, FRONT, REAR, SIDE, TOP } from './templates.mjs'

const ROOT = dirname(fileURLToPath(import.meta.url))

function fail(message) {
  console.error(message)
  process.exit(1)
}

const args = process.argv.slice(2)
const totalIndex = args.indexOf('--total')
const totalOverride = totalIndex >= 0 ? Number(args.splice(totalIndex, 2)[1]) : null
const [claimArg, database = 'ClaimSphere_Demo'] = args
const usage = 'Usage: scripts/make-documents.sh CL15 [database] [--total 3200]'

if (!claimArg) fail(usage)
const claimArgUpper = claimArg.toUpperCase()
if (!/^(CL\d+|CLM-\d+)$/.test(claimArgUpper)) fail(`'${claimArg}' is not a claim number like CL15.\n${usage}`)
// Same rule as scripts/demo-db.sh: never the everyday ClaimSphere database.
if (database === 'ClaimSphere' || !/^ClaimSphere_\w+$/.test(database)) {
  fail(`Refusing to use '${database}'. Pick a separate database such as ClaimSphere_Demo.`)
}
if (totalOverride !== null && !(totalOverride > 0)) fail('--total must be a positive amount, e.g. --total 3200')

// IncidentType enum values (backend/ClaimSphere.Api/Models/Enums.cs).
const INCIDENT = { Collision: 0, Theft: 1, Weather: 2, Vandalism: 3, OthersProperty: 4, PersonInjured: 5, Other: 6 }
const POLICE_REPORT_NOT_AVAILABLE = 2

function readClaim() {
  const sql = `SET NOCOUNT ON;
    SELECT c.ClaimNumber, c.IncidentType, c.IncidentTypeLabel, c.IncidentDate, c.IncidentTime, c.IncidentLocation,
      c.IncidentDescription, c.EstimatedLossAmount, c.PoliceReportStatus,
      c.OtherPersonInjured, c.OtherPropertyDamaged, c.NeededTowingOrRental, cu.FirstName, cu.LastName, p.PolicyNumber,
      v.Year, v.Make, v.Model, v.VIN, v.LicensePlate
    FROM Claims c
      JOIN Customers cu ON cu.Id = c.CustomerId
      JOIN Policies p ON p.Id = c.PolicyId
      JOIN Vehicles v ON v.Id = c.VehicleId
    WHERE c.ClaimNumber = '${claimArgUpper}' OR c.LegacyClaimNumber = '${claimArgUpper}'
    FOR JSON PATH, WITHOUT_ARRAY_WRAPPER`
  let output
  try {
    output = execFileSync('docker', [
      'exec', 'claimsphere-sqlserver', '/opt/mssql-tools18/bin/sqlcmd',
      '-S', 'localhost', '-U', 'sa', '-P', 'ClaimSphere_Dev123', '-C', '-d', database, '-y', '0', '-b', '-Q', sql,
    ], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] })
  } catch (error) {
    fail(`Could not read ${database}. Is the SQL Server container running (docker compose up -d sqlserver)?\n${error.stderr || error.message}`)
  }
  const json = output.trim()
  if (!json) fail(`${claimArgUpper} was not found in ${database}. Check the number on the claim page.`)
  return JSON.parse(json)
}

// Repair lines per kind of damage: [description, shop's type wording, share of the total].
const LINE_SETS = {
  front: [['Front bumper cover and reinforcement', 'Body', 0.4], ['Headlamp assembly', 'Lighting', 0.2],
    ['Refinish front bumper and hood', 'Refinish', 0.25], ['Front sensor and ADAS calibration', 'Electronics / ADAS', 0.15]],
  rear: [['Rear bumper cover and absorber', 'Body', 0.4], ['Tail lamp assembly', 'Lighting', 0.2],
    ['Refinish rear bumper and trunk lid', 'Refinish', 0.25], ['Rear camera and parking sensor calibration', 'Electronics / ADAS', 0.15]],
  side: [['Door panel repair', 'Body', 0.45], ['Side mirror assembly', 'Body', 0.15],
    ['Refinish door panels', 'Refinish', 0.3], ['Blind-spot sensor calibration', 'Electronics / ADAS', 0.1]],
  weather: [['Paintless dent repair, hood and roof', 'Body', 0.55], ['Refinish hood', 'Refinish', 0.25],
    ['Windshield replacement', 'Glass', 0.2]],
  vandalism: [['Door panel repair, keyed panels', 'Body', 0.4], ['Mirror glass replacement', 'Glass', 0.15],
    ['Refinish keyed panels', 'Refinish', 0.45]],
  theft: [['Ignition and steering column repair', 'Electronics', 0.35], ['Door lock and window glass', 'Glass', 0.25],
    ['Door frame and trim repair', 'Body', 0.2], ['Refinish driver door', 'Refinish', 0.2]],
  other: [['Body panel repair', 'Body', 0.5], ['Refinish repaired panels', 'Refinish', 0.3], ['Lamp assembly', 'Lighting', 0.2]],
}
const PHOTOS = {
  front: ['Front-end damage', FRONT], rear: ['Rear-end damage', REAR], side: ['Side damage', SIDE],
  weather: ['Hail dents on hood and roof', TOP], vandalism: ['Keyed doors and broken mirror', SIDE],
  theft: ['Forced driver door', SIDE], other: ['Damage to the vehicle', SIDE],
}

function damageKind(claim) {
  const text = `${claim.IncidentTypeLabel} ${claim.IncidentDescription}`.toLowerCase()
  if (claim.IncidentType === INCIDENT.Weather) return 'weather'
  if (claim.IncidentType === INCIDENT.Vandalism) return 'vandalism'
  if (claim.IncidentType === INCIDENT.Theft) return 'theft'
  if (/rear|behind|backed into/.test(text)) return 'rear'
  if (/front|head-on|hood/.test(text)) return 'front'
  if (/side|door|sideswip|mirror/.test(text)) return 'side'
  return claim.IncidentType === INCIDENT.Collision ? 'front' : 'other'
}

// Splits the total over the lines in $10 steps; the last line takes the rounding difference.
function priceLines(set, total) {
  const lines = set.map(([description, type, share]) => [description, type, Math.max(10, Math.round((total * share) / 10) * 10)])
  const rest = total - lines.slice(0, -1).reduce((sum, [, , amount]) => sum + amount, 0)
  lines[lines.length - 1][2] = Math.max(10, rest)
  return lines
}

const claim = readClaim()
// The claim's current number goes on the documents, even when it was looked up by its old one.
const claimNumber = claim.ClaimNumber
const kind = damageKind(claim)
const total = Math.max(300, Math.round((totalOverride ?? claim.EstimatedLossAmount) / 10) * 10)
const lines = priceLines(LINE_SETS[kind], total)
const customer = `${claim.FirstName} ${claim.LastName}`
const vehicle = { name: `${claim.Year} ${claim.Make} ${claim.Model}`, vin: claim.VIN, plate: claim.LicensePlate }
const claimId = Number(claimNumber.replace(/\D/g, ''))
const today = new Date().toISOString().slice(0, 10)
const shop = kind === 'front' || kind === 'side' ? 'northgate' : 'bayside'
const [photoTitle, spots] = PHOTOS[kind]

const IMPACT = { front: 'Front', rear: 'Rear', side: 'Side', weather: 'Hood and roof', vandalism: 'Side', theft: 'Driver door', other: 'Side' }
const CRASH_TYPE = { front: 'Front impact', rear: 'Rear-end', side: 'Sideswipe', other: 'Other' }

const files = {
  'repair-estimate.pdf': estimate({
    loss: { date: claim.IncidentDate, type: claim.IncidentTypeLabel, impact: IMPACT[kind] },
    shop, number: `E-${40000 + claimId}`, date: today, customer, claim: claimNumber, policy: claim.PolicyNumber, vehicle, lines,
    notes: [`Damage as reported: ${claim.IncidentDescription}`],
  }),
  'damage-photo.jpg': photo(photoTitle, vehicle, claimNumber, spots),
}

const policeIncidents = [INCIDENT.Collision, INCIDENT.Theft, INCIDENT.Vandalism, INCIDENT.OthersProperty, INCIDENT.PersonInjured]
if (policeIncidents.includes(claim.IncidentType) && claim.PoliceReportStatus !== POLICE_REPORT_NOT_AVAILABLE) {
  files['police-report.pdf'] = policeReport({
    number: `MCPD-26-${20000 + claimId}`, date: claim.IncidentDate, time: claim.IncidentTime.slice(0, 5),
    location: claim.IncidentLocation, customer, vehicle,
    crashType: claim.IncidentType === INCIDENT.Collision ? CRASH_TYPE[kind] ?? 'Other' : claim.IncidentTypeLabel,
    injuries: claim.OtherPersonInjured ? 'Injury reported; see narrative' : 'None reported',
    otherProperty: claim.OtherPropertyDamaged ? 'Yes; see narrative' : 'None',
    towed: claim.NeededTowingOrRental ? 'Yes' : 'No',
    otherParty: claim.IncidentType === INCIDENT.Collision ? 'Other driver identified at the scene.' : 'Not identified.',
    narrative: [claim.IncidentDescription, 'Report taken at the request of the vehicle owner.'],
    officer: 'Ofc. R. Delgado #4120',
  })
}

const dir = join(ROOT, 'live', claimNumber)
// Start clean: after a database reset the same claim number comes back for a different claim,
// and a file this claim doesn't need (e.g. an old police report) must not linger.
rmSync(dir, { recursive: true, force: true })
await writeDocuments(dir, files)

const typeOf = { 'repair-estimate.pdf': 'Repair Estimate', 'damage-photo.jpg': 'Damage Photo', 'police-report.pdf': 'Police Report' }
console.log(`Documents for ${claimNumber} (${customer}, ${vehicle.name}), estimate total $${total.toLocaleString('en-US')}:`)
for (const name of Object.keys(files)) console.log(`  ${join(dir, name)}   -> upload as "${typeOf[name]}"`)
