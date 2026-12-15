namespace ClaimSphere.Api.Models;

// Stage 8: one run of the data generator (tools/ClaimSphere.DataGen). The customers, policies, claims and employees it
// made carry its Id in GenerationRunId, so the run can be removed again in one step.
public class DataGenerationRun
{
    public int Id { get; set; }

    // The starting number of the random choices: the same seed and size give the same data.
    public int Seed { get; set; }
    public int Customers { get; set; }

    // The day the history runs up to ("today" for the generated data).
    public DateOnly UpToDate { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
}
