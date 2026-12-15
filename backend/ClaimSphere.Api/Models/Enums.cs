namespace ClaimSphere.Api.Models;

public enum EmployeeRole
{
    Adjuster,
    Admin
}

public enum AdjusterLevel
{
    Junior,
    Senior
}

// The insurance product a policy belongs to (LOB_EXPANSION_PLAN.md §1). Decides its family, its number
// prefix (Services/Numbering.cs) and, through CoverageDefinitions, which coverages it carries. A product
// with no coverage definitions yet can't be issued. Values are stored as numbers: append, never insert.
public enum ProductLine
{
    Auto,                    // Personal Auto
    Homeowners,
    CommercialAuto,
    DwellingFire,
    Renters,                 // HO-4
    Condo,                   // HO-6
    GeneralLiability,
    ProfessionalLiability,   // E&O
    Cyber,
    EmploymentPractices,     // EPLI
    DirectorsAndOfficers,
    MedicalMalpractice,
    WorkersComp
}

// A row in a claim's money record (ClaimTransactions, LOB Phase 3). Reserve rows raise or lower what
// is set aside; a payment reduces it; a recovery is money coming back (e.g. salvage).
public enum TransactionType
{
    ReserveSet,
    ReserveChange,
    Payment,
    Recovery
}

// Which pot a money row belongs to; each family uses its own (Auto: Loss).
public enum ReserveBucket
{
    Loss,
    ALAE,                       // defence and adjusting costs (Liability)
    Medical,                    // Workers' Comp
    Indemnity,                  // Workers' Comp wage benefits
    ACV,                        // Property: actual cash value paid now
    RecoverableDepreciation     // Property: held back until the repair is done
}

// Who is claiming (LOB_EXPANSION_PLAN.md §3.3): the policyholder (Auto, Property) or a third party
// who isn't the policyholder (Liability, from Phase 7; see ThirdPartyClaimant).
public enum ClaimantType
{
    Insured,
    ThirdParty
}

// Products in one family share one way of handling a claim (LOB_EXPANSION_PLAN.md §3.4).
public enum ProductFamily
{
    Auto,
    Property,
    Liability,
    WorkersComp
}

public enum ClaimStatus
{
    WaitingForDocuments,
    New,
    UnderReview,
    MoreInfoRequired,
    Approved,
    Denied,
    SettlementInProgress,
    Closed
}

public enum ClaimSeverity
{
    Low,
    Medium,
    High
}

public enum PoliceReportStatus
{
    Available,
    Pending,
    NotAvailable
}

public enum ClaimDocumentType
{
    PoliceReport,
    DamagePhoto,
    RepairEstimate,
    Other,
    FireReport,          // Homeowners (LOB Phase 4b): the fire department's report
    RepairInvoice        // Homeowners (LOB Phase 4c): the final repair invoice / receipts that release the held-back amount
}

// Set only on Approved claims. Denial stays the Denied ClaimStatus, so the workflow
// state machine is unchanged; Full vs Partial is derived by the backend from evaluation.
public enum DecisionType
{
    Full,
    Partial
}

// Adjuster review state of one claim document — separate from ClaimStatus, which tracks
// the claim's workflow, not each piece of evidence.
public enum DocumentReviewStatus
{
    PendingReview,
    Reviewed,
    NeedsAttention
}

// Lifecycle of one ClaimEvaluation version. Only a Finalized, current version can support
// a Decision (Evaluation design §20).
public enum EvaluationStatus
{
    Draft,
    Finalized,
    Stale,
    Superseded
}

// Adjuster determination for one repair line (Evaluation design §11). NeedsReview is the
// default and blocks finalization.
public enum EvaluationLineStatus
{
    NeedsReview,
    Supported,
    Reduced,
    Unsupported
}

public enum InformationRequestStatus
{
    Open,
    Resolved,
    // The adjuster took the request back (no longer needed, or created by mistake). Not the
    // same as the customer providing it; like Resolved, it no longer blocks verification.
    Withdrawn
}

// Record keeping only — no payment is made by ClaimSphere (03 Remaining Work §4).
public enum SettlementStatus
{
    Pending,
    Settled
}

public enum SettlementMethod
{
    BankTransfer,
    Check,
    PaidToRepairShop,
    Other
}

public enum CoverageType
{
    Collision,
    Comprehensive,
    PropertyDamageLiability,
    BodilyInjuryLiability,
    // Replaces the former separate Rental Reimbursement and Towing/Roadside coverages:
    // one combined benefit cap (Policy/Vehicle rules §6).
    RoadsideMobility,

    // Homeowners (LOB Phase 4a), coverages A–F. Values are stored as numbers: append, never insert.
    Dwelling,            // A: the house itself; carries the policy's one deductible
    OtherStructures,     // B: garage, fence, shed
    PersonalProperty,    // C: belongings
    LossOfUse,           // D: living elsewhere while the home is repaired
    PersonalLiability,   // E: others' injury or property (claims from Phase 7)
    MedicalPayments,     // F: guests' small medical bills (claims from Phase 7)

