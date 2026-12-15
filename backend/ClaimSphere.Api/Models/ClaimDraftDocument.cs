namespace ClaimSphere.Api.Models;

// Mirrors ClaimDocument, but for a file attached before the claim exists — see ClaimDraft.
public class ClaimDraftDocument
{
    public int Id { get; set; }

    public int ClaimDraftId { get; set; }
    public ClaimDraft ClaimDraft { get; set; } = null!;

    public ClaimDocumentType DocumentType { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    // Smart intake: what the AI read from this file (validated JSON), so the claim can be
    // pre-filled. Null until the customer's document is read. Completed or Failed only.
    public DocumentAnalysisStatus? ReadStatus { get; set; }
    public string? ExtractedJson { get; set; }
    public string? ReadProvider { get; set; }
    public string? ReadModel { get; set; }
    public string? ReadPromptVersion { get; set; }
    public string? FileHash { get; set; }
    public DateTime? ReadAt { get; set; }

    // Safe, customer-facing reason when reading failed ("fill this in yourself").
    public string? ReadError { get; set; }
}
