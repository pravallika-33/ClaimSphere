using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.Intake;

// Loads what IntakeDraftBuilder needs for one draft (the customer's policies, the latest reading
// of each document type, the saved answers) and stores the customer's answers.
public class IntakeDraftService
{
    private const int MaxAnswerLength = 200;
    private const int MaxDescriptionLength = 2000;

    private readonly ApplicationDbContext _context;

    public IntakeDraftService(ApplicationDbContext context)
    {
        _context = context;
    }

    // The draft must already be checked as the caller's own, with Documents loaded.
    public async Task<IntakeDraftDto> BuildAsync(ClaimDraft draft, CancellationToken cancellationToken = default)
    {
        var customer = await _context.Customers.AsNoTracking().FirstAsync(c => c.Id == draft.CustomerId, cancellationToken);
        var policies = await _context.Policies.AsNoTracking()
            .Where(p => p.CustomerId == draft.CustomerId)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.Coverages)
            .ToListAsync(cancellationToken);

        // The latest completed reading of each kind of document.
        DraftDocumentReadingDto? Latest(ClaimDocumentType type) => draft.Documents
            .Where(d => d.DocumentType == type && d.ReadStatus == DocumentAnalysisStatus.Completed)
            .OrderByDescending(d => d.ReadAt)
            .Select(DraftDocumentReader.ToDto)
            .FirstOrDefault();

        var photos = draft.Documents
            .Where(d => d.DocumentType == ClaimDocumentType.DamagePhoto && d.ReadStatus == DocumentAnalysisStatus.Completed)
            .OrderBy(d => d.UploadedAt)
            .Select(d => DraftDocumentReader.ToDto(d).Photo)
            .OfType<PhotoExtraction>()
            .ToList();

        var result = IntakeDraftBuilder.Build(new IntakeSources(
            customer.FirstName, policies,
            Latest(ClaimDocumentType.RepairEstimate)?.Estimate,
            Latest(ClaimDocumentType.PoliceReport)?.PoliceReport,
            ReadAnswers(draft),
            DateOnly.FromDateTime(DateTime.UtcNow),
            photos));

        // A document that couldn't be read still counts as uploaded: the customer answers the
        // questions it would have covered (e.g. while the AI is unavailable).
        var blockers = result.Blockers.ToList();
        if (draft.Documents.Count == 0)
        {
            blockers.Insert(0, "Add at least one document, or fill in the form yourself.");
        }
        else if (draft.Documents.Any(d => DraftDocumentReader.CanRead(d.DocumentType) && d.ReadStatus is null))
        {
            blockers.Insert(0, "Some documents haven't been read yet.");
        }

        // The same early checks as the form (policy, car on the policy, date in the policy period,
        // car covered on that date), as soon as the documents or answers give a policy and date.
        var eligibility = await EligibilityAsync(draft.CustomerId, result.Fields);
        foreach (var failed in eligibility.Where(c => !c.Passed && c.Message is not null))
        {
            blockers.Add(failed.Message!);
        }

