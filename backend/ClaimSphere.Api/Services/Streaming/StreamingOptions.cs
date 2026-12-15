namespace ClaimSphere.Api.Services.Streaming;

// Stage 10 settings (section "Streaming"). Off by default: no events are written or sent, and the app doesn't touch the
// OutboxEvents table. ConnectionString is the Eventstream custom endpoint's; it lives in user-secrets, never in a file here.
public class StreamingOptions
{
    public bool Enabled { get; set; }
    public string ConnectionString { get; set; } = string.Empty;
    public int SendEverySeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 100;
    public int KeepSentDays { get; set; } = 7;
}
