namespace ClaimSphere.Api.Models;

// One version of the repair-loss evaluation for one evaluable ClaimCoverage (Collision or
// Comprehensive). Versions are never deleted: a revision creates Version + 1 and the older
// row becomes Superseded, so history stays traceable (Evaluation design §19).
public class ClaimEvaluation
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public int ClaimCoverageId { get; set; }
    public ClaimCoverage ClaimCoverage { get; set; } = null!;

    public int Version { get; set; } = 1;
    public EvaluationStatus Status { get; set; } = EvaluationStatus.Draft;

    // Server-computed from the line items and the real PolicyCoverage on every change —
    // never accepted from the client.
    public decimal EstimateTotal { get; set; }
    public decimal SupportedLossAmount { get; set; }
    public decimal? AfterDeductible { get; set; }
    public bool? LimitApplied { get; set; }
    public decimal? PayableAmount { get; set; }

    // Supported loss has reached the configured share of the vehicle value; blocks normal
    // finalization (Evaluation design §15).
    public bool IsPotentialTotalLoss { get; set; }

    // Home evaluations (LOB Phase 4c): SupportedLossAmount is the replacement cost; PayableAmount is what
    // is paid now (worth today − this coverage's share of the claim's one deductible, within the limit);
    // HeldBackAmount is the wear paid after the repair. Empty on car evaluations.
    public decimal? DepreciationTotal { get; set; }
    public decimal? ActualCashValueTotal { get; set; }
    public decimal? DeductibleApplied { get; set; }
    public decimal? HeldBackAmount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int CreatedByEmployeeId { get; set; }
    public Employee CreatedByEmployee { get; set; } = null!;

    public DateTime? FinalizedAt { get; set; }
    public int? FinalizedByEmployeeId { get; set; }
    public Employee? FinalizedByEmployee { get; set; }

    // Set when the adjuster marks a finalized evaluation out of date after new evidence.
    public DateTime? StaleAt { get; set; }
    public string? StaleReason { get; set; }

    public ICollection<EvaluationLineItem> LineItems { get; set; } = new List<EvaluationLineItem>();
}
