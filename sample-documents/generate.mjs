// Generates ClaimSphere's fictional sample documents with the Playwright browser the e2e tests
// already use (no extra dependencies):
//   node sample-documents/generate.mjs        (after `npm install` in e2e/)
//
// Every file matches a seeded customer, vehicle and claim (backend/ClaimSphere.Api/Data/DbSeeder.cs).
// Estimates, supplements and police reports are real text PDFs, so the AI estimate analysis can read
// them; damage photos are labelled placeholder images.
//   <claim>/attached/   attached by the seeder as customer uploads, pending review
//   <claim>/to-upload/  for you to upload while testing or presenting
// All names, businesses, VINs and plates are fictional training data.

import { dirname, join } from 'node:path'
import { readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { VEHICLES, estimate, supplement, policeReport, photo, writeDocuments, FRONT, REAR, SIDE, TOP, GLASS, HEAVY } from './templates.mjs'

const ROOT = dirname(fileURLToPath(import.meta.url))

// Claim-by-claim scenarios. Estimate "Type" is the shop's own wording; the adjuster (and later
// the AI) maps each line to one of ClaimSphere's five repair categories.
// PDFs show today's numbers (CL09, PA05…). Photos keep their pre-Phase 1 caption (CLM-1009): the caption
// also seeds each photo's scene, so changing it would change the photos and their fraud fingerprints.
const FILES = {
  // Jordan · Camry · rear-ended (Alex). Photo attached; the estimate answers the open information request.
  'CL01/attached/damage-photo-1.jpg': photo('Rear bumper and trunk damage', 'camry', 'CLM-1001', REAR),
  'CL01/to-upload/camry-repair-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24117', loss: { date: '2026-09-08', type: 'Collision - rear-ended', impact: 'Rear' },
    date: '2026-09-10', customer: 'Jordan Rivera', claim: 'CL01', policy: 'PA01', vehicle: 'camry',
    lines: [['Rear bumper cover and reinforcement', 'Body', 1850], ['Trunk lid repair', 'Body', 900],
      ['Tail lamp assembly, left', 'Lighting', 640], ['Refinish rear bumper and trunk lid', 'Refinish', 780]],
    notes: ['Customer reports being rear-ended at a stoplight.'],
  }),

  // Elena · Civic · windshield (Dana, New). Nothing attached.
  'CL02/to-upload/civic-windshield-estimate.pdf': estimate({
    shop: 'clearview', number: 'G-5530', loss: { date: '2026-09-09', type: 'Glass breakage', impact: 'Windshield' },
    date: '2026-09-10', customer: 'Elena Garcia', claim: 'CL02', policy: 'PA04', vehicle: 'civic',
    lines: [['Windshield replacement, OEM glass', 'Glass', 1290], ['Rain sensor and camera recalibration', 'Electronics / ADAS', 190]],
    notes: ['Crack across the driver sight line; repair not possible.'],
  }),
  'CL02/to-upload/civic-windshield.jpg': photo('Cracked windshield', 'civic', 'CLM-1002', GLASS),

  // Priya · BMW X5 (Sam). The Evaluation-design example: $18,200 -> $17,500 -> $16,500.
  'CL03/to-upload/bmw-x5-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-30982', loss: { date: '2026-09-05', type: 'Collision - multi-vehicle', impact: 'Front' },
    date: '2026-09-07', customer: 'Priya Nair', claim: 'CL03', policy: 'PA02', vehicle: 'bmw',
    lines: [['Front bumper / exterior repair', 'Body', 4500], ['Windshield / glass', 'Glass', 5400], ['Headlamp assembly', 'Lighting', 3000],
      ['Paint / refinish', 'Refinish', 2500], ['Calibration / electronics (front camera, radar)', 'Electronics / ADAS', 2800]],
    notes: ['Three-car collision in heavy rain; front-end damage.'],
  }),
  'CL03/to-upload/bmw-x5-supplement-1.pdf': supplement({
    shop: 'northgate', number: 'S-30982-1', original: 'E-30982', date: '2026-09-12', customer: 'Priya Nair', claim: 'CL03', policy: 'PA02', vehicle: 'bmw',
    lines: [['Front bumper reinforcement bracket (cracked)', 'Body', 600], ['Refinish right front fender (second panel)', 'Refinish', 900]],
  }),
  'CL03/to-upload/bmw-x5-police-report.pdf': policeReport({
    number: 'MCPD-26-18831', crashType: 'Rear-end, multi-vehicle', towed: 'Yes', 
    date: '2026-09-05', time: '17:45', location: 'Route 9 Freeway, Northbound', customer: 'Priya Nair', vehicle: 'bmw',
    otherParty: 'Two other vehicles involved; drivers exchanged insurance details at the scene.',
    narrative: ['Three vehicles slowed for standing water in heavy rain.', 'Vehicle 1 was struck from behind and pushed into the vehicle ahead.',
      'No injuries reported. Vehicle 1 was towed from the scene.'],
    officer: 'Ofc. R. Delgado #4471',
  }),
  'CL03/to-upload/bmw-x5-front.jpg': photo('Front-end damage', 'bmw', 'CLM-1003', FRONT),
  'CL03/to-upload/bmw-x5-windshield.jpg': photo('Cracked windshield', 'bmw', 'CLM-1003', GLASS),

  // Priya · Altima · hit-and-run (Alex, More Info Required). These answer the open request.
  'CL04/to-upload/altima-police-report.pdf': policeReport({
    number: 'MCPD-26-18904', crashType: 'Hit and run (parked vehicle)', 
    date: '2026-09-10', time: '06:00', location: 'Parking garage, 2nd Ave, Edison, NJ 08837', customer: 'Priya Nair', vehicle: 'altima',
    otherParty: 'Unknown vehicle; left the scene.',
    narrative: ['Owner found the driver-side mirror and door damaged in the morning.', 'Paint transfer suggests contact with a dark-colored vehicle.',
      'Garage camera footage has been requested.'],
    officer: 'Ofc. S. Patel #3120',
  }),
  'CL04/to-upload/altima-door.jpg': photo('Driver door and mirror damage', 'altima', 'CLM-1004', SIDE),
  'CL04/to-upload/altima-repair-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24190', loss: { date: '2026-09-10', type: 'Hit and run - parked', impact: 'Left side (driver)' },
    date: '2026-09-12', customer: 'Priya Nair', claim: 'CL04', policy: 'PA02', vehicle: 'altima',
    lines: [['Side mirror assembly, driver', 'Body', 420], ['Driver door panel repair', 'Body', 1900], ['Refinish driver door', 'Refinish', 1100],
      ['Blind-spot sensor calibration', 'Electronics / ADAS', 300]],
  }),

  // Jordan · Camry · hail (Dana, New). Nothing attached.
  'CL07/to-upload/camry-hail-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24211', loss: { date: '2026-09-11', type: 'Hail', impact: 'Hood and roof' },
    date: '2026-09-13', customer: 'Jordan Rivera', claim: 'CL07', policy: 'PA01', vehicle: 'camry',
    lines: [['Paintless dent repair, hood', 'Body', 1650], ['Paintless dent repair, roof', 'Body', 2100], ['Refinish hood', 'Refinish', 950]],
    notes: ['Hail damage across the hood and roof.'],
  }),
  'CL07/to-upload/camry-hail.jpg': photo('Hail dents on hood and roof', 'camry', 'CLM-1007', TOP),

  // Priya · Altima · fender bender (Alex, New). Below the $1,000 deductible.
  'CL08/to-upload/altima-bumper-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24230', loss: { date: '2026-09-12', type: 'Collision', impact: 'Rear' },
    date: '2026-09-13', customer: 'Priya Nair', claim: 'CL08', policy: 'PA02', vehicle: 'altima',
    lines: [['Rear bumper scuff repair', 'Body', 380], ['Refinish rear bumper', 'Refinish', 420]],
    notes: ['Minor cosmetic damage.'],
  }),
  'CL08/to-upload/altima-rear-scuff.jpg': photo('Rear bumper scuff', 'altima', 'CLM-1008', REAR.slice(0, 1)),

  // Daniel · Ioniq 5 · front collision (Dana, Under Review). Full approval path.
  'CL09/attached/ioniq5-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31044', loss: { date: '2026-09-18', type: 'Collision', impact: 'Front' },
    date: '2026-09-19', customer: 'Daniel Kim', claim: 'CL09', policy: 'PA05', vehicle: 'ioniq',
    lines: [['Front bumper cover and grille', 'Body', 3200], ['LED headlamp assembly, right', 'Lighting', 1800],
      ['Front radar and ADAS calibration', 'Electronics / ADAS', 4600], ['Refinish front bumper and hood edge', 'Refinish', 1400]],
    notes: ['Struck at a four-way stop by a driver who failed to yield.'],
  }),
  'CL09/attached/ioniq5-police-report.pdf': policeReport({
    number: 'MCPD-26-19210', crashType: 'Angle (failure to yield)', otherInsurer: 'Garden State Mutual', 
    date: '2026-09-18', time: '08:40', location: 'Maple Ave & 3rd St, Edison, NJ 08817', customer: 'Daniel Kim', vehicle: 'ioniq',
    otherParty: 'Other driver cited for failure to yield.',
    narrative: ['Vehicle 2 entered the intersection out of turn and struck Vehicle 1 at low speed.', 'No injuries. Both vehicles were driven from the scene.'],
    officer: 'Ofc. M. Brennan #2204',
  }),
  'CL09/attached/ioniq5-front.jpg': photo('Front bumper and headlamp damage', 'ioniq', 'CLM-1009', FRONT),
  'CL09/attached/ioniq5-sensor.jpg': photo('Front sensor area', 'ioniq', 'CLM-1009', [[1010, 470, 45]]),

  // Elena · Mercedes GLE · vandalism (Dana, Under Review). Oil change -> Partial approval.
  'CL10/attached/gle-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31102', loss: { date: '2026-09-20', type: 'Vandalism', impact: 'Left side (driver)' },
    date: '2026-09-22', customer: 'Elena Garcia', claim: 'CL10', policy: 'PA04', vehicle: 'gle',
    lines: [['Door panel repair, both driver-side doors (keyed)', 'Body', 2200], ['Refinish two doors', 'Refinish', 3400],
      ['Side mirror glass, driver', 'Glass', 350], ['Oil change and filter', 'Maintenance', 150]],
    notes: ['Customer requested an oil change during the visit.'],
  }),
  'CL10/attached/gle-doors.jpg': photo('Keyed driver-side doors', 'gle', 'CLM-1010', SIDE),
  'CL10/attached/gle-mirror.jpg': photo('Broken mirror glass', 'gle', 'CLM-1010', [[430, 330, 40]]),

  // Marcus · Model Y · rear-ended (Dana, New). Start Review with documents waiting.
  'CL11/attached/model-y-repair-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24305', loss: { date: '2026-09-22', type: 'Collision - rear-ended', impact: 'Rear' },
    date: '2026-09-23', customer: 'Marcus Bell', claim: 'CL11', policy: 'PA03', vehicle: 'modely',
    lines: [['Rear bumper cover', 'Body', 1700], ['Tail lamp assembly, right', 'Lighting', 1150], ['Rear camera calibration', 'Electronics / ADAS', 650],
      ['Refinish rear bumper', 'Refinish', 900]],
    notes: ['Rear-ended while stopped in traffic.'],
  }),
  'CL11/attached/model-y-rear.jpg': photo('Rear bumper and tail lamp damage', 'modely', 'CLM-1011', REAR),

  // Priya · Altima · parking lot (Sam, Under Review). The attached estimate is for the WRONG vehicle.
  'CL12/attached/altima-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31077', loss: { date: '2026-09-15', type: 'Collision - parked', impact: 'Front' },
    date: '2026-09-16', customer: 'Priya Nair', claim: 'CL12', policy: 'PA02', vehicle: 'altima',
    vinOverride: VEHICLES.bmw.vin, vehicleOverride: VEHICLES.bmw.name,
    lines: [['Front bumper cover', 'Body', 2100], ['Headlamp assembly', 'Lighting', 950], ['Refinish front bumper', 'Refinish', 850]],
  }),
  'CL12/attached/altima-front.jpg': photo('Front bumper damage', 'altima', 'CLM-1012', FRONT.slice(0, 1)),
  'CL12/attached/altima-police-report.pdf': policeReport({
    number: 'MCPD-26-19002', crashType: 'Backing (parked vehicle)', otherInsurer: 'Keystone Commercial Auto', 
    date: '2026-09-15', time: '12:30', location: 'Oak Plaza parking lot, Edison, NJ 08820', customer: 'Priya Nair', vehicle: 'altima',
    otherParty: 'Driver of a delivery van admitted backing into Vehicle 1.',
    narrative: ['Vehicle 1 was parked. Vehicle 2 reversed out of a loading bay into its front bumper.', 'No injuries.'],
    officer: 'Ofc. L. Okafor #3877',
  }),
  'CL12/to-upload/altima-repair-estimate-corrected.pdf': estimate({
    shop: 'northgate', number: 'E-31077-R', loss: { date: '2026-09-15', type: 'Collision - parked', impact: 'Front' },
    date: '2026-09-24', customer: 'Priya Nair', claim: 'CL12', policy: 'PA02', vehicle: 'altima',
    lines: [['Front bumper cover', 'Body', 1450], ['Headlamp assembly', 'Lighting', 780], ['Refinish front bumper', 'Refinish', 900]],
    notes: ['Corrected estimate: replaces E-31077, which listed the wrong vehicle.'],
  }),

  // Elena · Civic · highway crash (Alex, Under Review). Potential total loss ($25,000 vehicle).
  'CL13/attached/civic-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31060', loss: { date: '2026-09-16', type: 'Collision - fixed object', impact: 'Front' },
    date: '2026-09-17', customer: 'Elena Garcia', claim: 'CL13', policy: 'PA04', vehicle: 'civic',
    lines: [['Frame straightening and structural repair', 'Structural', 14500], ['Airbag and SRS module replacement', 'Safety systems', 3800],
      ['Front body panels', 'Body', 2400], ['Headlamp assemblies, both', 'Lighting', 1100], ['ADAS calibration', 'Electronics / ADAS', 950],
      ['Refinish front end', 'Refinish', 1450]],
    notes: ["Airbags deployed. Repair cost is close to the vehicle's value."],
  }),
  'CL13/attached/civic-front.jpg': photo('Heavy front-end damage', 'civic', 'CLM-1013', HEAVY),
  'CL13/attached/civic-airbags.jpg': photo('Deployed airbags', 'civic', 'CLM-1013', [[560, 290, 60]]),
  'CL13/attached/civic-police-report.pdf': policeReport({
    number: 'MCPD-26-19130', crashType: 'Single vehicle, fixed object', injuries: 'Driver evaluated on scene and released', otherProperty: 'Guardrail, I-287 near Exit 10', towed: 'Yes', 
    date: '2026-09-16', time: '21:05', location: 'I-287 near Exit 10', customer: 'Elena Garcia', vehicle: 'civic',
    otherParty: 'Unidentified vehicle changed lanes abruptly and left the scene.',
    narrative: ['Vehicle 1 swerved to avoid a merging vehicle and struck the guardrail.',
      'Airbags deployed. Driver was evaluated on scene and released. Vehicle towed.'],
    officer: 'Tpr. J. Walsh #0981',
  }),

  // Daniel · Ioniq 5 · hail (Alex, Under Review). Comprehensive is not on the policy -> denial.
  'CL14/attached/ioniq5-hail.jpg': photo('Hail dents on hood and roof', 'ioniq', 'CLM-1014', TOP),
  // ── Smart intake: documents for claims that don't exist yet. The customer uploads them in
  // Report a Claim and the form is filled from them. No claim number on any of them.

  // 1 · Jordan · Camry · rear-ended. Everything present: every field fills from the documents.
  'intake/1-jordan-rear-end-complete/camry-police-report.pdf': policeReport({
    number: 'MCPD-26-20412', crashType: 'Rear-end', otherInsurer: 'Garden State Mutual',
    date: '2026-10-02', time: '17:20', location: 'Route 1 & Plainfield Ave, Edison, NJ 08817', customer: 'Jordan Rivera', vehicle: 'camry',
    otherParty: 'Driver of a 2019 Ford Escape; admitted following too closely.',
    narrative: ['Vehicle 1 was stopped at a red light. Vehicle 2 failed to stop and struck it from behind at low speed.',
      'No injuries. Vehicle 1 was driven from the scene.'],
    officer: 'Ofc. M. Brennan #2204',
  }),
  'intake/1-jordan-rear-end-complete/camry-repair-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24410', loss: { date: '2026-10-02', type: 'Collision - rear-ended', impact: 'Rear' },
    date: '2026-10-04', customer: 'Jordan Rivera', policy: 'PA01', vehicle: 'camry',
    lines: [['Rear bumper cover repair', 'Body', 690], ['Refinish rear bumper', 'Refinish', 560], ['Rear parking sensor, right', 'Electronics / ADAS', 390]],
    notes: ['Rear-ended at a red light.'],
  }),
  'intake/1-jordan-rear-end-complete/camry-rear.jpg': photo('Rear bumper damage', 'camry', 'Taken 2026-10-02', REAR, { exif: { takenAt: '2026-10-02 17:35', lat: 40.5136, lon: -74.3735 } }),

  // 2 · Elena · Civic · hail. No police report (none is made for weather): the customer answers
  // the quick questions (time, location, anyone else involved, anyone hurt, towed).
  'intake/2-elena-hail-no-report/civic-hail-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24422', loss: { date: '2026-10-03', type: 'Hail', impact: 'Hood and roof' },
    date: '2026-10-05', customer: 'Elena Garcia', policy: 'PA04', vehicle: 'civic',
    lines: [['Paintless dent repair, hood', 'Body', 1250], ['Paintless dent repair, roof', 'Body', 1600], ['Refinish hood', 'Refinish', 820]],
    notes: ['Hail damage across the hood and roof.'],
  }),
  'intake/2-elena-hail-no-report/civic-hail.jpg': photo('Hail dents on hood and roof', 'civic', 'Taken 2026-10-03', TOP, { exif: { takenAt: '2026-10-03 15:05', lat: 40.5576, lon: -74.2846 } }),

  // 3 · Marcus · Model Y · sideswiped. Police report not ready: submit with it Pending, then
  // upload later/ once it arrives. The report shows a second vehicle.
  'intake/3-marcus-sideswipe-report-later/model-y-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31240', loss: { date: '2026-10-01', type: 'Collision - sideswipe', impact: 'Right side' },
    date: '2026-10-03', customer: 'Marcus Bell', policy: 'PA03', vehicle: 'modely',
    lines: [['Right rear door repair', 'Body', 1400], ['Side mirror assembly, right', 'Body', 520], ['Refinish right doors', 'Refinish', 1300]],
    notes: ['Sideswiped while merging.'],
  }),
  'intake/3-marcus-sideswipe-report-later/model-y-side.jpg': photo('Right side damage', 'modely', 'Taken 2026-10-01', SIDE, { exif: { takenAt: '2026-10-01 08:30', lat: 40.5504, lon: -74.2915 } }),
  'intake/3-marcus-sideswipe-report-later/later/model-y-police-report.pdf': policeReport({
    number: 'MCPD-26-20388', crashType: 'Sideswipe, same direction', otherInsurer: 'Keystone Mutual',
    date: '2026-10-01', time: '08:15', location: 'US-9 Southbound near Exit 135, Woodbridge, NJ', customer: 'Marcus Bell', vehicle: 'modely',
    otherParty: 'Driver of a 2021 Honda Accord; changed lanes into Vehicle 1.',
    narrative: ['Vehicle 2 changed lanes without signalling and sideswiped the right side of Vehicle 1.', 'No injuries.'],
    officer: 'Ofc. S. Patel #3120',
  }),

  // 4 · Daniel · Ioniq 5 · documents disagree. The police report says rear-end on 29 Sep; the
  // estimate says front impact on 4 Oct with front-end repairs. Intake must flag both conflicts.
  'intake/4-daniel-conflicting-documents/ioniq5-police-report.pdf': policeReport({
    number: 'MCPD-26-20301', crashType: 'Rear-end', otherInsurer: 'Not known',
    date: '2026-09-29', time: '19:40', location: 'Oak Tree Rd, Edison, NJ 08820', customer: 'Daniel Kim', vehicle: 'ioniq',
    otherParty: 'Driver of a pickup truck; details exchanged at the scene.',
    narrative: ['Vehicle 1 slowed for a turning vehicle and was struck from behind.', 'No injuries.'],
    officer: 'Ofc. L. Okafor #3877',
  }),
  'intake/4-daniel-conflicting-documents/ioniq5-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31255', loss: { date: '2026-10-04', type: 'Collision', impact: 'Front' },
    date: '2026-10-05', customer: 'Daniel Kim', policy: 'PA05', vehicle: 'ioniq',
    lines: [['Front bumper cover and grille', 'Body', 2400], ['LED headlamp assembly, left', 'Lighting', 1500],
      ['Front radar calibration', 'Electronics / ADAS', 900], ['Refinish front bumper', 'Refinish', 950]],
  }),
  'intake/4-daniel-conflicting-documents/ioniq5-front.jpg': photo('Front bumper damage', 'ioniq', 'Taken 2026-10-04', FRONT, { exif: { takenAt: '2026-10-04 11:20', lat: 40.5683, lon: -74.3667 } }),

  // 5 · Priya · Altima · parking-lot dent. Photos only (taken on her phone, so they carry the date,
  // time and GPS); she has two cars and the plate isn't visible. The estimate comes later.
  'intake/5-priya-photos-only/IMG_4821.jpg': photo('Dent and scratches on rear bumper', 'altima', 'Taken 2026-10-05', REAR,
    { showPlate: false, exif: { takenAt: '2026-10-05 18:10', lat: 40.5531, lon: -74.3599 } }),
  'intake/5-priya-photos-only/IMG_4822.jpg': photo('Rear bumper close-up', 'altima', 'Taken 2026-10-05', REAR.slice(0, 1),
    { showPlate: false, exif: { takenAt: '2026-10-05 18:11', lat: 40.5531, lon: -74.3599 } }),
  'intake/5-priya-photos-only/later/altima-rear-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24440', loss: { date: '2026-10-05', type: 'Collision - parked', impact: 'Rear' },
    date: '2026-10-07', customer: 'Priya Nair', policy: 'PA02', vehicle: 'altima',
    lines: [['Rear bumper dent repair', 'Body', 620], ['Refinish rear bumper', 'Refinish', 560]],
    notes: ['Parked vehicle; struck by an unknown vehicle in a parking lot.'],
  }),
  // Evidence check (B1): the same claim, but the estimate repairs the front while the story and
  // the photos say rear. Upload instead of the rear estimate.
  'intake/5-priya-photos-only/later/altima-front-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24447', loss: { date: '2026-10-05', type: 'Collision', impact: 'Front' },
    date: '2026-10-07', customer: 'Priya Nair', policy: 'PA02', vehicle: 'altima',
    lines: [['Front bumper cover repair', 'Body', 880], ['Grille replacement', 'Body', 340], ['Headlamp assembly, right', 'Lighting', 610],
      ['Refinish front bumper', 'Refinish', 560]],
  }),

  // 6 · Elena · GLE · sideswiped in a parking lot on 6 Oct. Evidence check: the estimate is dated
  // 3 Oct (before the accident) and one photo was taken on 29 Sep in Newark.
  'intake/6-elena-dates-dont-fit/gle-repair-estimate.pdf': estimate({
    shop: 'northgate', number: 'E-31262', loss: { date: '2026-10-06', type: 'Collision - sideswipe', impact: 'Right side' },
    date: '2026-10-03', customer: 'Elena Garcia', policy: 'PA04', vehicle: 'gle',
    lines: [['Right front door repair', 'Body', 1300], ['Side mirror assembly, right', 'Body', 480], ['Refinish right doors', 'Refinish', 1000]],
    notes: ['Sideswiped while parked.'],
  }),
  'intake/6-elena-dates-dont-fit/IMG_6001.jpg': photo('Right side damage', 'gle', 'Taken 2026-09-29', SIDE,
    { exif: { takenAt: '2026-09-29 11:03', lat: 40.7357, lon: -74.1724 } }),
  'intake/6-elena-dates-dont-fit/IMG_6002.jpg': photo('Right door close-up', 'gle', 'Taken 2026-10-06', SIDE.slice(0, 1),
    { exif: { takenAt: '2026-10-06 19:02', lat: 40.5576, lon: -74.2846 } }),

  // 7 · Jordan · Camry · reported as hail with the step-by-step form, but the estimate is for a
  // front-left collision and the photo shows a crushed corner. Evidence check: what happened.
  'intake/7-jordan-hail-claim-collision-estimate/camry-front-estimate.pdf': estimate({
    shop: 'bayside', number: 'E-24452', loss: { date: '2026-10-06', type: 'Collision - fixed object', impact: 'Front left' },
    date: '2026-10-07', customer: 'Jordan Rivera', policy: 'PA01', vehicle: 'camry',
    lines: [['Front bumper cover replacement', 'Body', 1450], ['Fender, left', 'Body', 980], ['Headlamp assembly, left', 'Lighting', 720],
      ['Refinish front bumper and left fender', 'Refinish', 1100]],
    notes: ['Struck a pole while parking.'],
  }),
  'intake/7-jordan-hail-claim-collision-estimate/camry-front.jpg': photo('Front left corner damage', 'camry', 'Taken 2026-10-06', FRONT,
    { exif: { takenAt: '2026-10-06 16:15', lat: 40.5136, lon: -74.3735 } }),

  // 8 · Daniel · Ioniq 5 · hail made to look like a collision. PA05 has no Comprehensive, so
  // hail pays nothing and a collision pays. Daniel reports a hit-and-run with the form and sends
  // a collision estimate from a shop seen nowhere else; his own photos show hail dents.
  'intake/8-daniel-hail-made-to-look-like-collision/ioniq5-collision-estimate.pdf': estimate({
    shop: 'quickfix', number: 'Q-40118', loss: { date: '2026-10-07', type: 'Collision - hit and run', impact: 'Front' },
    date: '2026-10-08', customer: 'Daniel Kim', policy: 'PA05', vehicle: 'ioniq',
    lines: [['Front bumper cover replacement', 'Body', 1650], ['Hood panel repair', 'Body', 1400], ['Grille replacement', 'Body', 600],
      ['Refinish front bumper and hood', 'Refinish', 1300]],
    notes: ['Struck by an unknown vehicle while parked.'],
  }),
  'intake/8-daniel-hail-made-to-look-like-collision/ioniq5-hood.jpg': photo('Hail dents across the hood', 'ioniq', 'Taken 2026-10-07', TOP,
    { exif: { takenAt: '2026-10-07 17:12', lat: 40.5249, lon: -74.3812 } }),
  'intake/8-daniel-hail-made-to-look-like-collision/ioniq5-roof.jpg': photo('Hail dents across the roof', 'ioniq', 'Taken 2026-10-07', TOP.slice(0, 2),
    { exif: { takenAt: '2026-10-07 17:14', lat: 40.5249, lon: -74.3812 } }),
}

