using ClaimSphere.Api.Services.ClaimRules;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.Ai;

// The two reviews of a claim document the adjuster sees (A2b):
// - the ClaimSphere review: our own rules read the file (layout rules for estimates and police
//   reports, the camera's date and GPS for photos);
// - the AI review: what the chosen AI read from the file.
// Both are stored as DocumentAnalysis rows and compared with the claim by ClaimSphere; neither
// changes the claim. Confirm / Flag reuse DocumentAnalysisService.ReviewAsync.
public class DocumentReviewService
{
    public const string PoliceReportType = "PoliceReportV1";
    public const string PhotoType = "PhotoV1";
    public const string CameraProvider = "Camera data";
    public const string CameraVersion = "camera-v1";

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly AiProviderRegistry _providers;
    private readonly DraftDocumentReader _reader;
    private readonly DocumentAnalysisService _analyses;
    private readonly IActivityLogger _activityLogger;
    private readonly AiOptions _options;

    public DocumentReviewService(ApplicationDbContext context, IFileStorage storage, AiProviderRegistry providers, DraftDocumentReader reader,
        DocumentAnalysisService analyses, IActivityLogger activityLogger, Microsoft.Extensions.Options.IOptions<AiOptions> options)
    {
        _context = context;
        _storage = storage;
        _providers = providers;
        _reader = reader;
        _analyses = analyses;
        _activityLogger = activityLogger;
        _options = options.Value;
    }

    public static bool IsClaimSphere(string provider) => provider is LayoutReading.Provider or CameraProvider;

    // What was read when the customer submitted (intake) or uploaded (late document) becomes the
    // document's first reviews, so the adjuster sees them without reading the file again.
    // claim needs Customer, Vehicle and Policy loaded. The caller saves.
    public static void RecordFromReading(ApplicationDbContext context, ClaimDocument document, Claim claim)
    {
        if (document.ReadStatus != DocumentAnalysisStatus.Completed || document.ExtractedJson is null || document.ReadProvider is null)
        {
            return;
        }

        if (document.DocumentType == ClaimDocumentType.DamagePhoto)
        {
            Add(context, document, claim, CameraProvider, CameraVersion, CameraVersion, document.ExtractedJson, null);
            if (JsonSerializer.Deserialize<PhotoExtraction>(document.ExtractedJson, Json) is { } photo
                && (photo.ShowsVehicleDamage is not null || photo.DamagedArea is not null))
            {
                Add(context, document, claim, document.ReadProvider, document.ReadModel ?? "", document.ReadPromptVersion ?? "", document.ExtractedJson, null);
            }
            return;
        }

        if (document.DocumentType is ClaimDocumentType.RepairEstimate or ClaimDocumentType.PoliceReport)
        {
            Add(context, document, claim, document.ReadProvider, document.ReadModel ?? "", document.ReadPromptVersion ?? "", document.ExtractedJson, null);
        }
    }

