export const CLAIM_STATUS_LABELS = [
  'Waiting for Documents',
  'New',
  'Under Review',
  'More Info Required',
  'Approved',
  'Denied',
  'Settlement In Progress',
  'Closed',
]

export const CLAIM_STATUS_BADGE = [
  'badge-warning',
  'badge-warning',
  'badge-warning',
  'badge-warning',
  'badge-success',
  'badge-error',
  'badge-warning',
  'badge-success',
]

export const CLAIM_SEVERITY_LABELS = ['Low', 'Medium', 'High']

export const CLAIM_SEVERITY = {
  LOW: 0,
  MEDIUM: 1,
  HIGH: 2,
}

export const POLICE_REPORT_STATUS_LABELS = ['Available', 'Pending', 'Not Available']

// Same order as the backend ClaimDocumentType enum.
export const CLAIM_DOCUMENT_TYPE = {
  POLICE_REPORT: 0,
  DAMAGE_PHOTO: 1,
  REPAIR_ESTIMATE: 2,
  OTHER: 3,
  FIRE_REPORT: 4,
  REPAIR_INVOICE: 5,
}

export const CLAIM_DOCUMENT_TYPE_LABELS = [
  'Police Report',
  'Damage Photo',
  'Repair Estimate',
  'Other',
  'Fire Department Report',
  'Final Repair Invoice',
]

// The documents offered for a car claim (the fire department report is for homes only).
export const CAR_DOCUMENT_TYPES = [0, 1, 2, 3].map((value) => ({ value, label: CLAIM_DOCUMENT_TYPE_LABELS[value] }))

// The documents offered for a home claim (LOB Phase 4b), in the order shown.
export const HOME_DOCUMENT_TYPES = [
  { value: CLAIM_DOCUMENT_TYPE.DAMAGE_PHOTO, label: 'Damage Photo' },
  { value: CLAIM_DOCUMENT_TYPE.FIRE_REPORT, label: 'Fire Department Report' },
  { value: CLAIM_DOCUMENT_TYPE.REPAIR_ESTIMATE, label: "Contractor's Estimate" },
  { value: CLAIM_DOCUMENT_TYPE.REPAIR_INVOICE, label: 'Final Repair Invoice / Receipts' },
  { value: CLAIM_DOCUMENT_TYPE.OTHER, label: 'Other (e.g. hotel receipts)' },
]

export function documentTypesFor(isHome) {
  return isHome ? HOME_DOCUMENT_TYPES : CAR_DOCUMENT_TYPES
}

// Same order as the backend ProductLine enum (LOB_EXPANSION_PLAN.md §1). Personal Auto and Homeowners
// can be issued; the others once their LOB phase adds their coverages.
export const PRODUCT_LINE_LABELS = [
  'Personal Auto',
  'Homeowners',
  'Commercial Auto',
  'Dwelling Fire',
  'Renters',
  'Condo',
  'General Liability',
  'Professional Liability (E&O)',
  'Cyber',
  'Employment Practices (EPLI)',
  'Directors & Officers',
  'Medical Malpractice',
  "Workers' Compensation",
]

export const PRODUCT_LINE = {
  AUTO: 0,
  HOMEOWNERS: 1,
  COMMERCIAL_AUTO: 2,
  DWELLING_FIRE: 3,
  RENTERS: 4,
  CONDO: 5,
  GENERAL_LIABILITY: 6,
  PROFESSIONAL_LIABILITY: 7,
  CYBER: 8,
  EMPLOYMENT_PRACTICES: 9,
  DIRECTORS_AND_OFFICERS: 10,
  MEDICAL_MALPRACTICE: 11,
  WORKERS_COMP: 12,
}

export const COVERAGE_TYPE_LABELS = [
  'Collision',
  'Comprehensive',
  'Property Damage Liability',
  'Bodily Injury Liability',
  'Roadside & Mobility',
  // Homeowners (LOB Phase 4a), coverages A–F
  'Dwelling',
  'Other Structures',
  'Personal Property',
  'Loss of Use',
  'Personal Liability',
  'Medical Payments',
  // Stage 5: the other products' coverages
  'Hired & Non-owned Auto',
  'Fair Rental Value',
  'Loss Assessment',
  'Bodily Injury & Property Damage',
  'Personal & Advertising Injury',
  'Premises Medical Payments',
  'Damage to Rented Premises',
  'Professional Liability',
  'Breach Response',
  'Cyber Business Interruption',
  'Network Security & Privacy Liability',
  'Employment Practices Liability',
  'D&O Side A',
  'D&O Side B',
  'D&O Side C',
  'Medical Professional Liability',
  "Workers' Compensation",
  "Employer's Liability",
]

