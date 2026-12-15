namespace ClaimSphere.Api.Models;

// A wizard-in-progress, deliberately kept as its own table rather than a partially-filled
// Claim: Claim has many required, non-nullable fields that AssignmentService, every
// claim-listing endpoint, and the customer/adjuster UIs all assume are always populated.
// Keeping drafts fully separate means none of that code needs to defend against a
// half-finished claim, and a draft can never accidentally show up in an adjuster's queue.
public class ClaimDraft
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    public int? PolicyId { get; set; }
    public int? VehicleId { get; set; }

    public IncidentType? IncidentType { get; set; }
    public string? IncidentTypeLabel { get; set; }
    public string? IncidentDescription { get; set; }
    public DateOnly? IncidentDate { get; set; }
    public TimeOnly? IncidentTime { get; set; }

    public string? Street { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Zip { get; set; }

    public bool OwnVehicleDamaged { get; set; }
    public bool OtherPropertyDamaged { get; set; }
    public bool OtherPersonInjured { get; set; }
    public bool NeededTowingOrRental { get; set; }

    public decimal? EstimatedLossAmount { get; set; }
    public PoliceReportStatus? PoliceReportStatus { get; set; }

    public int CurrentStep { get; set; } = 1;

    // Smart intake: the customer's answers to the questions their documents didn't cover,
    // keyed by field id (see Services/Intake). Null for a draft filled in with the plain form.
    public string? IntakeAnswersJson { get; set; }

    // A home claim's answers (LOB Phase 4b: what was damaged, fire department, …) as HomeDraftAnswers JSON.
    public string? HomeAnswersJson { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ClaimDraftDocument> Documents { get; set; } = new List<ClaimDraftDocument>();
}
