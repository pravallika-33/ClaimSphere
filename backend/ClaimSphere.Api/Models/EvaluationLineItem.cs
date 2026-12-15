namespace ClaimSphere.Api.Models;

// One repair item from the repair estimate, reviewed by the adjuster (Evaluation design §13).
// The benchmark and system suggestion are snapshots taken when the line is saved, so a later
// benchmark change never silently rewrites an evaluation's history.
public class EvaluationLineItem
{
    public int Id { get; set; }

    public int ClaimEvaluationId { get; set; }
    public ClaimEvaluation ClaimEvaluation { get; set; } = null!;

    // The repair estimate (or supplement) this line came from, when recorded.
    public int? SourceClaimDocumentId { get; set; }
    public ClaimDocument? SourceClaimDocument { get; set; }

    // The confirmed AI estimate analysis this line was added from, if any. The analysis keeps
    // the AI's original reading; this line holds the adjuster-confirmed values.
    public int? SourceDocumentAnalysisId { get; set; }
    public DocumentAnalysis? SourceDocumentAnalysis { get; set; }

    public string Description { get; set; } = string.Empty;

    // Null = an unusual item that fits none of the five categories, so there is no
    // benchmark and supporting any amount on it is an override that needs a reason.
    public RepairCategory? RepairCategory { get; set; }

    public decimal EstimatedAmount { get; set; }
    public decimal? BenchmarkAmount { get; set; }

    // min(EstimatedAmount, BenchmarkAmount); null when there is no benchmark.
    public decimal? SystemSuggestedAmount { get; set; }

    public EvaluationLineStatus Status { get; set; } = EvaluationLineStatus.NeedsReview;

    // Null while the line is Needs Review; 0 when Unsupported.
    public decimal? SupportedAmount { get; set; }

    // Why the line has its status — required for Reduced and Unsupported. Adjuster-only.
    public string? Reason { get; set; }

    // Server-derived: the supported amount differs from the system suggestion (or there is no
    // suggestion). A Supported override needs OverrideReason; a Reduced line explains itself
    // through Reason.
    public bool IsOverride { get; set; }
    public string? OverrideReason { get; set; }

    // Home items (LOB Phase 4c). EstimatedAmount / SupportedAmount are the replacement cost. The kind of
    // item gives its typical lifespan (snapshotted); wear = age ÷ lifespan, at most 80%, unless the
    // adjuster sets another % with a reason. Loss of Use expenses have none of these, only a date.
    public int? ItemLifespanId { get; set; }
    public ItemLifespan? ItemLifespan { get; set; }
    public decimal? AgeYears { get; set; }
    public int? LifespanYears { get; set; }
    public decimal? WearPercent { get; set; }
    public string? WearOverrideReason { get; set; }
    public decimal? Depreciation { get; set; }
    public decimal? ActualCashValue { get; set; }
    public DateOnly? ExpenseDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
