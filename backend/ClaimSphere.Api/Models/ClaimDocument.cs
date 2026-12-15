namespace ClaimSphere.Api.Models;

public class ClaimDocument
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public ClaimDocumentType DocumentType { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    // Set when this document was uploaded to fulfill a specific InformationRequest;
    // null means it was uploaded voluntarily by the customer.
    public int? InformationRequestId { get; set; }
    public InformationRequest? InformationRequest { get; set; }

    // Null = uploaded by the customer; otherwise the adjuster who attached it.
    public int? UploadedByEmployeeId { get; set; }
    public Employee? UploadedByEmployee { get; set; }

    // Defaults to hidden so a code path that forgets to set it never exposes a file. Customer
    // uploads set it true (a customer always sees their own); adjusters choose per upload.
    public bool IsVisibleToCustomer { get; set; }

    // Internal review state; never returned to customers.
    public DocumentReviewStatus ReviewStatus { get; set; } = DocumentReviewStatus.PendingReview;
    public string? ReviewNote { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public int? ReviewedByEmployeeId { get; set; }
    // Reviewed by ClaimSphere: both readings agreed and nothing pointed at it (B1c).
    public bool ReviewedAutomatically { get; set; }
    public Employee? ReviewedByEmployee { get; set; }

    // What was read from the file (layout rules or AI), copied from the draft for documents
    // that came with a smart-intake claim, or read on upload for later documents.
    public DocumentAnalysisStatus? ReadStatus { get; set; }
    public DocumentReadCheck? ReadCheck { get; set; }
    public string? ExtractedJson { get; set; }
    public string? ReadProvider { get; set; }
    public string? ReadModel { get; set; }
    public string? ReadPromptVersion { get; set; }
    public string? FileHash { get; set; }
    // A photo's look (64-bit dHash, hex): stays the same when the photo is resized, recompressed or
    // cropped a little, so a reused photo is found even when the file differs.
    public string? PerceptualHash { get; set; }
    public DateTime? ReadAt { get; set; }
    public string? ReadError { get; set; }

    // A document uploaded after the claim was submitted, compared with what the claim says
    // (ComparisonRow list). Information for the adjuster; nothing on the claim is changed.
    public string? ComparisonJson { get; set; }
}
