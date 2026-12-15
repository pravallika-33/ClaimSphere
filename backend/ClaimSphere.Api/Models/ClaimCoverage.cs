namespace ClaimSphere.Api.Models;

// Join row: which PolicyCoverage(s) a Claim was submitted against. A claim may
// reference several coverages on its policy (e.g. Collision + Rental Reimbursement).
public class ClaimCoverage
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public int PolicyCoverageId { get; set; }
    public PolicyCoverage PolicyCoverage { get; set; } = null!;

    // Adjuster evaluation, per claimed coverage. Supported < verified requires a
    // ReductionReason (customer-visible: it explains a reduced payment).
    public decimal? VerifiedEstimateAmount { get; set; }
    public decimal? SupportedLossAmount { get; set; }
    public string? ReductionReason { get; set; }

    // Server-computed from the PolicyCoverage deductible/limit — never accepted from the client.
    public decimal? PayableAmount { get; set; }
}
