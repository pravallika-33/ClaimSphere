namespace ClaimSphere.Api.Models;

// A finding of a claim's evidence check, kept once it was raised (B1). It stays on record when
// it closes, whether the adjuster resolved it, a new document fixed it or the claim was
// corrected: the history is what later risk checks learn from. Internal; never shown to the
// customer. Minor findings (likely typos) aren't kept.
public class ClaimEvidenceFinding
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public string FindingKey { get; set; } = string.Empty;   // e.g. "area", "photo:12"
    public string Title { get; set; } = string.Empty;        // what it said when last seen
    public bool MoneyAtStake { get; set; }
    public DateTime RaisedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedAt { get; set; }
    public EvidenceOutcome? Outcome { get; set; }
    public string? Note { get; set; }
    public int? ClosedByEmployeeId { get; set; }             // null when closed automatically
    public Employee? ClosedByEmployee { get; set; }

    public bool IsOpen => ClosedAt is null;
}

// The adjuster corrected the kind of incident the customer reported (B1). Kept with what the
// change meant for money, so a pattern of versions that would have paid more can be seen later.
public class ClaimIncidentTypeCorrection
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public IncidentType FromType { get; set; }
    public IncidentType ToType { get; set; }
    public string FromCoverage { get; set; } = string.Empty;  // e.g. "Comprehensive (not on this policy)"
    public string ToCoverage { get; set; } = string.Empty;
    // What the customer's version would have paid minus the corrected one (estimate-based);
    // positive when the customer's version paid more. Null when the cost isn't known.
    public decimal? CustomerVersionPaysMore { get; set; }
    public string Reason { get; set; } = string.Empty;

    public int CorrectedByEmployeeId { get; set; }
    public Employee CorrectedByEmployee { get; set; } = null!;
    public DateTime CorrectedAt { get; set; } = DateTime.UtcNow;
}