    // Stage 5 (light LOB expansion): the other products' coverages. Limit = each occurrence / claim /
    // accident, Deductible = deductible or retention, AggregateLimit = aggregate.
    HiredAndNonOwnedAuto,            // Commercial Auto
    FairRentalValue,                 // Dwelling Fire: rent lost while the home can't be rented
    LossAssessment,                  // Condo: the owner's share of an association assessment
    BodilyInjuryAndPropertyDamage,   // General Liability, Coverage A
    PersonalAndAdvertisingInjury,    // General Liability, Coverage B
    PremisesMedicalPayments,         // General Liability, Coverage C
    DamageToRentedPremises,          // General Liability
    ProfessionalLiability,           // Professional Liability (E&O)
    BreachResponse,                  // Cyber (first party)
    CyberBusinessInterruption,       // Cyber (first party)
    NetworkSecurityAndPrivacyLiability, // Cyber (third party)
    EmploymentPracticesLiability,    // EPLI
    DirectorsAndOfficersSideA,       // D&O: directors and officers not indemnified
    DirectorsAndOfficersSideB,       // D&O: the company's indemnification
    DirectorsAndOfficersSideC,       // D&O: the company itself (entity cover)
    MedicalProfessionalLiability,    // Medical Malpractice
    WorkersCompensation,             // Workers' Compensation (statutory, no limit)
    EmployersLiability               // Workers' Comp: each accident, disease policy limit, disease each employee
}

// The home on a Homeowners policy (LOB Phase 4a).
public enum ConstructionType
{
    Frame,
    Masonry,
    Steel,
    Other
}

public enum RoofMaterial
{
    AsphaltShingle,
    Metal,
    Tile,
    Slate,
    WoodShake,
    Other
}

// Who lives in the insured home. Homeowners needs the owner living there; a home rented to tenants
// belongs on Dwelling Fire; an empty home has limited fire and vandalism cover.
public enum Occupancy
{
    OwnerOccupied,
    Rented,
    Vacant
}

// How a coverage pays for damaged things: the cost of replacing them new (replacement cost, the
// depreciation paid once they're replaced), or their worn value only (actual cash value).
public enum SettlementBasis
{
    ReplacementCost,
    ActualCashValue
}

public enum VehicleClass
{
    Standard,
    Luxury,
    EV
}

public enum RepairCategory
{
    BodyExterior,
    Glass,
    Lighting,
    PaintRefinish,
    CalibrationElectronics
}

// Customer-facing incident categories offered in the Report-a-Claim wizard
// (ClaimSphere_Auto_Policy_Coverage_Rules.pdf §5 / PubliclandingPage_CustomerPage.md
// Step 2). Distinct from CoverageType: several incident types map to the same coverage.
public enum IncidentType
{
    CollisionWithVehicleOrObject,
    Theft,
    WeatherOrNaturalEvent,
    Vandalism,
    DamageToAnothersProperty,
    AnotherPersonInjured,
    OtherOrNotSure,
    Fire,                // Homeowners (LOB Phase 4b): fire or smoke damage to the home
    // Stage 5: causes of Liability and Workers' Comp claims (claims from the data generator).
    PremisesInjury,
    ProductDefect,
    ProfessionalError,
    DataBreach,
    EmploymentAction,
    ManagementDecision,
    MedicalTreatment,
    WorkplaceInjury,
    OccupationalIllness
}

// What a Liability claim alleges (stage 5).
public enum LiabilityAllegation
{
    BodilyInjury,
    PropertyDamage,
    ProfessionalError,
    DataBreach,
    WrongfulTermination,
    DiscriminationOrHarassment,
    ManagementDecision,
    MedicalTreatment,
    AdvertisingInjury,
    Other
}

// The injury on a Workers' Comp claim (stage 5).
public enum WorkInjuryType
{
    StrainOrSprain,
    Fracture,
    Cut,
    Burn,
    Bruise,
    RepetitiveMotion,
    Illness,
    Other
}

// What the customer reports happened (Policy/Vehicle rules §9) — recorded independently
// of which coverages the policy includes, so a real fact never disappears just because
// its coverage is absent.
public enum IncidentFact
{
    OwnVehicleDamaged,
    OtherPropertyDamaged,
    OtherPersonInjured,
    NeededTowingOrRental,
    // Homeowners (LOB Phase 4b): what was damaged at the home.
    HouseDamaged,            // → Dwelling (A)
    OtherStructuresDamaged,  // → Other Structures (B)
    BelongingsDamaged,       // → Personal Property (C)
    StayedElsewhere          // → Loss of Use (D)
}

public enum EligibilityCheckOutcome
{
    PotentiallyCovered,
    NeedsAdjusterReview,
    Ineligible
}