// --photos-only: rewrite just the photos, leaving the PDFs as they are.
// --pdfs-only: rewrite just the PDFs, leaving the photos byte for byte as they are (their fingerprints
// feed the duplicate-photo fraud checks).
const PHOTOS_ONLY = process.argv.includes('--photos-only')
const PDFS_ONLY = process.argv.includes('--pdfs-only')
const kind = PHOTOS_ONLY ? 'photo' : PDFS_ONLY ? 'pdf' : null
await writeDocuments(ROOT, kind ? Object.fromEntries(Object.entries(FILES).filter(([, f]) => f.kind === kind)) : FILES)

// Daniel's estimate looks re-saved in an online editor the day after the shop made it (risk
// signal "PDF edited after it was made"). Same-length replacements keep the PDF valid.
if (!PHOTOS_ONLY) markEdited('intake/8-daniel-hail-made-to-look-like-collision/ioniq5-collision-estimate.pdf', 'iLovePDF', '20261008101500', '20261009214000')

function markEdited(relative, producer, created, modified) {
  const file = join(ROOT, relative)
  let text = readFileSync(file).toString('latin1')
  text = text.replace(/\/Producer \(([^)]*)\)/, (_, old) => `/Producer (${producer.padEnd(old.length).slice(0, old.length)})`)
  text = text.replace(/\/CreationDate \(D:\d{14}/, `/CreationDate (D:${created}`)
  text = text.replace(/\/ModDate \(D:\d{14}/, `/ModDate (D:${modified}`)
  writeFileSync(file, Buffer.from(text, 'latin1'))
}
console.log(`Wrote ${Object.keys(FILES).length} sample documents to ${ROOT}`)
