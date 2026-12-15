namespace ClaimSphere.Api.Models;

public class Employee
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    public EmployeeRole Role { get; set; }
    public AdjusterLevel? AdjusterLevel { get; set; }

    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;

    public int DailyCapacity { get; set; }
    public bool IsActive { get; set; } = true;

    // "ClaimSphere (automatic)": the actor of automatic approvals (B3). Never signs in, never
    // gets claims assigned, never listed as staff.
    public bool IsSystem { get; set; }

    // Stage 8: set on rows made by the data generator (tools/ClaimSphere.DataGen), the run that made them; null for
    // everything made in the app. `datagen remove` deletes a run's rows and nothing else.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? GenerationRunId { get; set; }

    public ICollection<Claim> AssignedClaims { get; set; } = new List<Claim>();

    // The kinds of claim this adjuster handles (LOB Phase 4b).
    [System.Text.Json.Serialization.JsonIgnore]
    public ICollection<EmployeeSpecialty> Specialties { get; set; } = new List<EmployeeSpecialty>();
}
