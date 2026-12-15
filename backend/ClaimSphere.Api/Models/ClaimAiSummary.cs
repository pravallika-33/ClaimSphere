namespace ClaimSphere.Api.Models;

// One AI-generated claim summary for the adjuster (never shown to customers). Kept as history;
// the latest row is shown, and it is "out of date" once the claim facts it was made from change
// (InputHash no longer matches).
public class ClaimAiSummary
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    // SHA-256 of the prompt version plus the claim facts sent to the AI.
    public string InputHash { get; set; } = string.Empty;

    // The summary: one short plain-English paragraph.
    public string SummaryText { get; set; } = string.Empty;

    // Which AI produced it, so a result is never shown without its source.
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string PromptVersion { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int? CreatedByEmployeeId { get; set; }
    public Employee? CreatedByEmployee { get; set; }
}
