namespace ClaimSphere.Api.Services;

// Backend-owned evaluation settings (appsettings "Evaluation" section).
public class EvaluationOptions
{
    public const string SectionName = "Evaluation";

    // Supported repair loss at or above this share of the vehicle value flags
    // "Potential Total Loss — Additional Evaluation Required" and blocks finalization
    // (Evaluation design §15; threshold approved by the user).
    public decimal TotalLossThresholdPercent { get; set; } = 75m;
}
