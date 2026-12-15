namespace ClaimSphere.Api.Models;

// One money event on a claim (LOB Phase 3, LOB_EXPANSION_PLAN.md §3.6): a reserve set or changed, a
// payment, or a recovery. Rows are only added, never changed, so the money position on any date can be
// worked out: outstanding = reserve rows − payments; paid = payments − recoveries; incurred = both.
// No navigation from Claim, so the claim's JSON doesn't carry it.
public class ClaimTransaction
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    // For per-coverage detail later; claim-level (null) for now.
    public int? ClaimCoverageId { get; set; }

    public TransactionType TransactionType { get; set; }
    public ReserveBucket ReserveBucket { get; set; }

    // Reserve rows: the change (+ raises, − lowers). Payments and recoveries: the amount (positive).
    public decimal Amount { get; set; }

    // The business date it counts for.
    public DateOnly EffectiveDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Who caused it; null = ClaimSphere on its own (or rebuilt from earlier data).
    public int? CreatedByEmployeeId { get; set; }

    public string Reason { get; set; } = string.Empty;

    // True for rows rebuilt from data that existed before LOB Phase 3.
    public bool IsReconstructed { get; set; }
}
