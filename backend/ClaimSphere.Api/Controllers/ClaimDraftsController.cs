using System.Text.Json;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Security;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// A wizard-in-progress claim, resumable from any device. See Models/ClaimDraft.cs for why
// this is a separate table rather than a partially-filled Claim. One active draft per
// customer at a time — every action here is scoped to the caller's own CustomerId.
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Customer")]
public class ClaimDraftsController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _fileStorage;
    private readonly ClaimCreationService _claimCreationService;
    private readonly DraftDocumentReader _reader;
    private readonly IntakeDraftService _intake;

    private readonly RiskLevelService? _riskLevel;
    private readonly AutoApprovalService? _autoApproval;

    public ClaimDraftsController(ApplicationDbContext context, IFileStorage fileStorage, ClaimCreationService claimCreationService,
        DraftDocumentReader reader, IntakeDraftService intake, RiskLevelService? riskLevel = null, AutoApprovalService? autoApproval = null)
    {
        _autoApproval = autoApproval;
        _intake = intake;
        _riskLevel = riskLevel;
        _context = context;
        _fileStorage = fileStorage;
        _claimCreationService = claimCreationService;
        _reader = reader;
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var customerId = User.GetCustomerId()!.Value;
        var draft = await _context.ClaimDrafts
            .AsNoTracking()
            .Include(d => d.Documents)
            .FirstOrDefaultAsync(d => d.CustomerId == customerId);

        return draft is null ? NotFound() : Ok(ToDto(draft));
    }

    [HttpPost]
    public async Task<IActionResult> Create(SaveClaimDraftRequest request)
    {
        var customerId = User.GetCustomerId()!.Value;

        // One active draft per customer: if one already exists, this call just updates and
        // returns it rather than creating a second (guards against a duplicate call, e.g.
        // a double-fire on the frontend).
        var existing = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.CustomerId == customerId);
        if (existing is not null)
        {
            ApplyRequest(existing, request);
            try
            {
                await _context.SaveChangesAsync();
                return Ok(ToDto(existing));
            }
            catch (DbUpdateConcurrencyException)
            {
                // The draft was deleted (e.g. the customer chose "Start Over") between loading
                // it and saving it. Nothing to update any more — fall through and create a fresh one.
                _context.ChangeTracker.Clear();
            }
        }

        var draft = new ClaimDraft { CustomerId = customerId };
        ApplyRequest(draft, request);

        _context.ClaimDrafts.Add(draft);
        await _context.SaveChangesAsync();

        return Created($"api/claimdrafts/{draft.Id}", ToDto(draft));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, SaveClaimDraftRequest request)
    {
        var draft = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        ApplyRequest(draft, request);
        await _context.SaveChangesAsync();

        return Ok(ToDto(draft));
    }

    [HttpPost("{id}/documents")]
    [EnableRateLimiting(SecuritySetup.UploadPolicy)]
    public async Task<IActionResult> UploadDocument(int id, [FromForm] UploadClaimDraftDocumentRequest request)
    {
        var draft = await _context.ClaimDrafts.FindAsync(id);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        var fileError = await DocumentFileValidator.ValidateAsync(request.File);
        if (fileError is not null)
        {
            return BadRequest(fileError);
        }

        var storagePath = $"{DraftFolder(draft.Id)}/{Guid.NewGuid()}{Path.GetExtension(request.File.FileName)}";
        await using (var upload = request.File.OpenReadStream())
        {
            await _fileStorage.SaveAsync(upload, storagePath);
        }

        var document = new ClaimDraftDocument
        {
            ClaimDraftId = draft.Id,
            DocumentType = request.DocumentType,
            FileName = request.File.FileName,
            StoragePath = storagePath
        };

        _context.ClaimDraftDocuments.Add(document);
        draft.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Created($"api/claimdrafts/{draft.Id}/documents/{document.Id}", ToDocumentDto(document));
    }

    // Smart intake: the AI reads one uploaded estimate or police report so the claim can be
    // pre-filled. The customer checks every value; nothing is decided from the reading.
    [HttpPost("{id}/documents/{documentId}/read")]
    public async Task<IActionResult> ReadDocument(int id, int documentId, CancellationToken cancellationToken)
    {
        var customerId = User.GetCustomerId()!.Value;
        var document = await _context.ClaimDraftDocuments
            .Include(d => d.ClaimDraft)
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ClaimDraftId == id, cancellationToken);
        if (document is null)
        {
            return NotFound();
        }

        if (document.ClaimDraft.CustomerId != customerId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        var result = await _reader.ReadAsync(document, customerId, cancellationToken);
        return result.Outcome switch
        {
            DraftReadOutcome.Ok => Ok(result.Reading),
            DraftReadOutcome.TooMany => StatusCode(StatusCodes.Status429TooManyRequests, result.Error),
            _ => BadRequest(result.Error),
        };
    }

    // Smart intake: the claim details built from the draft's documents and the customer's
    // answers, each with its source and status (verified / missing / documents disagree).
    [HttpGet("{id}/intake")]
    public async Task<IActionResult> GetIntake(int id, CancellationToken cancellationToken)
    {
        var draft = await _context.ClaimDrafts.AsNoTracking().Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        return Ok(await _intake.BuildAsync(draft, cancellationToken));
    }

    // Saves answers (merged; a null value removes one) and returns the rebuilt details.
    [HttpPut("{id}/intake")]
    public async Task<IActionResult> SaveIntakeAnswers(int id, SaveIntakeAnswersRequest request, CancellationToken cancellationToken)
    {
        var draft = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        _intake.SaveAnswers(draft, request.Answers ?? new Dictionary<string, string?>());
        await _context.SaveChangesAsync(cancellationToken);
        return Ok(await _intake.BuildAsync(draft, cancellationToken));
    }

    [HttpDelete("{id}/documents/{documentId}")]
    public async Task<IActionResult> DeleteDocument(int id, int documentId)
    {
        var draft = await _context.ClaimDrafts.FindAsync(id);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        var document = await _context.ClaimDraftDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.ClaimDraftId == id);
        if (document is null)
        {
            return NotFound();
        }

        await _fileStorage.DeleteAsync(document.StoragePath);
        _context.ClaimDraftDocuments.Remove(document);
        await _context.SaveChangesAsync();

        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var draft = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        await _fileStorage.DeleteFolderAsync(DraftFolder(draft.Id));

        _context.ClaimDrafts.Remove(draft); // cascades to ClaimDraftDocuments rows
        await _context.SaveChangesAsync();

        return NoContent();
    }

    [HttpPost("{id}/finalize")]
    public async Task<IActionResult> Finalize(int id)
    {
        var customerId = User.GetCustomerId()!.Value;
        var draft = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != customerId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        if (draft.PolicyId is null || draft.IncidentType is null || string.IsNullOrWhiteSpace(draft.IncidentDescription)
            || draft.IncidentDate is null || draft.IncidentTime is null || draft.EstimatedLossAmount is null
            || draft.PoliceReportStatus is null || string.IsNullOrWhiteSpace(draft.Street) || string.IsNullOrWhiteSpace(draft.City)
            || string.IsNullOrWhiteSpace(draft.State) || string.IsNullOrWhiteSpace(draft.Zip))
        {
            return BadRequest("This claim is not ready to submit yet — some required fields are missing.");
        }

        var request = new CreateClaimRequest(
            PolicyId: draft.PolicyId.Value,
            IncidentType: draft.IncidentType.Value,
            IncidentTypeLabel: draft.IncidentTypeLabel ?? string.Empty,
            IncidentDescription: draft.IncidentDescription,
            IncidentDate: draft.IncidentDate.Value,
            IncidentTime: draft.IncidentTime.Value,
            IncidentLocation: $"{draft.Street}, {draft.City}, {draft.State} {draft.Zip}",
            EstimatedLossAmount: draft.EstimatedLossAmount.Value,
            PoliceReportStatus: draft.PoliceReportStatus.Value,
            OwnVehicleDamaged: draft.OwnVehicleDamaged,
            OtherPropertyDamaged: draft.OtherPropertyDamaged,
            OtherPersonInjured: draft.OtherPersonInjured,
            NeededTowingOrRental: draft.NeededTowingOrRental,
            VehicleId: draft.VehicleId);
        if (HomeAnswers(draft) is { } home)
        {
            request = request with
            {
                HouseDamaged = home.HouseDamaged, OtherStructuresDamaged = home.OtherStructuresDamaged,
                BelongingsDamaged = home.BelongingsDamaged, StayedElsewhere = home.StayedElsewhere,
                StayedElsewhereSince = home.StayedElsewhereSince, SafeToLiveIn = home.SafeToLiveIn,
                FireDepartmentCalled = home.FireDepartmentCalled, FireReportNumber = home.FireReportNumber,
                FireReportPending = home.FireDepartmentCalled && home.FireReportPending,
            };
        }

        var result = await _claimCreationService.CreateClaimAsync(request, customerId);
        if (!result.Success)
        {
            return BadRequest(result.ErrorMessage);
        }

        await MoveDocumentsAndDeleteDraftAsync(draft, result.Claim!);
        await AfterSubmitAsync(result.Claim!.Id);
        return Created($"api/claims/{result.Claim!.Id}", await CustomerClaimDtoLoader.LoadAsync(_context, result.Claim.Id));
    }

    // Smart intake: submits the claim built from the draft's documents and answers. The customer
    // must confirm the details are accurate, and there must be nothing left to answer.
    [HttpPost("{id}/intake/submit")]
    public async Task<IActionResult> SubmitIntake(int id, SubmitIntakeRequest request, CancellationToken cancellationToken)
    {
        var customerId = User.GetCustomerId()!.Value;
        var draft = await _context.ClaimDrafts.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (draft is null)
        {
            return NotFound();
        }

        if (draft.CustomerId != customerId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this draft.");
        }

        if (!request.Confirmed)
        {
            return BadRequest("Please confirm the details are accurate before submitting.");
        }

        var intake = await _intake.BuildAsync(draft, cancellationToken);
        if (!intake.ReadyToSubmit)
        {
            return BadRequest(intake.Blockers.FirstOrDefault()
                ?? $"{intake.QuestionsLeft} detail{(intake.QuestionsLeft == 1 ? "" : "s")} still need{(intake.QuestionsLeft == 1 ? "s" : "")} an answer.");
        }

        var result = await _claimCreationService.CreateClaimAsync(IntakeDraftService.ToCreateRequest(intake), customerId);
        if (!result.Success)
        {
            return BadRequest(result.ErrorMessage);
        }

        await MoveDocumentsAndDeleteDraftAsync(draft, result.Claim!);
        await AfterSubmitAsync(result.Claim!.Id);
        return Created($"api/claims/{result.Claim!.Id}", await CustomerClaimDtoLoader.LoadAsync(_context, result.Claim.Id));
    }

    // Each draft document becomes a real ClaimDocument: the same physical file, re-pointed at
    // the new claim's storage location and DB row. Then the draft is removed.
    private async Task MoveDocumentsAndDeleteDraftAsync(ClaimDraft draft, Claim claim)
    {
        // For the documents' first reviews (what was read while drafting, compared with the claim).
        await _context.Entry(claim).Reference(c => c.Customer).LoadAsync();
        if (claim.Auto is not null) await _context.Entry(claim.Auto).Reference(a => a.Vehicle).LoadAsync();
        await _context.Entry(claim).Reference(c => c.Policy).LoadAsync();

        foreach (var draftDocument in draft.Documents)
        {
            if (!await _fileStorage.ExistsAsync(draftDocument.StoragePath))
            {
                continue;
            }

            var claimStoragePath = $"uploads/{claim.Id}/{Path.GetFileName(draftDocument.StoragePath)}";
            await _fileStorage.MoveAsync(draftDocument.StoragePath, claimStoragePath);

            var document = new ClaimDocument
            {
                ClaimId = claim.Id,
                DocumentType = draftDocument.DocumentType,
                FileName = draftDocument.FileName,
                StoragePath = claimStoragePath,
                IsVisibleToCustomer = true, // uploaded by the customer while drafting
                // What was read while drafting (smart intake), so the adjuster sees how it was read.
                ReadStatus = draftDocument.ReadStatus,
                ReadCheck = draftDocument.ReadStatus switch
                {
                    DocumentAnalysisStatus.Completed => DocumentReadCheck.Confirmed,
                    DocumentAnalysisStatus.Failed => DocumentReadCheck.NotChecked,
                    _ => null,
                },
                ExtractedJson = draftDocument.ExtractedJson,
                ReadProvider = draftDocument.ReadProvider,
                ReadModel = draftDocument.ReadModel,
                ReadPromptVersion = draftDocument.ReadPromptVersion,
                FileHash = draftDocument.FileHash,
                ReadAt = draftDocument.ReadAt,
                ReadError = draftDocument.ReadError,
            };
            _context.ClaimDocuments.Add(document);
            DocumentReviewService.RecordFromReading(_context, document, claim);
        }

        await _fileStorage.DeleteFolderAsync(DraftFolder(draft.Id));

        _context.ClaimDrafts.Remove(draft);
        await _context.SaveChangesAsync();
    }

    private static void ApplyRequest(ClaimDraft draft, SaveClaimDraftRequest request)
    {
        draft.PolicyId = request.PolicyId;
        draft.VehicleId = request.VehicleId;
        draft.IncidentType = request.IncidentType;
        draft.IncidentTypeLabel = request.IncidentTypeLabel;
        draft.IncidentDescription = request.IncidentDescription;
        draft.IncidentDate = request.IncidentDate;
        draft.IncidentTime = request.IncidentTime;
        draft.Street = request.Street;
        draft.City = request.City;
        draft.State = request.State;
        draft.Zip = request.Zip;
        draft.OwnVehicleDamaged = request.OwnVehicleDamaged;
        draft.OtherPropertyDamaged = request.OtherPropertyDamaged;
        draft.OtherPersonInjured = request.OtherPersonInjured;
        draft.NeededTowingOrRental = request.NeededTowingOrRental;
        draft.EstimatedLossAmount = request.EstimatedLossAmount;
        draft.PoliceReportStatus = request.PoliceReportStatus;
        draft.CurrentStep = request.CurrentStep;
        draft.HomeAnswersJson = request.Home is null ? null : JsonSerializer.Serialize(request.Home, HomeJson);
        draft.UpdatedAt = DateTime.UtcNow;
    }

    private static string DraftFolder(int draftId) => $"uploads/drafts/{draftId}";

    private static ClaimDraftDto ToDto(ClaimDraft draft) => new(
        draft.Id,
        draft.PolicyId,
        draft.IncidentType,
        draft.IncidentTypeLabel,
        draft.IncidentDescription,
        draft.IncidentDate,
        draft.IncidentTime,
        draft.Street,
        draft.City,
        draft.State,
        draft.Zip,
        draft.OwnVehicleDamaged,
        draft.OtherPropertyDamaged,
        draft.OtherPersonInjured,
        draft.NeededTowingOrRental,
        draft.EstimatedLossAmount,
        draft.PoliceReportStatus,
        draft.CurrentStep,
        draft.UpdatedAt,
        draft.Documents.Select(ToDocumentDto).ToList(),
        draft.VehicleId,
        draft.IntakeAnswersJson is not null,
        HomeAnswers(draft));

    private static readonly JsonSerializerOptions HomeJson = new(JsonSerializerDefaults.Web);

    private static HomeDraftAnswers? HomeAnswers(ClaimDraft draft) =>
        draft.HomeAnswersJson is null ? null : JsonSerializer.Deserialize<HomeDraftAnswers>(draft.HomeAnswersJson, HomeJson);

    private static ClaimDraftDocumentDto ToDocumentDto(ClaimDraftDocument document) => new(
        document.Id,
        document.DocumentType,
        document.FileName,
        document.ReadStatus);

    // After either kind of submit: the risk level, then the automatic approval check (B3), then
    // an adjuster if it wasn't approved automatically (C3). None of them ever fails the submit.
    private async Task AfterSubmitAsync(int claimId)
    {
        var riskLevel = _riskLevel ?? HttpContext?.RequestServices?.GetService<RiskLevelService>();
        var autoApproval = _autoApproval ?? HttpContext?.RequestServices?.GetService<AutoApprovalService>();
        // Risk and automatic approval are car-only for now; every claim still gets an adjuster below.
        var isCar = await CarOnlyFeatures.IsCarClaimAsync(_context, claimId);
        if (isCar && riskLevel is not null)
        {
            try
            {
                await riskLevel.UpdateAsync(claimId);
            }
            catch (Exception ex)
            {
                Log(ex, "Risk level after submit failed for claim {ClaimId}", claimId);
            }
        }
        if (isCar && autoApproval is not null)
        {
            try
            {
                await autoApproval.TryApproveAsync(claimId);
            }
            catch (Exception ex)
            {
                Log(ex, "Automatic approval check after submit failed for claim {ClaimId}", claimId);
            }
        }
        // Not approved automatically: now it gets an adjuster (C3).
        var assignment = HttpContext?.RequestServices?.GetService<AssignmentService>();
        var activityLogger = HttpContext?.RequestServices?.GetService<IActivityLogger>();
        if (assignment is not null && activityLogger is not null)
        {
            try
            {
                await assignment.AssignNewClaimAsync(claimId, activityLogger);
            }
            catch (Exception ex)
            {
                Log(ex, "Assignment after submit failed for claim {ClaimId}", claimId);
            }
        }
    }

    private void Log(Exception ex, string message, int claimId) =>
        HttpContext?.RequestServices?.GetService<ILogger<ClaimDraftsController>>()?.LogError(ex, message, claimId);
}

