namespace ClaimSphere.Api.Models;

public class Policy
{
    public int Id { get; set; }
    public string PolicyNumber { get; set; } = string.Empty;
    // The number this policy had before Phase 1 renumbering (e.g. POL-1005), kept so documents,
    // emails and links that still show it lead to this policy. Null for policies issued since.
    public string? LegacyPolicyNumber { get; set; }

    // The product this policy is (Personal Auto, Homeowners, …); every policy before LOB Phase 0 is Auto.
    public ProductLine ProductLine { get; set; } = ProductLine.Auto;

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    // Legacy single-value fields, superseded by per-coverage-type PolicyCoverage
    // records below. Kept populated (not removed) since the current V1 Policy pages
    // still read them; remove once the redesigned Policy pages no longer do.
    public decimal CoverageLimit { get; set; }
    public decimal Deductible { get; set; }
    // True while the policy is in force (Status Active); kept in step by PolicyStatusRules for older code.
    public bool IsActive { get; set; } = true;

    // Stage 6: the US state the policy is written in (2 letters; a home's own state), whether it's in force,
    // and for a cancelled or non-renewed policy, when and why. A cancelled policy covers nothing from
    // CancelledOn (12:01 AM) on.
    public string State { get; set; } = string.Empty;
    public PolicyStatus Status { get; set; } = PolicyStatus.Active;
    public DateOnly? CancelledOn { get; set; }
    public PolicyEndReason? EndReason { get; set; }

    // Stage 8: set on rows made by the data generator (tools/ClaimSphere.DataGen), the run that made them; null for
    // everything made in the app. `datagen remove` deletes a run's rows and nothing else.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? GenerationRunId { get; set; }

    // A policy may insure one or more vehicles (see PolicyVehicle).
    public DateOnly EffectiveDate { get; set; }
    public DateOnly ExpirationDate { get; set; }

    // Each period of the policy (Phase 1): Term 1 as issued, then one per renewal.
    public ICollection<PolicyTerm> Terms { get; set; } = new List<PolicyTerm>();
    public ICollection<PolicyVehicle> PolicyVehicles { get; set; } = new List<PolicyVehicle>();
    // The insured home of a Homeowners policy (LOB Phase 4a); null for other products.
    public InsuredProperty? InsuredProperty { get; set; }
    // The business insured by a commercial policy (stage 5); the customer is its contact person.
    public InsuredBusiness? InsuredBusiness { get; set; }

    // The current term's premium, filled in for the customer's policy list (not stored).
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal? CurrentPremium { get; set; }
    // Whether the customer can still report a claim on it (PolicyStatusRules.CanReport), filled in for their list.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool CanReportClaims { get; set; }
    public ICollection<PolicyCoverage> Coverages { get; set; } = new List<PolicyCoverage>();
    public ICollection<Claim> Claims { get; set; } = new List<Claim>();
}