export const COVERAGE_TYPE = {
  COLLISION: 0,
  COMPREHENSIVE: 1,
  PROPERTY_DAMAGE_LIABILITY: 2,
  BODILY_INJURY_LIABILITY: 3,
  ROADSIDE_MOBILITY: 4,
  DWELLING: 5,
  OTHER_STRUCTURES: 6,
  PERSONAL_PROPERTY: 7,
  LOSS_OF_USE: 8,
  PERSONAL_LIABILITY: 9,
  MEDICAL_PAYMENTS: 10,
  WORKERS_COMPENSATION: 27,
  EMPLOYERS_LIABILITY: 28,
}

// Short, generic "what it covers" copy per CoverageType — same order as COVERAGE_TYPE_LABELS.
// Describes what the coverage type IS, not per-policy specifics, so it's accurate for every
// policy in the system rather than invented per-policy detail. Shared by Policy Details and
// the Report a Claim wizard's coverage-selection step.
export const COVERAGE_TYPE_DESCRIPTIONS = [
  'Damage to your insured vehicle from a collision with another vehicle or object.',
  'Non-collision damage such as theft, vandalism, weather events, or falling objects.',
  "Damage you cause to another person's property.",
  'Injury-related costs for other people when you are responsible.',
  'Towing and temporary transportation after a covered event, up to one benefit cap.',
  'Damage to the house itself.',
  'Garage, fence, shed and other buildings on the property.',
  'Your belongings: furniture, clothes, electronics.',
  "Hotel or rent while your home can't be lived in.",
  "Someone else's injury or property you're responsible for.",
  'Small medical bills of guests hurt at your home.',
  "Cars the business rents or employees' own cars used for work.",
  "Rent you lose while the home can't be rented after a covered loss.",
  "Your share of a charge the condo association makes to all owners after a covered loss.",
  "Injury to others or damage to their property caused by the business.",
  'Claims of libel, slander or copying in advertising.',
  "Small medical bills of people hurt at the business's premises, whoever was at fault.",
  'Damage to premises the business rents.',
  'Claims that a professional mistake or omission cost a client money.',
  'Costs of handling a data breach: forensics, notifying customers, credit monitoring.',
  'Income lost while systems are down after a cyber attack.',
  'Claims from others whose data was exposed or systems harmed.',
  'Claims of wrongful termination, discrimination or harassment by employees.',
  'Directors and officers personally, when the company can’t indemnify them.',
  'The company’s payments to indemnify its directors and officers.',
  'The company itself, for securities and similar claims.',
  'Claims that medical treatment caused harm.',
  "Employees' medical bills and lost wages after a work injury, as the state's law sets.",
  "Employees' claims that the employer's negligence caused their injury.",
]

// The home on a Homeowners policy (same order as the backend enums).
export const CONSTRUCTION_TYPE_LABELS = ['Frame', 'Masonry', 'Steel', 'Other']
export const ROOF_MATERIAL_LABELS = ['Asphalt shingle', 'Metal', 'Tile', 'Slate', 'Wood shake', 'Other']
export const OCCUPANCY_LABELS = ['The owner lives there', 'Rented out to tenants', 'Empty (no one lives there)']
export const OCCUPANCY = { OWNER_OCCUPIED: 0, RENTED: 1, VACANT: 2 }
export const SETTLEMENT_BASIS_LABELS = ['Replacement cost', 'Actual cash value']

// Matches the backend VehicleClass enum.
export const VEHICLE_CLASS_LABELS = ['Standard', 'Luxury', 'EV']

// "2025 BMW X5" — the vehicle's display name.
export function formatVehicle(vehicle) {
  return vehicle ? `${vehicle.year} ${vehicle.make} ${vehicle.model}` : ''
}

// Every vehicle a policy insures (policy.policyVehicles[].vehicle).
// Cars on the policy now or from a date ahead; a car whose cover has ended is left out (C2).
export function policyVehicles(policy) {
  const today = new Date().toISOString().slice(0, 10)
  return (policy?.policyVehicles ?? []).filter((pv) => !pv.coveredUntil || pv.coveredUntil >= today).map((pv) => pv.vehicle).filter(Boolean)
}

