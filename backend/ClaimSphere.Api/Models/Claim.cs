using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace ClaimSphere.Api.Models;

public class Claim
{
    public int Id { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    // The number this claim had before Phase 1 renumbering (e.g. CLM-1009), kept so documents and
    // messages that still show it lead to this claim. Null for claims submitted since.
    public string? LegacyClaimNumber { get; set; }

    public int PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;
    // The term of that policy that covered the incident date (Phase 1); always one of the policy's own.
    public int PolicyTermId { get; set; }
    public PolicyTerm PolicyTerm { get; set; } = null!;

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    // Who is claiming (LOB Phase 2): the policyholder (every claim today) or a third party, who is then
    // named in ThirdPartyClaimant. The customer above is always the policyholder.
    public ClaimantType ClaimantType { get; set; } = ClaimantType.Insured;
    public int? ThirdPartyClaimantId { get; set; }
    public ThirdPartyClaimant? ThirdPartyClaimant { get; set; }

    // The Auto family's own details: the car and the incident facts about it (LOB Phase 1). Set on
    // every Auto claim; other families will have their own details instead.
    [JsonIgnore]
    public AutoClaimDetails? Auto { get; set; }

    // The same fields as before LOB Phase 1, for the JSON the screens read (claim.vehicle,
    // claim.ownVehicleDamaged, …). Read-only and not stored; named differently in C# so code
    // can't use them in a database query by mistake.
    // The Property family's own details: the home and what was damaged (LOB Phase 4b). Set on every
    // home claim; null for other families. Part of the claim's JSON for the screens.
    public PropertyClaimDetails? Property { get; set; }

    // Stage 5: Liability and Workers' Comp claims' own facts (claims from the data generator).
    public LiabilityClaimDetails? Liability { get; set; }
    public WorkersCompClaimDetails? WorkersComp { get; set; }

    [NotMapped, JsonPropertyName("vehicleId")] public int? VehicleIdForDisplay => Auto?.VehicleId;
    [NotMapped, JsonPropertyName("vehicle")] public Vehicle? VehicleForDisplay => Auto?.Vehicle;
    [NotMapped, JsonPropertyName("ownVehicleDamaged")] public bool OwnVehicleDamagedForDisplay => Auto?.OwnVehicleDamaged ?? false;
    [NotMapped, JsonPropertyName("otherPropertyDamaged")] public bool OtherPropertyDamagedForDisplay => Auto?.OtherPropertyDamaged ?? false;
    [NotMapped, JsonPropertyName("otherPersonInjured")] public bool OtherPersonInjuredForDisplay => Auto?.OtherPersonInjured ?? false;
    [NotMapped, JsonPropertyName("neededTowingOrRental")] public bool NeededTowingOrRentalForDisplay => Auto?.NeededTowingOrRental ?? false;
    [NotMapped, JsonPropertyName("damagedArea")] public string? DamagedAreaForDisplay => Auto?.DamagedArea;

    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;

    public int? AssignedEmployeeId { get; set; }
    public Employee? AssignedEmployee { get; set; }

    // Structured category, source of truth for coverage-mapping/eligibility rules
    // (ClaimEligibilityService.IncidentCoverageMap) — enforced server-side at creation.
    public IncidentType IncidentType { get; set; }

    // Customer-facing short label (e.g. "Multi-Vehicle Collision"), free text for display
    // only — not used for any business rule.
    public string IncidentTypeLabel { get; set; } = string.Empty;
    public string IncidentDescription { get; set; } = string.Empty;
    public DateOnly IncidentDate { get; set; }
    public TimeOnly IncidentTime { get; set; }
    public string IncidentLocation { get; set; } = string.Empty;

    // Null while the repair estimate is still to come (smart intake); the estimate's total replaces it.
    public decimal? EstimatedLossAmount { get; set; }

    // The cost the customer reported when filing, never overwritten (LOB Phase 3). Null when they
    // didn't know it yet ("not known yet").
    public decimal? ReportedLossAmount { get; set; }

    // True when the amount above came from a repair estimate read after submitting (it was
    // "not known yet" until then).
    public bool LossFromEstimate { get; set; }
    public PoliceReportStatus PoliceReportStatus { get; set; }

    public ClaimStatus Status { get; set; } = ClaimStatus.WaitingForDocuments;
    public ClaimSeverity Severity { get; set; }

    // Adjuster-provided explanation captured on Approve/Deny — required for Deny,
    // optional for Approve. Surfaced to the customer on the claim detail page.
    public string? DecisionReason { get; set; }

    // Adjuster review gates: verification must complete before evaluation, and evaluation
    // before a decision can be submitted.
    public DateTime? VerificationCompletedAt { get; set; }
    public DateTime? EvaluationCompletedAt { get; set; }

    // Set on approval only (see DecisionType).
    public DecisionType? DecisionType { get; set; }

    // Server-computed sum of ClaimCoverage.PayableAmount — never accepted from the client.
    public decimal? PayableAmount { get; set; }

    // Home claims (LOB Phase 4c): the wear held back until the repair, paid on proof. PayableAmount is
    // what is paid now. Empty on car claims.
    public decimal? HeldBackAmount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }

    public ICollection<ClaimDocument> Documents { get; set; } = new List<ClaimDocument>();
    public ICollection<ClaimNote> Notes { get; set; } = new List<ClaimNote>();
    public ICollection<InformationRequest> InformationRequests { get; set; } = new List<InformationRequest>();
    public ICollection<ClaimCoverage> ClaimCoverages { get; set; } = new List<ClaimCoverage>();
    public ICollection<ClaimPendingDocument> PendingDocuments { get; set; } = new List<ClaimPendingDocument>();

    // Smart intake: a snapshot of every detail with its source and status (verified, answered,
    // documents disagreed), for the adjuster. (The damaged area is in Auto.)
    public string? IntakeJson { get; set; }

    // The weather recorded where and when it happened (evidence check), cached with the place
    // and date it was looked up for.
    public string? WeatherJson { get; set; }

    // The risk level (B2b), kept up to date when documents or findings change, with its points
    // and reasons (RiskReason list) for the Claims list and the header.
    public RiskLevel RiskLevel { get; set; }
    public int RiskScore { get; set; }
    public string? RiskReasonsJson { get; set; }
    public DateTime? RiskUpdatedAt { get; set; }

    // True while an investigation is open (ClaimInvestigations keeps the history).
    public bool UnderInvestigation { get; set; }

    // Automatic approval (B3): the checks from the last time ClaimSphere looked (AutoCheck list),
    // and when it approved the claim on its own, if it did.
    public string? AutoApprovalChecksJson { get; set; }
    public DateTime? AutoApprovalCheckedAt { get; set; }
    public DateTime? AutoApprovedAt { get; set; }

    // Stage 6: when the claim was first approved or denied (by an adjuster or automatically), set on save from
    // its status history. For loss runs and Fabric ("time to decide"); not part of the API.
    [JsonIgnore]
    public DateTime? DecidedAt { get; set; }

    // Stage 8: set on rows made by the data generator (tools/ClaimSphere.DataGen), the run that made them; null for
    // everything made in the app. `datagen remove` deletes a run's rows and nothing else.
    [JsonIgnore]
    public int? GenerationRunId { get; set; }
    public ICollection<ClaimInvestigation> Investigations { get; set; } = new List<ClaimInvestigation>();
}
