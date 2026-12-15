namespace ClaimSphere.Api.Models;

// One AI reading of a repair estimate (AI Repair Estimate design §6). The AI only extracts and
// classifies; ClaimSphere compares the identifiers itself, and the adjuster confirms, flags or
// rejects the result. Kept as history: re-analysis adds a row, never overwrites one.
public class DocumentAnalysis
{
    public int Id { get; set; }

    public int ClaimDocumentId { get; set; }
    public ClaimDocument ClaimDocument { get; set; } = null!;

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    public string AnalysisType { get; set; } = "RepairEstimateV1";
    public DocumentAnalysisStatus Status { get; set; } = DocumentAnalysisStatus.Processing;

    // What the AI read (validated) and ClaimSphere's own comparison with its records.
    public string? ExtractedJson { get; set; }
    public string? ComparisonJson { get; set; }

    // Traceability: which AI, which prompt and which exact file produced this result.
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string PromptVersion { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;

    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public int? RequestedByEmployeeId { get; set; }
    public Employee? RequestedByEmployee { get; set; }
    public DateTime? CompletedAt { get; set; }

    public AnalysisReviewOutcome? ReviewOutcome { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public int? ReviewedByEmployeeId { get; set; }
    public Employee? ReviewedByEmployee { get; set; }

    // Set once the confirmed lines were added to the evaluation, so they are never added twice.
    public DateTime? AppliedToEvaluationAt { get; set; }

    // Safe, adjuster-facing reason when the analysis failed.
    public string? ErrorMessage { get; set; }
}
