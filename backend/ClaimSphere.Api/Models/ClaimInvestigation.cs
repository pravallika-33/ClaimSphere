namespace ClaimSphere.Api.Models;

// A claim referred for investigation (B2b): a serious suspicion (staged accident, fake shop,
// copied estimate). While one is open, approval and automatic approval are blocked; denial stays
// possible. Internal only; the customer isn't told. Kept as history: a claim can be referred again.
public class ClaimInvestigation
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public string Reason { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public int OpenedByEmployeeId { get; set; }
    public Employee OpenedByEmployee { get; set; } = null!;

    public DateTime? ClosedAt { get; set; }
    public InvestigationOutcome? Outcome { get; set; }
    public string? Findings { get; set; }
    public int? ClosedByEmployeeId { get; set; }
    public Employee? ClosedByEmployee { get; set; }

    public bool IsOpen => ClosedAt is null;
}
