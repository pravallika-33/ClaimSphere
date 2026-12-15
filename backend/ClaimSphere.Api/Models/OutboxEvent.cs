namespace ClaimSphere.Api.Models;

// Stage 10: one live event waiting to go to Fabric (table OutboxEvents). It is written in the same save as the change
// it describes, so an event never exists for a change that didn't save, and none is lost if sending fails.
public class OutboxEvent
{
    public long Id { get; set; }

    public string EventType { get; set; } = string.Empty;

    // The event as JSON: numbers, product, state, status, amounts and dates. Never names or contact details.
    public string Content { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    // Null until it has been sent; sent rows are removed after a few days.
    public DateTime? SentAt { get; set; }

    public int Attempts { get; set; }
}
