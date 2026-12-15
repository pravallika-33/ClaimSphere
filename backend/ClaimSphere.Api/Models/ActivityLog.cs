namespace ClaimSphere.Api.Models;

// Actor fields are snapshotted at write time, not FK-joined at read time — an audit
// row must read correctly even if the actor's name/role changes later.
public class ActivityLog
{
    public int Id { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public int ActorUserId { get; set; }
    public string ActorRole { get; set; } = string.Empty;
    public string ActorDisplayName { get; set; } = string.Empty;

    public ActivityAction Action { get; set; }

    // Denormalized on every row, even when EntityType isn't Claim itself, so "get this
    // claim's timeline" is a single indexed WHERE rather than a join per entity type.
    public int? ClaimId { get; set; }
    public string? EntityType { get; set; }
    public int? EntityId { get; set; }

    public string? PreviousState { get; set; }
    public string? NewState { get; set; }
    public string? Reason { get; set; }
}