public enum Gender
{
    Male,
    Female,
    Other,
    PreferNotToSay
}

public enum ActivityAction
{
    ClaimSubmitted,
    ClaimAssigned,
    ClaimStatusChanged,
    CoverageChecked,
    DocumentUploaded,
    InformationRequested,
    InformationRequestResolved,
    DocumentReviewed,
    AiAnalysisGenerated,
    AiFindingsReviewed,
    LossEvaluationCompleted,
    ClaimDecisionMade,
    SettlementStarted,
    SettlementCompleted,
    ClaimClosed,
    // Appended (not inserted) so existing stored integer values keep their meaning.
    DocumentVisibilityChanged,
    EvaluationCreated,
    EvaluationLineReviewed,
    EvaluationOverrideRecorded,
    EvaluationFinalized,
    EvaluationMarkedStale,
    EvaluationRevised,
    DocumentTypeChanged,
    AiAnalysisFailed,
    AiFindingsAppliedToEvaluation,
    InformationRequestWithdrawn,
    DocumentPromised,
    PromisedDocumentReceived,
    PromisedDocumentWaived,
    DocumentRead,
    SeverityChanged,
    EvidenceExplained,
    EvidenceExplanationRemoved,
    IncidentTypeCorrected,
    RiskLevelChanged,
    InvestigationOpened,
    InvestigationClosed,
    ApprovedDespiteHighRisk,
    ApprovedAutomatically,
    PolicyLinked,
    VehicleAdded,
    VehicleRemoved,
    VehicleRequestDecided,
    PolicyIssued,
    SpecialtiesChanged,      // LOB Phase 4b: which kinds of claim an adjuster handles
    SecondPaymentRecorded,   // LOB Phase 4c: the held-back amount paid after the repair
    HeldBackReleased         // LOB Phase 4c: closed without the held-back amount (no proof of repair)
}

public enum VehicleRequestKind
{
    Add,
    Remove,
}

public enum VehicleRequestStatus
{
    Applied,       // every check passed: done by ClaimSphere
    NeedsReview,   // a senior adjuster decides
    Approved,      // the adjuster approved it: done
    Declined,
}

// How likely fraud looks, from the risk signals and the evidence check (B2b). Explainable,
// never a decision.
public enum RiskLevel
{
    Low,
    Medium,
    High,
}

public enum InvestigationOutcome
{
    Cleared,          // nothing fraudulent found; review continues
    FraudConfirmed,   // goes to a denial
}

// How a finding of the evidence check was closed. The first three are the adjuster's; the last
// two happen on their own.
public enum EvidenceOutcome
{
    HonestMistake,          // typo, wrong box ticked, phone clock off
    ExplainedByCustomer,    // a believable answer or a fixed document
    NotResolved,            // the explanation doesn't hold up: a risk signal later
    FixedByNewDocument,     // the documents no longer disagree
    ClaimCorrected,         // the adjuster corrected the claim (e.g. the incident type)
}

// Whether a document uploaded for a claim is the kind it was uploaded as.
public enum DocumentReadCheck
{
    Confirmed,      // read, and it is that kind of document
    NotThisKind,    // read, but it isn't (e.g. an insurance card uploaded as a police report)
    NotChecked      // couldn't be read automatically (AI unavailable, scanned page, no AI set up)
}

// Lifecycle of one AI document analysis. V1 runs inside the request, so Queued is reserved
// for a later background queue.
public enum DocumentAnalysisStatus
{
    Queued,
    Processing,
    Completed,
    Reviewed,
    Failed
}

// The adjuster's verdict on an analysis (Verification tab).
public enum AnalysisReviewOutcome
{
    Confirmed,
    Flagged,
    Rejected
}

// ClaimSphere's own comparison of a value on the document with its records.
public enum ComparisonResult
{
    Match,
    Mismatch,
    Missing,
    Context
}

// The two reviews of a claim document (A2b): ClaimSphere's own rules (layout rules, a photo's
// camera data) or what an AI read from the file.
public enum DocumentReviewKind
{
    ClaimSphere,
    Ai
}

public enum MessageKind
{
    Account,
    Policy,
    Vehicle,
    Claim
}

// Whether a policy is in force (stage 6). Expired: its last term ended without a renewal (set by
// PolicyStatusRules). Not renewed: the customer or the insurer decided not to renew. Cancelled: ended
// before its term was over, on Policy.CancelledOn.
public enum PolicyStatus
{
    Active,
    Cancelled,
    Expired,
    NotRenewed
}

// Why a policy was cancelled or not renewed (stage 6).
public enum PolicyEndReason
{
    CustomerRequest,
    NonPayment,
    InsurerDecision,
    Other
}

// A policy's first term is New business; every later term is a Renewal (stage 6). Loss runs report them apart.
public enum TermType
{
    New,
    Renewal
}
