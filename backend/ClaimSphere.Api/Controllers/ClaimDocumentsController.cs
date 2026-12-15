using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ClaimDocumentsController : ControllerBase
{
    // Adjusters may attach evidence while the claim is still open for review.
    private static readonly ClaimStatus[] AdjusterUploadStatuses =
    {
        ClaimStatus.New,
        ClaimStatus.UnderReview,
        ClaimStatus.MoreInfoRequired
    };

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _fileStorage;
    private readonly AssignmentService _assignmentService;
    private readonly IActivityLogger _activityLogger;
    private readonly ClaimDocumentService _documentService;
    private readonly LateDocumentService _lateDocuments;
    private readonly RiskLevelService? _riskLevel;
    private readonly AutoApprovalService? _autoApproval;

    public ClaimDocumentsController(
        ApplicationDbContext context,
        IFileStorage fileStorage,
        AssignmentService assignmentService,
        IActivityLogger activityLogger,
        ClaimDocumentService documentService,
        LateDocumentService lateDocuments,
        RiskLevelService? riskLevel = null,
        AutoApprovalService? autoApproval = null)
    {
        _autoApproval = autoApproval;
        _lateDocuments = lateDocuments;
        _riskLevel = riskLevel;
        _context = context;
        _fileStorage = fileStorage;
        _assignmentService = assignmentService;
        _activityLogger = activityLogger;
        _documentService = documentService;
    }

    // Customers get only documents visible to them, without review state; adjusters (their
    // assigned claims) and admins get the full internal view. Optional claimId narrows the list.
    [HttpGet]
    public async Task<IActionResult> GetClaimDocuments([FromQuery] int? claimId)
    {
        var query = _context.ClaimDocuments.AsNoTracking().AsQueryable();
        if (claimId is not null)
        {
            query = query.Where(d => d.ClaimId == claimId);
        }

        if (User.IsCustomer())
        {
            var customerDocuments = await query
                .Where(d => d.Claim.CustomerId == User.GetCustomerId() && d.IsVisibleToCustomer)
                .ToListAsync();
            return Ok(customerDocuments.Select(ClaimDocumentService.ToCustomerDto));
        }

        if (User.IsAdjuster())
        {
            query = query.Where(d => d.Claim.AssignedEmployeeId == User.GetEmployeeId());
        }
        else if (!User.IsAdmin())
        {
            return Ok(Array.Empty<ClaimDocumentDto>());
        }

        var documents = await query
            .Include(d => d.UploadedByEmployee)
            .Include(d => d.ReviewedByEmployee)
            .ToListAsync();
        return Ok(documents.Select(ClaimDocumentService.ToDto));
    }

    [HttpPost]
    [EnableRateLimiting(SecuritySetup.UploadPolicy)]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> UploadDocument([FromForm] UploadClaimDocumentRequest request)
    {
        if (User.GetCustomerId() is null)
        {
            return BadRequest("Only the owning customer can upload documents.");
        }

        var claim = await _context.Claims.FindAsync(request.ClaimId);
        if (claim is null)
        {
            return NotFound($"Claim {request.ClaimId} does not exist.");
        }

        if (claim.CustomerId != User.GetCustomerId()!.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        // Checked before the file is stored, so a rejected request leaves no orphaned file.
        InformationRequest? informationRequest = null;
        if (request.InformationRequestId.HasValue)
        {
            informationRequest = await _context.InformationRequests.FindAsync(request.InformationRequestId.Value);
            if (informationRequest is null || informationRequest.ClaimId != request.ClaimId)
            {
                return BadRequest($"Information request {request.InformationRequestId} does not belong to claim {request.ClaimId}.");
            }

            if (informationRequest.Status != InformationRequestStatus.Open)
            {
                return BadRequest("This information request is no longer open.");
            }
        }

        var upload = await _documentService.StageUploadAsync(
            claim, request.File, request.DocumentType,
            uploadedByEmployeeId: null, visibleToCustomer: true, informationRequest?.Id);
        if (!upload.Success)
        {
            return BadRequest(upload.ErrorMessage);
        }

        if (informationRequest is not null)
        {
            var requestedTypes = RequestedDocumentTypesHelper.Parse(informationRequest.RequestedDocumentTypes);

            if (requestedTypes.Count == 0)
            {
                // Open-ended request (no specific types listed): any single upload satisfies it.
                informationRequest.Status = InformationRequestStatus.Resolved;
                informationRequest.ResolvedAt = DateTime.UtcNow;
            }
            else
            {
                var suppliedTypes = await _context.ClaimDocuments
                    .Where(d => d.InformationRequestId == informationRequest.Id)
                    .Select(d => d.DocumentType)
                    .ToListAsync();
                suppliedTypes.Add(request.DocumentType);

                if (requestedTypes.All(t => suppliedTypes.Contains(t)))
                {
                    informationRequest.Status = InformationRequestStatus.Resolved;
                    informationRequest.ResolvedAt = DateTime.UtcNow;
                }
            }
        }

        if (informationRequest?.Status == InformationRequestStatus.Resolved)
        {
            _activityLogger.Log(ActivityAction.InformationRequestResolved, claim.Id, nameof(InformationRequest), informationRequest.Id,
                InformationRequestStatus.Open.ToString(), InformationRequestStatus.Resolved.ToString());
        }

        // Read it, compare it with the claim, count it toward a promise only if it really is that
        // kind of document, and let an estimate fill in an unknown cost (A2).
        await _context.SaveChangesAsync();
        await _lateDocuments.HandleAsync(claim, upload.Document!);
        await UpdateRiskAsync(claim.Id);
        await TryAutoApproveAsync(claim.Id);

        // Claims created before promised documents existed wait here until the police report
        // itself arrives (any other upload used to release them).
        if (claim.Status == ClaimStatus.WaitingForDocuments && upload.Document!.DocumentType == ClaimDocumentType.PoliceReport)
        {
            claim.Status = ClaimStatus.New;
            var assignedEmployee = await _assignmentService.AssignAsync(claim);
            claim.AssignedEmployeeId = assignedEmployee?.Id;

            _activityLogger.Log(ActivityAction.ClaimStatusChanged, claim.Id, nameof(Claim), claim.Id,
                ClaimStatus.WaitingForDocuments.ToString(), ClaimStatus.New.ToString(), "Police report received");
            if (claim.AssignedEmployeeId is not null)
            {
                _activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), claim.AssignedEmployeeId);
            }
        }

        await _context.SaveChangesAsync();

        return Created($"api/claimdocuments/{upload.Document!.Id}", ClaimDocumentService.ToCustomerDto(upload.Document));
    }

    // Adjuster attaches evidence (e.g. an appraisal or inspection photos). It is internal unless
    // the adjuster shares it, counts as reviewed, and never fulfils a customer information request.
    [HttpPost("/api/claims/{claimId}/documents")]
    [EnableRateLimiting(SecuritySetup.UploadPolicy)]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> UploadAdjusterDocument(int claimId, [FromForm] UploadAdjusterDocumentRequest request)
    {
        var claim = await _context.Claims.FindAsync(claimId);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (!AdjusterUploadStatuses.Contains(claim.Status))
        {
            return BadRequest($"Documents can't be added to a claim in {claim.Status} status.");
        }

        var upload = await _documentService.StageUploadAsync(
            claim, request.File, request.DocumentType,
            User.GetEmployeeId(), request.VisibleToCustomer, informationRequestId: null);
        if (!upload.Success)
        {
            return BadRequest(upload.ErrorMessage);
        }

        // e.g. a police report the adjuster obtained from the police directly: read and compared
        // like a customer's upload.
        await _context.SaveChangesAsync();
        await _lateDocuments.HandleAsync(claim, upload.Document!);
        await UpdateRiskAsync(claim.Id);
        await _context.SaveChangesAsync();

        var saved = await LoadWithEmployeesAsync(upload.Document!.Id);
        return Created($"api/claimdocuments/{saved!.Id}", ClaimDocumentService.ToDto(saved));
    }

    [HttpPost("{id}/review")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> ReviewDocument(int id, ReviewDocumentRequest request)
    {
        var document = await _context.ClaimDocuments.Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(document.Claim))
        {
            return NotAssignedResult();
        }

        if (document.Claim.Status != ClaimStatus.UnderReview)
        {
            return BadRequest("The claim must be Under Review to review its documents.");
        }

        if (request.Status is not (DocumentReviewStatus.Reviewed or DocumentReviewStatus.NeedsAttention))
        {
            return BadRequest("A review must mark the document Reviewed or Needs Attention.");
        }

        if (request.Status == DocumentReviewStatus.NeedsAttention && string.IsNullOrWhiteSpace(request.Note))
        {
            return BadRequest("A note is required when a document needs attention.");
        }

        var previousStatus = document.ReviewStatus;
        document.ReviewStatus = request.Status;
        document.ReviewNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        document.ReviewedAt = DateTime.UtcNow;
        document.ReviewedByEmployeeId = User.GetEmployeeId();
        document.ReviewedAutomatically = false;

        _activityLogger.Log(ActivityAction.DocumentReviewed, document.ClaimId, nameof(ClaimDocument), document.Id,
            previousStatus.ToString(), request.Status.ToString(), document.ReviewNote);
        await _context.SaveChangesAsync();

        return Ok(ClaimDocumentService.ToDto((await LoadWithEmployeesAsync(document.Id))!));
    }

    // Share or un-share an adjuster-uploaded file with the customer. A customer's own uploads
    // are always visible to them and can't be hidden.
    [HttpPost("{id}/visibility")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> SetVisibility(int id, SetDocumentVisibilityRequest request)
    {
        var document = await _context.ClaimDocuments.Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(document.Claim))
        {
            return NotAssignedResult();
        }

        if (document.UploadedByEmployeeId is null)
        {
            return BadRequest("Documents uploaded by the customer are always visible to the customer.");
        }

        if (document.IsVisibleToCustomer != request.VisibleToCustomer)
        {
            _activityLogger.Log(ActivityAction.DocumentVisibilityChanged, document.ClaimId, nameof(ClaimDocument), document.Id,
                VisibilityLabel(document.IsVisibleToCustomer), VisibilityLabel(request.VisibleToCustomer), document.FileName);
            document.IsVisibleToCustomer = request.VisibleToCustomer;
            await _context.SaveChangesAsync();
        }

        return Ok(ClaimDocumentService.ToDto((await LoadWithEmployeesAsync(document.Id))!));
    }

    // Corrects the document type when it was uploaded under the wrong one (e.g. an estimate sent
    // as "Other"), so type-based rules such as "a repair estimate is required" see it correctly.
    [HttpPost("{id}/type")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> SetDocumentType(int id, SetDocumentTypeRequest request)
    {
        var document = await _context.ClaimDocuments.Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(document.Claim))
        {
            return NotAssignedResult();
        }

        if (!AdjusterUploadStatuses.Contains(document.Claim.Status))
        {
            return BadRequest($"Documents can't be changed on a claim in {document.Claim.Status} status.");
        }

        if (!Enum.IsDefined(request.DocumentType))
        {
            return BadRequest("Unknown document type.");
        }

        if (document.DocumentType != request.DocumentType)
        {
            _activityLogger.Log(ActivityAction.DocumentTypeChanged, document.ClaimId, nameof(ClaimDocument), document.Id,
                document.DocumentType.ToString(), request.DocumentType.ToString(), document.FileName);
            document.DocumentType = request.DocumentType;
            await _context.SaveChangesAsync();
        }

        return Ok(ClaimDocumentService.ToDto((await LoadWithEmployeesAsync(document.Id))!));
    }

    [HttpGet("{id}/file")]
    public async Task<IActionResult> GetFile(int id)
    {
        var document = await _context.ClaimDocuments
            .AsNoTracking()
            .Include(d => d.Claim)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (document is null)
        {
            return NotFound();
        }

        // A hidden document looks exactly like a missing one to its customer.
        if (User.IsCustomer() && document.Claim.CustomerId == User.GetCustomerId() && !document.IsVisibleToCustomer)
        {
            return NotFound();
        }

        var canAccess = User.IsAdmin()
            || (User.IsCustomer() && document.Claim.CustomerId == User.GetCustomerId())
            || (User.IsAdjuster() && document.Claim.AssignedEmployeeId == User.GetEmployeeId());

        if (!canAccess)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this document.");
        }

        Stream? stream;
        try
        {
            stream = await _fileStorage.OpenReadAsync(document.StoragePath);
        }
        catch (InvalidOperationException)
        {
            // A stored path outside the storage area (e.g. legacy seed data) is treated the
            // same as a missing file rather than surfacing as a server error.
            stream = null;
        }

        if (stream is null)
        {
            return NotFound("The file is no longer available.");
        }

        // FileStreamResult disposes the stream once the response is written.
        return File(stream, DocumentFileValidator.GetContentType(document.StoragePath), document.FileName);
    }

    private bool IsAssignedToCurrentAdjuster(Claim claim) =>
        User.GetEmployeeId() is not null && claim.AssignedEmployeeId == User.GetEmployeeId();

    private ObjectResult NotAssignedResult() =>
        StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");

    // A new document can change the risk level (and route a High-risk New claim to a senior
    // adjuster). Never a reason for the upload to fail.
    private async Task UpdateRiskAsync(int claimId)
    {
        // Optional constructor parameters aren't filled in by ASP.NET: resolve per request.
        var riskLevel = _riskLevel ?? HttpContext?.RequestServices?.GetService<RiskLevelService>();
        if (riskLevel is null || !await CarOnlyFeatures.IsCarClaimAsync(_context, claimId)) return;   // car checks only
        try
        {
            await riskLevel.UpdateAsync(claimId);
        }
        catch (Exception ex)
        {
            // worked out again the next time the claim is opened
            LogFailure(ex, "Risk level after an upload failed for claim {ClaimId}", claimId);
        }
    }

    // A customer's document may complete a claim that qualifies for automatic approval (B3).
    // Never a reason for the upload to fail.
    private async Task TryAutoApproveAsync(int claimId)
    {
        var autoApproval = _autoApproval ?? HttpContext?.RequestServices?.GetService<AutoApprovalService>();
        if (autoApproval is null) return;
        try
        {
            await autoApproval.TryApproveAsync(claimId);
        }
        catch (Exception ex)
        {
            // the adjuster decides as usual
            LogFailure(ex, "Automatic approval check after an upload failed for claim {ClaimId}", claimId);
        }
    }

    private void LogFailure(Exception ex, string message, int claimId) =>
        HttpContext?.RequestServices?.GetService<ILogger<ClaimDocumentsController>>()?.LogError(ex, message, claimId);

    private Task<ClaimDocument?> LoadWithEmployeesAsync(int documentId) =>
        _context.ClaimDocuments
            .AsNoTracking()
            .Include(d => d.UploadedByEmployee)
            .Include(d => d.ReviewedByEmployee)
            .FirstOrDefaultAsync(d => d.Id == documentId);

    private static string VisibilityLabel(bool visible) => visible ? "VisibleToCustomer" : "Internal";
}

public class UploadClaimDocumentRequest
{
    public int ClaimId { get; set; }
    public ClaimDocumentType DocumentType { get; set; }
    public int? InformationRequestId { get; set; }
    public IFormFile File { get; set; } = null!;
}

public class UploadAdjusterDocumentRequest
{
    public ClaimDocumentType DocumentType { get; set; }
    public bool VisibleToCustomer { get; set; }
    public IFormFile File { get; set; } = null!;
}

public record ReviewDocumentRequest(DocumentReviewStatus Status, string? Note);

public record SetDocumentVisibilityRequest(bool VisibleToCustomer);

public record SetDocumentTypeRequest(ClaimDocumentType DocumentType);