public record SaveClaimDraftRequest(
    int? PolicyId,
    IncidentType? IncidentType,
    string? IncidentTypeLabel,
    string? IncidentDescription,
    DateOnly? IncidentDate,
    TimeOnly? IncidentTime,
    string? Street,
    string? City,
    string? State,
    string? Zip,
    bool OwnVehicleDamaged,
    bool OtherPropertyDamaged,
    bool OtherPersonInjured,
    bool NeededTowingOrRental,
    decimal? EstimatedLossAmount,
    PoliceReportStatus? PoliceReportStatus,
    int CurrentStep,
    int? VehicleId = null,
    HomeDraftAnswers? Home = null);

// A home claim's answers on the form (LOB Phase 4b).
public record HomeDraftAnswers(bool HouseDamaged, bool OtherStructuresDamaged, bool BelongingsDamaged, bool StayedElsewhere,
    DateOnly? StayedElsewhereSince, bool? SafeToLiveIn, bool FireDepartmentCalled, string? FireReportNumber, bool FireReportPending);

public record UploadClaimDraftDocumentRequest(ClaimDocumentType DocumentType, IFormFile File);

public record SubmitIntakeRequest(bool Confirmed);

public record ClaimDraftDto(
    int Id,
    int? PolicyId,
    IncidentType? IncidentType,
    string? IncidentTypeLabel,
    string? IncidentDescription,
    DateOnly? IncidentDate,
    TimeOnly? IncidentTime,
    string? Street,
    string? City,
    string? State,
    string? Zip,
    bool OwnVehicleDamaged,
    bool OtherPropertyDamaged,
    bool OtherPersonInjured,
    bool NeededTowingOrRental,
    decimal? EstimatedLossAmount,
    PoliceReportStatus? PoliceReportStatus,
    int CurrentStep,
    DateTime UpdatedAt,
    List<ClaimDraftDocumentDto> Documents,
    int? VehicleId,
    // Started from documents (smart intake) rather than the step-by-step form.
    bool IsIntake = false,
    HomeDraftAnswers? Home = null);

public record ClaimDraftDocumentDto(int Id, ClaimDocumentType DocumentType, string FileName, DocumentAnalysisStatus? ReadStatus = null);
