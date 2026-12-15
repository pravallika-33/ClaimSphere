namespace ClaimSphere.Api.Models;

// A message in the customer's ClaimSphere inbox: an update on their account, policy, car or claim.
// The same message is also emailed. What it says is stored as JSON (see MessageContent) so the
// app and the email show the same words.
public class CustomerMessage
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    public MessageKind Kind { get; set; }
    public int? ClaimId { get; set; }

    public string ContentJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}