// A policy's coverages for its latest term (a renewed policy carries each term's rows; later terms have
// higher ids).
export function currentTermCoverages(policy) {
  const coverages = policy?.coverages ?? []
  if (coverages.length === 0) return coverages
  const latest = Math.max(...coverages.map((c) => c.policyTermId ?? 0))
  return coverages.filter((c) => (c.policyTermId ?? 0) === latest)
}

// Vehicle requests (C2, backend VehicleRequestStatus / VehicleRequestKind).
export const VEHICLE_REQUEST_STATUS = {
  APPLIED: 0,
  NEEDS_REVIEW: 1,
  APPROVED: 2,
  DECLINED: 3,
}

export const VEHICLE_REQUEST_KIND = {
  ADD: 0,
  REMOVE: 1,
}

export const INCIDENT_TYPE_LABELS = [
  'Collision with Vehicle or Object',
  'Theft',
  'Weather or Natural Event',
  'Vandalism',
  "Damage to Another's Property",
  'Another Person Injured',
  'Other / Not Sure',
  'Fire or smoke',
  // Stage 5: Liability and Workers' Comp causes
  'Premises injury',
  'Product defect',
  'Professional error',
  'Data breach',
  'Employment action',
  'Management decision',
  'Medical treatment',
  'Workplace injury',
  'Occupational illness',
]

// Stage 5: Liability and Workers' Comp claim details (same order as the backend enums).
export const LIABILITY_ALLEGATION_LABELS = [
  'Bodily injury',
  'Property damage',
  'Professional error',
  'Data breach',
  'Wrongful termination',
  'Discrimination or harassment',
  'Management decision',
  'Medical treatment',
  'Advertising injury',
  'Other',
]
export const WORK_INJURY_LABELS = ['Strain or sprain', 'Fracture', 'Cut', 'Burn', 'Bruise', 'Repetitive motion', 'Illness', 'Other']

// The money record (LOB Phase 3): which pot, and what kind of row.
export const RESERVE_BUCKET_LABELS = ['Loss', 'ALAE (defence)', 'Medical', 'Indemnity (wages)', 'Paid now (ACV)', 'Held back (depreciation)']
export const TRANSACTION_TYPE_LABELS = ['Reserve set', 'Reserve change', 'Payment', 'Recovery']

// Homeowners (LOB Phase 4b): fire or smoke is the only cause a home claim can be reported for so far.
export const INCIDENT_TYPE_FIRE = 7

// Incident types offered as the *cause* in the wizard. Damage to another's property and
// another person injured are reported as incident facts instead (INCIDENT_FACTS); their
// enum values stay for existing claims.
export const INCIDENT_CAUSE_TYPES = [0, 1, 2, 3, 6]

// "What happened?" — matches the backend IncidentFact enum order. `field` is the claim /
// draft / request property. Coverage is derived from these by the backend, never picked.
export const INCIDENT_FACTS = [
  { fact: 0, field: 'ownVehicleDamaged', label: 'My vehicle was damaged' },
  { fact: 1, field: 'otherPropertyDamaged', label: 'Another vehicle or property was damaged' },
  { fact: 2, field: 'otherPersonInjured', label: 'Someone else was injured' },
  { fact: 3, field: 'neededTowingOrRental', label: 'I needed towing or a rental' },
]

export const NO_INCIDENT_FACTS = Object.fromEntries(INCIDENT_FACTS.map((f) => [f.field, false]))

// "What was damaged?" for a home (LOB Phase 4b), continuing the IncidentFact enum. Each item has
// one coverage, so the hint is fixed; the backend still decides (eligibility.components).
export const HOME_FACTS = [
  { fact: 4, field: 'houseDamaged', label: 'The house itself', coverageType: COVERAGE_TYPE.DWELLING },
  { fact: 5, field: 'otherStructuresDamaged', label: 'Garage, fence or shed', coverageType: COVERAGE_TYPE.OTHER_STRUCTURES },
  { fact: 6, field: 'belongingsDamaged', label: 'Our belongings', coverageType: COVERAGE_TYPE.PERSONAL_PROPERTY },
  { fact: 7, field: 'stayedElsewhere', label: 'We had to stay somewhere else', coverageType: COVERAGE_TYPE.LOSS_OF_USE },
]

export const NO_HOME_FACTS = Object.fromEntries(HOME_FACTS.map((f) => [f.field, false]))

// "48 Maple Avenue, Edison, NJ 08817": the home on a Homeowners policy, or a home claim's home.
export function formatHome(home) {
  return home ? `${home.street}, ${home.city}, ${home.state} ${home.zip}` : ''
}

