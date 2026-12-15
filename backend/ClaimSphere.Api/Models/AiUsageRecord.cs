namespace ClaimSphere.Api.Models;

// One AI call made on a customer's behalf (reading their uploaded documents), kept so the daily
// limit holds even when the document or draft it was for is deleted.
public class AiUsageRecord
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    public string Task { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
