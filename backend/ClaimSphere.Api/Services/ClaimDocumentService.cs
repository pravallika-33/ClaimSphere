using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;

namespace ClaimSphere.Api.Services;

// The one upload pipeline for claim documents (customer and adjuster): validate the file,
// store it, stage the ClaimDocument row and its activity entry. The caller owns the
// SaveChangesAsync, so the row, the audit entry and any related changes (e.g. resolving an
// information request) persist together.
public class ClaimDocumentService
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _fileStorage;
    private readonly IActivityLogger _activityLogger;

    public ClaimDocumentService(ApplicationDbContext context, IFileStorage fileStorage, IActivityLogger activityLogger)
    {
        _context = context;
        _fileStorage = fileStorage;
        _activityLogger = activityLogger;
    }

    // uploadedByEmployeeId null = the customer: always visible to them, and pending adjuster
    // review. An adjuster upload is visible only if they chose so, and counts as reviewed by
    // them since they supplied it.
    public async Task<DocumentUploadResult> StageUploadAsync(
        Claim claim,
        IFormFile? file,
        ClaimDocumentType documentType,
        int? uploadedByEmployeeId,
        bool visibleToCustomer,
        int? informationRequestId)
    {
        var fileError = await DocumentFileValidator.ValidateAsync(file);
        if (fileError is not null)
        {
            return DocumentUploadResult.Fail(fileError);
        }

        var storagePath = $"uploads/{claim.Id}/{Guid.NewGuid()}{Path.GetExtension(file!.FileName)}";
        await using (var upload = file.OpenReadStream())
        {
            await _fileStorage.SaveAsync(upload, storagePath);
        }

        var uploadedByAdjuster = uploadedByEmployeeId is not null;
        var document = new ClaimDocument
        {
            ClaimId = claim.Id,
            DocumentType = documentType,
            FileName = file.FileName,
            StoragePath = storagePath,
            InformationRequestId = informationRequestId,
            UploadedByEmployeeId = uploadedByEmployeeId,
            IsVisibleToCustomer = !uploadedByAdjuster || visibleToCustomer,
            ReviewStatus = uploadedByAdjuster ? DocumentReviewStatus.Reviewed : DocumentReviewStatus.PendingReview,
            ReviewedAt = uploadedByAdjuster ? DateTime.UtcNow : null,
            ReviewedByEmployeeId = uploadedByEmployeeId,
        };

        _context.ClaimDocuments.Add(document);
        _activityLogger.Log(ActivityAction.DocumentUploaded, claim.Id, nameof(ClaimDocument),
            newState: documentType.ToString(), reason: file.FileName);

        return DocumentUploadResult.Ok(document);
    }

    // Internal view (adjusters/admins): everything except the storage location.
    public static ClaimDocumentDto ToDto(ClaimDocument d) => new(
        d.Id,
        d.ClaimId,
        d.DocumentType,
        d.FileName,
        d.UploadedAt,
        d.InformationRequestId,
        d.UploadedByEmployeeId,
        FullName(d.UploadedByEmployee),
        d.IsVisibleToCustomer,
        d.ReviewStatus,
        d.ReviewNote,
        d.ReviewedAt,
        FullName(d.ReviewedByEmployee),
        ReadBy(d),
        d.ReadCheck,
        d.ComparisonJson is null ? null : JsonSerializer.Deserialize<List<ComparisonRow>>(d.ComparisonJson, Json),
        d.ReviewedAutomatically);

    // Customer view: no review state, uploader, storage location or reading details; only
    // whether a document they sent is the kind they sent it as.
    public static CustomerClaimDocumentDto ToCustomerDto(ClaimDocument d) => new(
        d.Id, d.ClaimId, d.DocumentType, d.FileName, d.UploadedAt, d.InformationRequestId, d.ReadCheck);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // "layout rules", "AI" or null when the file wasn't read.
    private static string? ReadBy(ClaimDocument d) =>
        d.ReadStatus != DocumentAnalysisStatus.Completed ? null
        : d.ReadProvider == LayoutReading.Provider ? "layout rules" : "AI";

    private static string? FullName(Employee? employee) =>
        employee is null ? null : $"{employee.FirstName} {employee.LastName}";
}

public class DocumentUploadResult
{
    public bool Success { get; private init; }
    public string? ErrorMessage { get; private init; }
    public ClaimDocument? Document { get; private init; }

    public static DocumentUploadResult Ok(ClaimDocument document) => new() { Success = true, Document = document };
    public static DocumentUploadResult Fail(string message) => new() { Success = false, ErrorMessage = message };
}

public record ClaimDocumentDto(
    int Id,
    int ClaimId,
    ClaimDocumentType DocumentType,
    string FileName,
    DateTime UploadedAt,
    int? InformationRequestId,
    int? UploadedByEmployeeId,
    string? UploadedByName,
    bool IsVisibleToCustomer,
    DocumentReviewStatus ReviewStatus,
    string? ReviewNote,
    DateTime? ReviewedAt,
    string? ReviewedByName,
    string? ReadBy = null,
    DocumentReadCheck? ReadCheck = null,
    List<ComparisonRow>? Comparison = null,
    bool ReviewedAutomatically = false);   // reviewed by ClaimSphere (B1c)

public record CustomerClaimDocumentDto(
    int Id,
    int ClaimId,
    ClaimDocumentType DocumentType,
    string FileName,
    DateTime UploadedAt,
    int? InformationRequestId,
    DocumentReadCheck? ReadCheck = null);