// What a claim is for: "⌂ 48 Maple Avenue, Edison, NJ 08817" for a home (customer view: claim.home;
// adjuster view: claim.property), otherwise the vehicle.
export function claimSubject(claim) {
  if (claim?.home?.address) return `⌂ ${claim.home.address}`
  if (claim?.property?.insuredProperty) return `⌂ ${formatHome(claim.property.insuredProperty)}`
  return commercialSubject(claim) ?? formatVehicle(claim?.vehicle)
}

// Stage 5: what a Liability or Workers' Comp claim is about (adjuster view: claim.liability / claim.workersComp).
export function commercialSubject(claim) {
  if (claim?.workersComp) return `Injured: ${claim.workersComp.injuredEmployeeName}`
  if (claim?.liability) return claim.thirdPartyClaimant ? `Claimant: ${claim.thirdPartyClaimant.name}` : 'Liability claim'
  if (claim?.business) return claim.business.injuredEmployeeName ? `Injured: ${claim.business.injuredEmployeeName}` : `Claimant: ${claim.business.claimantName ?? '—'}`
  return null
}

export function isCommercialClaim(claim) {
  return Boolean(claim?.liability || claim?.workersComp || claim?.business)
}

export function isHomeClaim(claim) {
  return Boolean(claim?.home || claim?.property)
}

// Product families (backend ProductFamily) and which family each ProductLine belongs to.
export const PRODUCT_FAMILY = { AUTO: 0, PROPERTY: 1, LIABILITY: 2, WORKERS_COMP: 3 }
export const PRODUCT_FAMILY_LABELS = ['Auto', 'Property', 'Liability', "Workers' Comp"]

// Which family each ProductLine belongs to (backend BusinessNumbers), same order as PRODUCT_LINE_LABELS.
const FAMILY_OF_PRODUCT = [0, 1, 0, 1, 1, 1, 2, 2, 2, 2, 2, 2, 3]
export function familyOf(productLine) {
  return FAMILY_OF_PRODUCT[productLine]
}

export const ELIGIBILITY_OUTCOME = {
  POTENTIALLY_COVERED: 0,
  NEEDS_ADJUSTER_REVIEW: 1,
  INELIGIBLE: 2,
}

export const ELIGIBILITY_OUTCOME_BADGE = ['badge-success', 'badge-warning', 'badge-error']

export const ELIGIBILITY_OUTCOME_LABELS = ['Potentially Applicable', 'Needs Adjuster Review', 'Not Applicable']

export const GENDER_LABELS = ['Male', 'Female', 'Other', 'Prefer not to say']

export const EMPLOYEE_ROLE_LABELS = ['Adjuster', 'Admin']

export const ADJUSTER_LEVEL_LABELS = ['Junior', 'Senior']

export const INFORMATION_REQUEST_STATUS_LABELS = ['Open', 'Provided', 'Withdrawn']

export const INFORMATION_REQUEST_STATUS_BADGE = ['badge-warning', 'badge-success']

export const CLAIM_STATUS = {
  WAITING_FOR_DOCUMENTS: 0,
  NEW: 1,
  UNDER_REVIEW: 2,
  MORE_INFO_REQUIRED: 3,
  APPROVED: 4,
  DENIED: 5,
  SETTLEMENT_IN_PROGRESS: 6,
  CLOSED: 7,
}

// Closed + Denied are both terminal - nothing more happens on either - so both count
// as "Closed" for Active/Closed groupings (Dashboard summary, My Claims tabs).
export const CLOSED_CLAIM_STATUSES = [CLAIM_STATUS.CLOSED, CLAIM_STATUS.DENIED]

