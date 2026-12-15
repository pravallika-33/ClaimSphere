namespace ClaimSphere.Api.Models;

// A Workers' Comp claim's own facts (stage 5): the injured employee and the injury. Money goes in the
// Medical and Indemnity (wage benefits) pots.
public class WorkersCompClaimDetails
{
    public string InjuredEmployeeName { get; set; } = string.Empty;
    public string? JobTitle { get; set; }
    public WorkInjuryType Injury { get; set; }
    public string? BodyPart { get; set; }
    public bool LostTime { get; set; }   // false = medical only
    public int? LostTimeDays { get; set; }
    public DateOnly? BackToWorkOn { get; set; }
}