        var documents = draft.Documents.OrderBy(d => d.UploadedAt)
            .Select(d => new IntakeDocument(d.Id, d.DocumentType, d.FileName, d.ReadStatus, d.ReadError))
            .ToList();
        return new IntakeDraftDto(draft.Id, result.Fields, documents, result.Coverage, result.QuestionsLeft,
            result.QuestionsLeft == 0 && blockers.Count == 0, blockers.Distinct().ToList(), eligibility);
    }

    private async Task<List<EligibilityCheckItem>> EligibilityAsync(int customerId, List<IntakeField> fields)
    {
        string? Value(string id) => fields.FirstOrDefault(f => f.Id == id)?.Value;
        var checks = new List<EligibilityCheckItem>();
        if (!int.TryParse(Value(IntakeFieldIds.Policy), out var policyId))
        {
            return checks;
        }
        int? vehicleId = int.TryParse(Value(IntakeFieldIds.Vehicle), out var v) ? v : null;
        var service = new ClaimEligibilityService(_context);
        var policy = await service.CheckPolicySelectionAsync(customerId, policyId, vehicleId);
        checks.Add(new EligibilityCheckItem("Policy is yours and active", policy.Eligible, policy.Message));
        if (!policy.Eligible || !DateOnly.TryParseExact(Value(IntakeFieldIds.IncidentDate), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return checks;
        }
        var inPeriod = await service.CheckIncidentDateAsync(policyId, date);
        checks.Add(new EligibilityCheckItem("Incident date is in the policy period", inPeriod.Eligible, inPeriod.Message));
        if (vehicleId is { } car)
        {
            var covered = await service.CheckVehicleCoveredOnAsync(policyId, car, date);
            checks.Add(new EligibilityCheckItem("Car covered on the incident date", covered.Eligible, covered.Message));
        }
        return checks;
    }

    // Merges answers into the draft: unknown field ids are ignored, a blank or null value removes
    // the answer, and values are length-limited. Validation happens in the builder.
    public void SaveAnswers(ClaimDraft draft, IReadOnlyDictionary<string, string?> answers)
    {
        var current = ReadAnswers(draft).ToDictionary(a => a.Key, a => a.Value);
        foreach (var (id, value) in answers)
        {
            if (!IntakeFieldIds.Answerable.Contains(id))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                current.Remove(id);
                continue;
            }

            var max = id == IntakeFieldIds.Description ? MaxDescriptionLength : MaxAnswerLength;
            var trimmed = value.Trim();
            current[id] = trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        draft.IntakeAnswersJson = JsonSerializer.Serialize(current);
        draft.UpdatedAt = DateTime.UtcNow;
    }

    public const string SubmissionNote = "Submitted from documents; the customer confirmed the details are accurate.";

    // The checked details as a claim request for ClaimCreationService, which applies the same rules
    // as every other submission. Only call with a ReadyToSubmit result.
    public static CreateClaimRequest ToCreateRequest(IntakeDraftDto intake)
    {
        string? V(string id) => intake.Fields.FirstOrDefault(f => f.Id == id) is { IsOpen: false } f ? f.Value : null;
        bool Yes(string id) => V(id) == "true";
        var inv = CultureInfo.InvariantCulture;

        var incidentType = Enum.Parse<IncidentType>(V(IntakeFieldIds.IncidentType)!);
        var estimate = intake.Fields.First(f => f.Id == IntakeFieldIds.Estimate);
        decimal? amount = estimate.Status == IntakeFieldStatus.Verified && decimal.TryParse(estimate.Value, NumberStyles.Number, inv, out var total)
            ? total
            : null;
        var police = V(IntakeFieldIds.PoliceReport);
        var policeStatus = intake.Fields.First(f => f.Id == IntakeFieldIds.PoliceReport).Status == IntakeFieldStatus.Verified ? PoliceReportStatus.Available
            : police == IntakeDocumentAnswers.Pending ? PoliceReportStatus.Pending
            : PoliceReportStatus.NotAvailable;

        return new CreateClaimRequest(
            PolicyId: int.Parse(V(IntakeFieldIds.Policy)!, inv),
            IncidentType: incidentType,
            IncidentTypeLabel: IntakeDraftBuilder.IncidentTypeLabels[(int)incidentType],
            IncidentDescription: V(IntakeFieldIds.Description)!,
            IncidentDate: DateOnly.ParseExact(V(IntakeFieldIds.IncidentDate)!, "yyyy-MM-dd", inv),
            IncidentTime: TimeOnly.ParseExact(V(IntakeFieldIds.IncidentTime)!, "HH:mm", inv),
            IncidentLocation: $"{V(IntakeFieldIds.Street)}, {V(IntakeFieldIds.City)}, {V(IntakeFieldIds.State)} {V(IntakeFieldIds.Zip)}",
            EstimatedLossAmount: amount,
            PoliceReportStatus: policeStatus,
            OwnVehicleDamaged: Yes(IntakeFieldIds.OwnVehicleDamaged),
            OtherPropertyDamaged: Yes(IntakeFieldIds.OtherPropertyDamaged),
            OtherPersonInjured: Yes(IntakeFieldIds.OtherPersonInjured),
            NeededTowingOrRental: Yes(IntakeFieldIds.NeededTowingOrRental),
            VehicleId: int.Parse(V(IntakeFieldIds.Vehicle)!, inv),
            RepairEstimatePending: amount is null && V(IntakeFieldIds.Estimate) == IntakeDocumentAnswers.Pending,
            PhotosPending: intake.Fields.First(f => f.Id == IntakeFieldIds.Photos).Status != IntakeFieldStatus.Verified
                && V(IntakeFieldIds.Photos) == IntakeDocumentAnswers.Pending,
            CostRange: amount is null ? V(IntakeFieldIds.CostRange) : null,
            DamagedArea: V(IntakeFieldIds.DamagedArea),
            IntakeJson: JsonSerializer.Serialize(new { intake.Fields, intake.Coverage }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            SubmissionNote: SubmissionNote);
    }

    public static IReadOnlyDictionary<string, string> ReadAnswers(ClaimDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.IntakeAnswersJson))
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(draft.IntakeAnswersJson) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }
}
