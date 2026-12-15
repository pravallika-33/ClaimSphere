namespace ClaimSphere.Api.Models;

// A document the customer said they would send later (police report, repair estimate). The claim
// is assigned straight away; approval waits until it arrives or the adjuster waives it with a
// reason. Promised, due and received dates are kept: a promised document that arrives late, never
// arrives, or says something different is a useful signal for later fraud checks.
public class ClaimPendingDocument
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public ClaimDocumentType DocumentType { get; set; }

    public DateTime PromisedAt { get; set; } = DateTime.UtcNow;
    public DateTime DueAt { get; set; }

    public DateTime? ReceivedAt { get; set; }
    public int? ReceivedDocumentId { get; set; }
    public ClaimDocument? ReceivedDocument { get; set; }

    // The latest upload of this type that didn't look like this kind of document (kept as
    // "Other"); the promise stays open.
    public int? RejectedDocumentId { get; set; }
    public ClaimDocument? RejectedDocument { get; set; }

    // Internal: the adjuster decided to go ahead without it. Never shown to the customer.
    public DateTime? WaivedAt { get; set; }
    public string? WaivedReason { get; set; }
    public int? WaivedByEmployeeId { get; set; }
    public Employee? WaivedByEmployee { get; set; }

    public bool IsOutstanding => ReceivedAt is null && WaivedAt is null;
    public bool IsOverdue => IsOutstanding && DueAt < DateTime.UtcNow;
}