    // Runs one review on demand. Null on success, or a reason the adjuster can read; a failed
    // run leaves the earlier reviews as they were.
    public async Task<string?> RunAsync(ClaimDocument document, DocumentReviewKind kind, string? providerName, int employeeId,
        CancellationToken cancellationToken = default)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, document.ClaimId, CarOnlyFeatures.DocumentReviews, cancellationToken);
        if (document.Claim.Status is not (ClaimStatus.New or ClaimStatus.UnderReview))
        {
            return "The claim must be New or Under Review to review its documents.";
        }

        if (document.DocumentType == ClaimDocumentType.RepairEstimate)
        {
            // The estimate check keeps its own path (cache, limits, evaluation lines).
            var result = await _analyses.AnalyzeAsync(document, providerName, reanalyze: kind == DocumentReviewKind.Ai, employeeId,
                cancellationToken, kind);
            return !result.Success ? result.ErrorMessage
                : result.Analysis!.Status == DocumentAnalysisStatus.Failed ? result.Analysis.ErrorMessage
                : null;
        }
        if (document.DocumentType is not (ClaimDocumentType.PoliceReport or ClaimDocumentType.DamagePhoto))
        {
            return "Only repair estimates, police reports and damage photos can be reviewed.";
        }

        var runs = await _context.DocumentAnalyses.CountAsync(a => a.ClaimDocumentId == document.Id, cancellationToken);
        if (runs >= _options.MaxAnalysesPerDocument)
        {
            return $"This document has already been reviewed {runs} times, the limit per document.";
        }

        await using var stream = await _storage.OpenReadAsync(document.StoragePath, cancellationToken);
        if (stream is null)
        {
            return "The document's file is no longer available.";
        }
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        string provider, model, version, json;
        if (kind == DocumentReviewKind.ClaimSphere)
        {
            if (document.DocumentType == ClaimDocumentType.DamagePhoto)
            {
                (provider, model, version) = (CameraProvider, CameraVersion, CameraVersion);
                json = await _reader.ReadCameraOnlyAsync(bytes, cancellationToken);
            }
            else if (DraftDocumentReader.ReadByLayout(document.DocumentType, document.FileName, bytes) is { } byLayout)
            {
                (provider, model, version) = (LayoutReading.Provider, LayoutReading.Version, LayoutReading.Version);
                json = byLayout;
            }
            else
            {
                return "ClaimSphere's rules can't read this police report's layout. Use the AI review instead.";
            }
        }
        else
        {
            var ai = _providers.Resolve(providerName, AiTasks.DocumentReading);
            if (ai is null)
            {
                return string.IsNullOrWhiteSpace(providerName)
                    ? "No AI is set up on the server for reading documents."
                    : $"'{providerName}' is not an available AI for reading documents.";
            }

            var (aiJson, failure) = await _reader.ReviewWithAiAsync(document, ai, bytes, cancellationToken);
            if (aiJson is null)
            {
                _activityLogger.Log(ActivityAction.AiAnalysisFailed, document.ClaimId, nameof(ClaimDocument), document.Id,
                    newState: $"{document.FileName}: AI review unavailable", reason: failure);
                await _context.SaveChangesAsync(cancellationToken);
                return $"{ai.Name} couldn't review it right now. {failure} The earlier reviews are kept; nothing on the claim changed.";
            }
            (provider, model, version, json) = (ai.Name, ai.Model, document.DocumentType == ClaimDocumentType.DamagePhoto ? PhotoPrompt.Version : PoliceReportPrompt.Version, aiJson);
        }

        var claim = await _context.Claims
            .Include(c => c.Customer).Include(c => c.Auto!.Vehicle).Include(c => c.Policy)
            .FirstAsync(c => c.Id == document.ClaimId, cancellationToken);
        Add(_context, document, claim, provider, model, version, json, employeeId, Convert.ToHexString(SHA256.HashData(bytes)));
        _activityLogger.Log(ActivityAction.AiAnalysisGenerated, document.ClaimId, nameof(ClaimDocument), document.Id,
            newState: IsClaimSphere(provider) ? $"ClaimSphere review of {document.FileName}" : $"{document.FileName} reviewed by {provider} ({model})");
        await _context.SaveChangesAsync(cancellationToken);
        return null;
    }

    // The latest ClaimSphere review and the latest AI review of every readable document on the claim.
    public async Task<List<DocumentReviewsDto>> GetForClaimAsync(Claim claim)
    {
        var analyses = await _context.DocumentAnalyses.AsNoTracking()
            .Include(a => a.ReviewedByEmployee)
            .Where(a => a.ClaimId == claim.Id && a.Status != DocumentAnalysisStatus.Failed && a.Status != DocumentAnalysisStatus.Processing)
            .ToListAsync();
        var documentIds = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.ClaimId == claim.Id && (d.DocumentType == ClaimDocumentType.RepairEstimate
                || d.DocumentType == ClaimDocumentType.PoliceReport || d.DocumentType == ClaimDocumentType.DamagePhoto))
            .Select(d => d.Id)
            .ToListAsync();

        return documentIds.Select(id =>
        {
            var mine = analyses.Where(a => a.ClaimDocumentId == id).OrderByDescending(a => a.Id).ToList();
            var claimSphere = mine.FirstOrDefault(a => IsClaimSphere(a.Provider));
            var ai = mine.FirstOrDefault(a => !IsClaimSphere(a.Provider));
            return new DocumentReviewsDto(id, claimSphere is null ? null : ToDto(claimSphere), ai is null ? null : ToDto(ai));
        }).ToList();
    }

    private static void Add(ApplicationDbContext context, ClaimDocument document, Claim claim, string provider, string model, string version, string json, int? employeeId,
        string? fileHash = null)
    {
        var kind = IsClaimSphere(provider) ? DocumentReviewKind.ClaimSphere : DocumentReviewKind.Ai;
        context.DocumentAnalyses.Add(new DocumentAnalysis
        {
            ClaimDocument = document,
            ClaimId = claim.Id,
            AnalysisType = TypeFor(document.DocumentType),
            Provider = provider,
            Model = model,
            PromptVersion = version,
            FileHash = fileHash ?? document.FileHash ?? "",
            RequestedByEmployeeId = employeeId,
            Status = DocumentAnalysisStatus.Completed,
            CompletedAt = DateTime.UtcNow,
            ExtractedJson = json,
            ComparisonJson = JsonSerializer.Serialize(Rows(document.DocumentType, kind, json, claim), Json),
        });
    }

    private static string TypeFor(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.RepairEstimate => DocumentAnalysisService.AnalysisType,
        ClaimDocumentType.PoliceReport => PoliceReportType,
        _ => PhotoType,
    };

    // ClaimSphere's comparison of the reading with the claim. A photo's camera rows belong to the
    // ClaimSphere review and what the AI saw to the AI review.
    private static List<ComparisonRow> Rows(ClaimDocumentType type, DocumentReviewKind kind, string json, Claim claim)
    {
        if (type == ClaimDocumentType.RepairEstimate)
        {
            return JsonSerializer.Deserialize<RepairEstimateExtraction>(json, Json) is { } estimate
                ? EstimateComparison.Compare(estimate, claim, claim.Customer, claim.Auto!.Vehicle, claim.Policy)
                : new List<ComparisonRow>();
        }

        var rows = LateDocumentComparison.Compare(type, json, claim);
        return type == ClaimDocumentType.DamagePhoto
            ? rows.Where(r => LateDocumentComparison.IsCameraRow(r) == (kind == DocumentReviewKind.ClaimSphere)).ToList()
            : rows;
    }

    private static DocumentReviewDto ToDto(DocumentAnalysis a)
    {
        var rows = a.ComparisonJson is null ? new List<ComparisonRow>()
            : JsonSerializer.Deserialize<List<ComparisonRow>>(a.ComparisonJson, Json) ?? new List<ComparisonRow>();
        var (summary, detail, lineCount) = Describe(a);
        return new DocumentReviewDto(
            a.Id,
            IsClaimSphere(a.Provider) ? DocumentReviewKind.ClaimSphere : DocumentReviewKind.Ai,
            a.Status, a.Provider, a.Model,
            a.CompletedAt is null ? null : Utc(a.CompletedAt.Value),
            a.RequestedByEmployeeId is null,
            summary, detail, rows,
            a.Status == DocumentAnalysisStatus.Completed && rows.All(r => r.Result != ComparisonResult.Mismatch),
            a.ReviewOutcome, a.ReviewNote,
            a.ReviewedAt is null ? null : Utc(a.ReviewedAt.Value),
            a.ReviewedByEmployee is null ? null : $"{a.ReviewedByEmployee.FirstName} {a.ReviewedByEmployee.LastName}",
            lineCount,
            a.AppliedToEvaluationAt is null ? null : Utc(a.AppliedToEvaluationAt.Value));
    }

    // One line about the document and, where there is one, what it says in its own words.
    private static (string? Summary, string? Detail, int? LineCount) Describe(DocumentAnalysis a)
    {
        if (a.ExtractedJson is null)
        {
            return (null, null, null);
        }

        switch (a.AnalysisType)
        {
            case PoliceReportType:
                var p = JsonSerializer.Deserialize<PoliceReportExtraction>(a.ExtractedJson, Json);
                return (Join(p?.ReportNumber is null ? null : $"Report {p.ReportNumber}", p?.Officer), p?.Narrative, null);
            case PhotoType:
                var ph = JsonSerializer.Deserialize<PhotoExtraction>(a.ExtractedJson, Json);
                return IsClaimSphere(a.Provider)
                    ? (ph?.Warnings.FirstOrDefault(), null, null)
                    : (ph?.DamageDescription, null, null);
            default:
                var e = JsonSerializer.Deserialize<RepairEstimateExtraction>(a.ExtractedJson, Json);
                if (e is null)
                {
                    return (null, null, null);
                }
                var total = e.Total ?? (e.Lines.Count > 0 ? e.Lines.Sum(l => l.Amount) : null);
                return (Join(e.ShopName, e.EstimateNumber is null ? null : $"estimate {e.EstimateNumber}", e.EstimateDate,
                    $"{e.Lines.Count} repair line{(e.Lines.Count == 1 ? "" : "s")}", total is null ? null : $"total {total.Value.ToString("C2", Us)}"),
                    null, e.Lines.Count);
        }
    }

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return text.Length == 0 ? null : text;
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

public record DocumentReviewsDto(int ClaimDocumentId, DocumentReviewDto? ClaimSphere, DocumentReviewDto? Ai);

public record DocumentReviewDto(
    int Id,
    DocumentReviewKind Kind,
    DocumentAnalysisStatus Status,
    string Provider,
    string Model,
    DateTime? CompletedAt,
    bool AtSubmission,          // read when the customer submitted or uploaded, not run by an adjuster
    string? Summary,
    string? Detail,
    List<ComparisonRow> Rows,
    bool CanConfirm,
    AnalysisReviewOutcome? ReviewOutcome,
    string? ReviewNote,
    DateTime? ReviewedAt,
    string? ReviewedByName,
    int? LineCount,
    DateTime? AppliedToEvaluationAt);
