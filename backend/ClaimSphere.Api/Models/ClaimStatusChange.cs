namespace ClaimSphere.Api.Models;

// One status change of a claim (LOB Phase 3, table ClaimStatusHistory), so its status on any past date
// is known. Written automatically whenever a claim is saved with a new status (ApplicationDbContext);
// who did it stays in the activity log. No navigation from Claim, so the claim's JSON doesn't carry it.
public class ClaimStatusChange
{
    public int Id { get; set; }

    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;

    // Null for the claim's first status.
    public ClaimStatus? FromStatus { get; set; }
    public ClaimStatus ToStatus { get; set; }
    public DateTime ChangedAt { get; set; }

    // True for rows rebuilt from data that existed before LOB Phase 3 (dates are the best known).
    public bool IsReconstructed { get; set; }
}
