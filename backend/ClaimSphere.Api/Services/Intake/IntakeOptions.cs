namespace ClaimSphere.Api.Services.Intake;

// "Intake" section of appsettings.
public class IntakeOptions
{
    public const string SectionName = "Intake";

    // Days a customer has to send a document they promised (police report, estimate) before it
    // shows as overdue to the adjuster.
    public int DocumentDueDays { get; set; } = 14;
}