// Same order as the backend ActivityAction enum (serialized as its integer value).
export const ACTIVITY_ACTION = {
  CLAIM_SUBMITTED: 0,
  CLAIM_ASSIGNED: 1,
  CLAIM_STATUS_CHANGED: 2,
  COVERAGE_CHECKED: 3,
  DOCUMENT_UPLOADED: 4,
  INFORMATION_REQUESTED: 5,
  INFORMATION_REQUEST_RESOLVED: 6,
  DOCUMENT_REVIEWED: 7,
  AI_ANALYSIS_GENERATED: 8,
  AI_FINDINGS_REVIEWED: 9,
  LOSS_EVALUATION_COMPLETED: 10,
  CLAIM_DECISION_MADE: 11,
  SETTLEMENT_STARTED: 12,
  SETTLEMENT_COMPLETED: 13,
  CLAIM_CLOSED: 14,
  DOCUMENT_VISIBILITY_CHANGED: 15,
  EVALUATION_CREATED: 16,
  EVALUATION_LINE_REVIEWED: 17,
  EVALUATION_OVERRIDE_RECORDED: 18,
  EVALUATION_FINALIZED: 19,
  EVALUATION_MARKED_STALE: 20,
  EVALUATION_REVISED: 21,
  DOCUMENT_TYPE_CHANGED: 22,
  AI_ANALYSIS_FAILED: 23,
  AI_FINDINGS_APPLIED_TO_EVALUATION: 24,
  INFORMATION_REQUEST_WITHDRAWN: 25,
  DOCUMENT_PROMISED: 26,
  PROMISED_DOCUMENT_RECEIVED: 27,
  PROMISED_DOCUMENT_WAIVED: 28,
  DOCUMENT_READ: 29,
  SEVERITY_CHANGED: 30,
  EVIDENCE_EXPLAINED: 31,
  EVIDENCE_EXPLANATION_REMOVED: 32,
  INCIDENT_TYPE_CORRECTED: 33,
  RISK_LEVEL_CHANGED: 34,
  INVESTIGATION_OPENED: 35,
  INVESTIGATION_CLOSED: 36,
  APPROVED_DESPITE_HIGH_RISK: 37,
  APPROVED_AUTOMATICALLY: 38,
  // 39–44: policy, vehicle and staff actions
  SECOND_PAYMENT_RECORDED: 45,
  HELD_BACK_RELEASED: 46,
}

// The claim's risk level (B2b, backend RiskLevel) and how an investigation ended.
export const RISK_LEVEL = {
  LOW: 0,
  MEDIUM: 1,
  HIGH: 2,
}

export const RISK_LEVEL_LABELS = ['Low risk', 'Medium risk', 'High risk']

export const INVESTIGATION_OUTCOME = {
  CLEARED: 0,
  FRAUD_CONFIRMED: 1,
}

// The evidence check (backend EvidenceStatus / EvidenceMark).
export const EVIDENCE_STATUS = {
  CONSISTENT: 0,
  TO_LOOK_AT: 1,
  ALL_EXPLAINED: 2,
  NOT_ENOUGH: 3,
}

// How a finding was closed (backend EvidenceOutcome). The first three are the adjuster's.
export const EVIDENCE_OUTCOME = {
  HONEST_MISTAKE: 0,
  EXPLAINED_BY_CUSTOMER: 1,
  NOT_RESOLVED: 2,
  FIXED_BY_NEW_DOCUMENT: 3,
  CLAIM_CORRECTED: 4,
}

export const EVIDENCE_OUTCOME_LABELS = {
  0: 'Honest mistake',
  1: 'Explained by the customer',
  2: 'Not resolved',
  3: 'Fixed by a new document',
  4: 'Claim corrected',
}

// Risk signals (backend RiskStrength / RiskGroup): High needs a look, Medium is worth knowing, Low is context.
export const RISK_STRENGTH = {
  HIGH: 0,
  MEDIUM: 1,
  LOW: 2,
}

export const RISK_GROUP_LABELS = ['Documents and photos', 'Timing', 'This customer’s history', 'Links to other claims']

export const EVIDENCE_MARK = {
  FITS: 0,
  DOES_NOT_FIT: 1,
  NOT_STATED: 2,
}

// Whether a document uploaded for a claim is the kind it was uploaded as (backend DocumentReadCheck).
export const DOCUMENT_READ_CHECK = {
  CONFIRMED: 0,
  NOT_THIS_KIND: 1,
  NOT_CHECKED: 2,
}

// AI repair estimate analysis: same order as the backend enums.
export const DOCUMENT_ANALYSIS_STATUS = {
  QUEUED: 0,
  PROCESSING: 1,
  COMPLETED: 2,
  REVIEWED: 3,
  FAILED: 4,
}

export const ANALYSIS_REVIEW_OUTCOME = {
  CONFIRMED: 0,
  FLAGGED: 1,
  REJECTED: 2,
}

export const COMPARISON_RESULT = {
  MATCH: 0,
  MISMATCH: 1,
  MISSING: 2,
  CONTEXT: 3,
}

export const COMPARISON_RESULT_LABELS = ['Match', 'Mismatch', 'Missing', 'For context']

