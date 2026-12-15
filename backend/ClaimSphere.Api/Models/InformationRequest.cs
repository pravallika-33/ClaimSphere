namespace ClaimSphere.Api.Models;

public class InformationRequest
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public int RequestedByEmployeeId { get; set; }
    public Employee RequestedByEmployee { get; set; } = null!;

    public string Message { get; set; } = string.Empty;

    // Comma-separated ClaimDocumentType values (e.g. "0,1,2"). Null/empty means no specific
    // type was requested. Stored as a simple delimited string rather than a join table or a
    // second flags enum, since there are only 4 document types and no per-type metadata is needed.
    public string? RequestedDocumentTypes { get; set; }

    public InformationRequestStatus Status { get; set; } = InformationRequestStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }

    // Set when the assigned adjuster withdraws an open request (Status = Withdrawn).
    public DateTime? WithdrawnAt { get; set; }
    public int? WithdrawnByEmployeeId { get; set; }
    public Employee? WithdrawnByEmployee { get; set; }
    public string? WithdrawalReason { get; set; }

    // Asked about a finding of the evidence check (its FindingKey); the answer shows under it.
    public string? EvidenceFindingKey { get; set; }
}
