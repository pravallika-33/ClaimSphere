namespace ClaimSphere.Api.Models;

// The record of how an approved claim was settled (03 Remaining Work §4). Record keeping
// only — ClaimSphere makes no payment. One per claim, created Pending when settlement starts
// and Settled once the adjuster records the amount. Deliberately has no navigation from
// Claim, so the customer's claim JSON can never carry the internal note.
public class ClaimSettlement
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    // The financial basis: the claim's server-computed payable at the time settlement started,
    // and the finalized evaluation versions it came from (comma-separated ClaimEvaluation ids).
    public decimal ApprovedAmount { get; set; }
    public DecisionType? DecisionType { get; set; }
    public string? BasisEvaluationIds { get; set; }

    public SettlementStatus Status { get; set; } = SettlementStatus.Pending;

    // Never more than ApprovedAmount; less requires InternalNote.
    public decimal? SettlementAmount { get; set; }
    public SettlementMethod? Method { get; set; }
    public string? Reference { get; set; }

    // Adjuster-only context; never shown to the customer.
    public string? InternalNote { get; set; }

    // Home claims (LOB Phase 4c): the amount held back until the repair, and how it ended: paid after
    // the final invoice (invoice and receipt totals, the second payment) or released without proof.
    public decimal? HeldBackAmount { get; set; }
    public decimal? InvoiceTotal { get; set; }
    public decimal? ReceiptsTotal { get; set; }
    public decimal? SecondPaymentAmount { get; set; }
    public SettlementMethod? SecondPaymentMethod { get; set; }
    public string? SecondPaymentReference { get; set; }
    public string? SecondPaymentNote { get; set; }   // internal
    public DateTime? SecondPaidAt { get; set; }
    public int? SecondPaidByEmployeeId { get; set; }
    public DateTime? HeldBackReleasedAt { get; set; }
    public string? HeldBackReleaseReason { get; set; }   // internal

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public int StartedByEmployeeId { get; set; }
    public Employee StartedByEmployee { get; set; } = null!;

    public DateTime? RecordedAt { get; set; }
    public int? RecordedByEmployeeId { get; set; }
    public Employee? RecordedByEmployee { get; set; }
}