// Same order as the backend DocumentReviewStatus enum.
export const DOCUMENT_REVIEW_STATUS = {
  PENDING_REVIEW: 0,
  REVIEWED: 1,
  NEEDS_ATTENTION: 2,
}

export const DOCUMENT_REVIEW_STATUS_LABELS = ['Pending review', 'Reviewed', 'Needs attention']

export const DECISION_TYPE = {
  FULL: 0,
  PARTIAL: 1,
}

export const DECISION_TYPE_LABELS = ['Full Approval', 'Partial Approval']

export function formatCurrency(amount) {
  return `$${Number(amount).toLocaleString('en-US', { minimumFractionDigits: 0, maximumFractionDigits: 2 })}`
}

// A claim's reported loss is unknown while its repair estimate is still to come.
export function formatLoss(amount) {
  return amount == null ? 'Not known yet' : formatCurrency(amount)
}

export const INFORMATION_REQUEST_STATUS = {
  OPEN: 0,
  RESOLVED: 1,
  WITHDRAWN: 2,
}

// Settlement record (record keeping only, no payment): same order as the backend enums.
export const SETTLEMENT_STATUS = { PENDING: 0, SETTLED: 1 }

export const SETTLEMENT_METHOD_LABELS = ['Bank transfer', 'Check', 'Paid to repair shop', 'Other']

// Backend stores requested document types as a comma-separated string, e.g. "0,1,2".
export function parseRequestedDocumentTypes(value) {
  if (!value) {
    return []
  }
  return value.split(',').map(Number)
}

// PolicyCoverage only populates the fields relevant to its CoverageType (see backend
// model comment) — Collision/Comprehensive use limit+deductible, Roadside & Mobility a limit (its benefit cap), the two
// liability types use perPersonLimit/perAccidentLimit instead. This renders whichever
// combination is actually present.
export function formatCoverageAmounts(coverage) {
  const parts = []

  if (coverage.perPersonLimit != null) {
    parts.push(`Per Person: $${coverage.perPersonLimit.toLocaleString()}`)
  }
  if (coverage.perAccidentLimit != null) {
    parts.push(`Per Accident: $${coverage.perAccidentLimit.toLocaleString()}`)
  }
  if (coverage.limit != null) {
    parts.push(`Limit: $${coverage.limit.toLocaleString()}`)
  }
  if (coverage.aggregateLimit != null) {
    parts.push(`Aggregate: $${coverage.aggregateLimit.toLocaleString()}`)
  }
  if (coverage.deductible != null) {
    parts.push(`Deductible: $${coverage.deductible.toLocaleString()}`)
  }

  return parts.join(' · ')
}

// ---------- Evaluation (same order as the backend enums) ----------

export const REPAIR_CATEGORY_LABELS = [
  'Body / Exterior',
  'Glass',
  'Lighting',
  'Paint / Refinish',
  'Calibration / Electronics',
]

export const EVALUATION_STATUS = { DRAFT: 0, FINALIZED: 1, STALE: 2, SUPERSEDED: 3 }
export const EVALUATION_STATUS_LABELS = ['Draft', 'Finalized', 'Out of date', 'Superseded']

export const EVALUATION_LINE_STATUS = { NEEDS_REVIEW: 0, SUPPORTED: 1, REDUCED: 2, UNSUPPORTED: 3 }
export const EVALUATION_LINE_STATUS_LABELS = ['Needs review', 'Supported', 'Reduced', 'Unsupported']

export const BENCHMARK_CHECK = { NO_BENCHMARK: 0, WITHIN: 1, OVER: 2 }

// The two reviews of a claim document (A2b): ClaimSphere's own rules, or what an AI read.
export const DOCUMENT_REVIEW_KIND = {
  CLAIMSPHERE: 0,
  AI: 1,
}

// Stage 6: whether a policy is in force (backend PolicyStatus), why it ended (PolicyEndReason), and whether
// a term is the first one or a renewal (TermType). Same order as the backend.
export const POLICY_STATUS = { ACTIVE: 0, CANCELLED: 1, EXPIRED: 2, NOT_RENEWED: 3 }
export const POLICY_STATUS_LABELS = ['Active', 'Cancelled', 'Expired', 'Not renewed']
export const POLICY_STATUS_BADGE = ['cs-badge-green', 'cs-badge-red', 'cs-badge-grey', 'cs-badge-amber']
export const POLICY_END_REASON_LABELS = ['the customer asked', 'non-payment', 'the insurer decided', 'other reason']
export const TERM_TYPE_LABELS = ['New', 'Renewal']
