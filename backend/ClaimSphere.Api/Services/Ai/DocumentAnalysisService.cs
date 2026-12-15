using ClaimSphere.Api.Services.ClaimRules;
using System.Security.Cryptography;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Ai;

// AI repair estimate analysis (AI Repair Estimate design §4-§8), split by tab as approved:
// Verification shows the document check (facts + ClaimSphere's comparison) and takes Confirm /
// Flag / Reject; Evaluation offers the confirmed lines, which arrive as Needs review. The AI only
// extracts and classifies; benchmarks, support and money stay in ClaimEvaluationService.
public class DocumentAnalysisService
{
    public const string PromptVersion = "estimate-analysis-v2";
    public const string AnalysisType = "RepairEstimateV1";

    // Shared with DraftDocumentReader, which reads the same estimates before a claim exists.
    internal const string SystemPrompt =
        "You read auto-body repair estimates. Extract only what is printed; use null for anything not shown and never invent values. " +
        "Repair lines are the parts and labour rows only; subtotal, tax, deductible and total rows are not lines (put the estimate total in \"total\"). " +
        "For each repair line give the description as printed (the description text only: leave out the line number and any type, category or labour-type column), the amount in dollars as a number, and one category: " +
        "BodyExterior (bumpers, panels, doors, hood, fenders, mirror assemblies, exterior body), " +
        "Glass (windshield, windows, mirror glass), Lighting (headlamps, tail lamps, lighting), " +
        "PaintRefinish (paint, refinish, blending), CalibrationElectronics (cameras, sensors, radar, ADAS calibration, electronics), " +
        "or Other (maintenance, frame or structural repair, airbags and safety systems, anything else). " +
        "dateOfLoss is the date the damage happened (yyyy-MM-dd), typeOfLoss the shop's wording (e.g. Collision, Hail), " +
        "pointOfImpact the damaged area as printed (e.g. Front, Rear, Right side), plate the license plate. " +
        "Respond with JSON only, in this shape: {\"shopName\":null,\"estimateNumber\":null,\"estimateDate\":null,\"customerName\":null," +
        "\"claimNumber\":null,\"policyNumber\":null,\"vin\":null,\"plate\":null,\"vehicleYear\":null,\"vehicleMake\":null,\"vehicleModel\":null," +
        "\"dateOfLoss\":null,\"typeOfLoss\":null,\"pointOfImpact\":null," +
        "\"total\":null,\"lines\":[{\"description\":\"...\",\"category\":\"BodyExterior\",\"amount\":0}]}. " +
        "Use exactly these keys, add no others, and stop after the lines array.";

    // The exact answer shape. Providers that support JSON schema keep the model to these fields.
    internal static readonly object ExtractionSchema = new
    {
        type = "object",
        additionalProperties = false,
        required = new[]
        {
            "shopName", "estimateNumber", "estimateDate", "customerName", "claimNumber", "policyNumber",
            "vin", "plate", "vehicleYear", "vehicleMake", "vehicleModel", "dateOfLoss", "typeOfLoss", "pointOfImpact", "total", "lines",
        },
        properties = new Dictionary<string, object>
        {
            ["shopName"] = NullableString, ["estimateNumber"] = NullableString, ["estimateDate"] = NullableString,
            ["customerName"] = NullableString, ["claimNumber"] = NullableString, ["policyNumber"] = NullableString,
            ["vin"] = NullableString, ["plate"] = NullableString, ["vehicleMake"] = NullableString, ["vehicleModel"] = NullableString,
            ["dateOfLoss"] = NullableString, ["typeOfLoss"] = NullableString, ["pointOfImpact"] = NullableString,
            ["vehicleYear"] = new { type = new[] { "integer", "null" } },
            ["total"] = new { type = new[] { "number", "null" } },
            ["lines"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    additionalProperties = false,
                    required = new[] { "description", "category", "amount" },
                    properties = new Dictionary<string, object>
                    {
                        ["description"] = new { type = "string" },
                        ["category"] = new
                        {
                            type = "string",
                            @enum = new[] { "BodyExterior", "Glass", "Lighting", "PaintRefinish", "CalibrationElectronics", "Other" },
                        },
                        ["amount"] = new { type = "number" },
                    },
                },
            },
        },
    };

    private static object NullableString => new { type = new[] { "string", "null" } };

    internal const int ExtractionMaxTokens = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly AiProviderRegistry _providers;
    private readonly IActivityLogger _activityLogger;
    private readonly ClaimEvaluationService _evaluation;
    private readonly AiOptions _options;
    private readonly ILogger<DocumentAnalysisService> _logger;
    private readonly IEstimateReader _estimates;

    // estimateReader: the C# or Python reader (stage 14); the C# reader when none is given.
    public DocumentAnalysisService(ApplicationDbContext context, IFileStorage storage, AiProviderRegistry providers,
        IAiTextService ai, IActivityLogger activityLogger, ClaimEvaluationService evaluation, IOptions<AiOptions> options,
        ILogger<DocumentAnalysisService> logger, IEstimateReader? estimateReader = null)
    {
        _logger = logger;
        _estimates = estimateReader ?? new CSharpEstimateReader(ai);
        _context = context;
        _storage = storage;
        _providers = providers;
        _activityLogger = activityLogger;
        _evaluation = evaluation;
        _options = options.Value;
    }

    // kind: ClaimSphere = layout rules only; Ai = always the AI; null = layout rules unless an AI was picked.
    public async Task<DocumentAnalysisResult> AnalyzeAsync(ClaimDocument document, string? providerName, bool reanalyze,
        int employeeId, CancellationToken cancellationToken = default, DocumentReviewKind? kind = null)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, document.ClaimId, CarOnlyFeatures.DocumentReviews, cancellationToken);
        if (document.DocumentType != ClaimDocumentType.RepairEstimate)
        {
            return DocumentAnalysisResult.BadRequest("Only repair estimates can be analyzed.");
        }
        if (document.Claim.Status is not (ClaimStatus.New or ClaimStatus.UnderReview))
        {
            return DocumentAnalysisResult.BadRequest("The claim must be New or Under Review to review its documents.");
        }

        await using var stream = await _storage.OpenReadAsync(document.StoragePath, cancellationToken);
        if (stream is null)
        {
            return DocumentAnalysisResult.BadRequest("The document's file is no longer available.");
        }
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var fileHash = Convert.ToHexString(SHA256.HashData(bytes));

        // A known estimate layout is read with plain rules (no AI), unless the adjuster asked for the AI.
        var useLayout = kind == DocumentReviewKind.ClaimSphere
            || (kind is null && _options.UseLayoutRules && string.IsNullOrWhiteSpace(providerName));
        if (useLayout && await _estimates.ReadLayoutAsync(document.FileName, bytes, cancellationToken) is { } byLayout)
        {
            return DocumentAnalysisResult.Ok(ToDto(await SaveLayoutReadingAsync(document, byLayout, fileHash, employeeId, reanalyze, cancellationToken), document));
        }
        if (kind == DocumentReviewKind.ClaimSphere)
        {
            return DocumentAnalysisResult.BadRequest("ClaimSphere's rules can't read this estimate's layout. Use the AI review instead.");
        }

        var provider = _providers.Resolve(providerName, AiTasks.EstimateAnalysis);
        if (provider is null)
        {
            return DocumentAnalysisResult.BadRequest(string.IsNullOrWhiteSpace(providerName)
                ? "No AI is set up on the server for estimate analysis."
                : $"'{providerName}' is not an available AI for estimate analysis.");
        }

        // Reuse a finished result for the same file, AI model and prompt unless asked to re-run.
        if (!reanalyze)
        {
            var reusable = await _context.DocumentAnalyses.AsNoTracking()
                .Where(a => a.ClaimDocumentId == document.Id && a.FileHash == fileHash && a.Model == provider.Model
                    && a.PromptVersion == PromptVersion
                    && (a.Status == DocumentAnalysisStatus.Completed || a.Status == DocumentAnalysisStatus.Reviewed))
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (reusable is not null)
            {
                return DocumentAnalysisResult.Ok(ToDto(reusable, document));
            }
        }

        var previousRuns = await _context.DocumentAnalyses.CountAsync(a => a.ClaimDocumentId == document.Id, cancellationToken);
        if (previousRuns >= _options.MaxAnalysesPerDocument)
        {
            return DocumentAnalysisResult.BadRequest($"This document has already been analyzed {previousRuns} times, the limit per document.");
        }

        var analysis = new DocumentAnalysis
        {
            ClaimDocumentId = document.Id,
            ClaimId = document.ClaimId,
            AnalysisType = AnalysisType,
            Provider = provider.Name,
            Model = provider.Model,
            PromptVersion = PromptVersion,
            FileHash = fileHash,
            RequestedByEmployeeId = employeeId,
        };
        _context.DocumentAnalyses.Add(analysis);

        var failure = await RunAsync(analysis, document, provider, bytes, cancellationToken);
        analysis.CompletedAt = DateTime.UtcNow;
        if (failure is null)
        {
            analysis.Status = DocumentAnalysisStatus.Completed;
            _activityLogger.Log(ActivityAction.AiAnalysisGenerated, document.ClaimId, nameof(ClaimDocument), document.Id,
                newState: $"{document.FileName} read by {provider.Name} ({provider.Model})");
        }
        else
        {
            analysis.Status = DocumentAnalysisStatus.Failed;
            analysis.ErrorMessage = failure;
            _activityLogger.Log(ActivityAction.AiAnalysisFailed, document.ClaimId, nameof(ClaimDocument), document.Id,
                newState: $"{document.FileName}: analysis unavailable", reason: failure);
        }

        await _context.SaveChangesAsync(cancellationToken);
        return DocumentAnalysisResult.Ok(ToDto(analysis, document));
    }

    // The layout reading, stored like an AI result (so Confirm / Flag / Reject and Add to evaluation
    // work the same) but marked as read by layout rules. Reused for the same file.
    private async Task<DocumentAnalysis> SaveLayoutReadingAsync(ClaimDocument document, RepairEstimateExtraction extraction, string fileHash,
        int employeeId, bool reanalyze, CancellationToken cancellationToken)
    {
        if (!reanalyze)
        {
            var reusable = await _context.DocumentAnalyses.AsNoTracking()
                .Where(a => a.ClaimDocumentId == document.Id && a.FileHash == fileHash && a.Model == LayoutReading.Version
                    && (a.Status == DocumentAnalysisStatus.Completed || a.Status == DocumentAnalysisStatus.Reviewed))
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (reusable is not null)
            {
                return reusable;
            }
        }

        var claim = await _context.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Auto!.Vehicle).Include(c => c.Policy)
            .FirstAsync(c => c.Id == document.ClaimId, cancellationToken);
        var analysis = new DocumentAnalysis
        {
            ClaimDocumentId = document.Id,
            ClaimId = document.ClaimId,
            AnalysisType = AnalysisType,
            Provider = LayoutReading.Provider,
            Model = LayoutReading.Version,
            PromptVersion = LayoutReading.Version,
            FileHash = fileHash,
            RequestedByEmployeeId = employeeId,
            Status = DocumentAnalysisStatus.Completed,
            CompletedAt = DateTime.UtcNow,
            ExtractedJson = JsonSerializer.Serialize(extraction, Json),
            ComparisonJson = JsonSerializer.Serialize(EstimateComparison.Compare(extraction, claim, claim.Customer, claim.Auto!.Vehicle, claim.Policy), Json),
        };
        _context.DocumentAnalyses.Add(analysis);
        _activityLogger.Log(ActivityAction.AiAnalysisGenerated, document.ClaimId, nameof(ClaimDocument), document.Id,
            newState: $"{document.FileName} read by layout rules (no AI)");
        await _context.SaveChangesAsync(cancellationToken);
        return analysis;
    }

    // Returns null on success, or a safe reason the adjuster can read ("review manually").
    private async Task<string?> RunAsync(DocumentAnalysis analysis, ClaimDocument document, ResolvedAiProvider provider,
        byte[] bytes, CancellationToken cancellationToken)
    {
        EstimateAiAnswer answer;
        try
        {
            answer = await _estimates.AskAiAsync(document.FileName, bytes, provider, _providers.TimeoutFor(AiTasks.EstimateAnalysis),
                cancellationToken);
        }
        catch (AiUnavailableException ex)
        {
            return $"Analysis unavailable – review manually. {ex.Message}";
        }
        if (answer.PdfHasNoText)
        {
            return "This PDF has no readable text (it may be a scanned page). Review it manually.";
        }

        var json = answer.Json!;

        var extraction = EstimateExtractionParser.Parse(json);
        if (extraction is null)
        {
            // Server log only (never shown to users): helps tune the prompt when a model misbehaves.
            _logger.LogWarning("Unusable estimate analysis answer from {Model}: {Answer}", provider.Model,
                json.Length > 1500 ? json[..1500] : json);
            return "Analysis unavailable – review manually. The AI's answer could not be used.";
        }

        var claim = await _context.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Auto!.Vehicle).Include(c => c.Policy)
            .FirstAsync(c => c.Id == document.ClaimId, cancellationToken);
        var comparison = EstimateComparison.Compare(extraction, claim, claim.Customer, claim.Auto!.Vehicle, claim.Policy);

        analysis.ExtractedJson = JsonSerializer.Serialize(extraction, Json);
        analysis.ComparisonJson = JsonSerializer.Serialize(comparison, Json);
        return null;
    }

    public async Task<DocumentAnalysisHistoryDto> GetForDocumentAsync(ClaimDocument document)
    {
        var analyses = await _context.DocumentAnalyses.AsNoTracking()
            .Where(a => a.ClaimDocumentId == document.Id)
            .OrderByDescending(a => a.Id)
            .ToListAsync();
        return new DocumentAnalysisHistoryDto(
            analyses.Count == 0 ? null : ToDto(analyses[0], document),
            analyses.Select(a => new AnalysisHistoryRow(a.Id, a.Status, a.Provider, a.Model, Utc(a.RequestedAt), a.ReviewOutcome)).ToList());
    }

    // One analysis of each repair estimate on the claim (for the Evaluation tab's panel): the
    // most recent confirmed one, otherwise the latest. Police report and photo reviews are left out.
    public async Task<List<DocumentAnalysisDto>> GetLatestForClaimAsync(Claim claim)
    {
        var analyses = await _context.DocumentAnalyses.AsNoTracking()
            .Include(a => a.ClaimDocument)
            .Where(a => a.ClaimId == claim.Id && a.AnalysisType == AnalysisType)
            .ToListAsync();
        return analyses
            .GroupBy(a => a.ClaimDocumentId)
            .Select(g => g.OrderByDescending(a => a.ReviewOutcome == AnalysisReviewOutcome.Confirmed).ThenByDescending(a => a.Id).First())
            .OrderBy(a => a.ClaimDocumentId)
            .Select(a => ToDto(a, a.ClaimDocument))
            .ToList();
    }

    public async Task<DocumentAnalysisResult> ReviewAsync(DocumentAnalysis analysis, AnalysisReviewOutcome outcome, string? note, int employeeId)
    {
        if (analysis.Claim.Status != ClaimStatus.UnderReview)
        {
            return DocumentAnalysisResult.BadRequest("The claim must be Under Review to review an analysis.");
        }
        if (analysis.Status != DocumentAnalysisStatus.Completed)
        {
            return DocumentAnalysisResult.BadRequest(analysis.Status == DocumentAnalysisStatus.Reviewed
                ? "This review has already been confirmed or flagged. Run the review again to check a new reading."
                : "Only a completed analysis can be reviewed.");
        }
        if (!Enum.IsDefined(outcome))
        {
            return DocumentAnalysisResult.BadRequest("Unknown review outcome.");
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var comparison = Comparison(analysis);
        var label = DocumentLabel(analysis.AnalysisType);
        if (outcome == AnalysisReviewOutcome.Confirmed && comparison.Any(r => r.Result == ComparisonResult.Mismatch))
        {
            return DocumentAnalysisResult.BadRequest(
                $"The {label} does not match this claim. Flag it and request a corrected {label} instead of confirming it.");
        }
        if (outcome == AnalysisReviewOutcome.Flagged && trimmedNote is null)
        {
            return DocumentAnalysisResult.BadRequest($"A note is required when flagging the {label}.");
        }

        analysis.Status = DocumentAnalysisStatus.Reviewed;
        analysis.ReviewOutcome = outcome;
        analysis.ReviewNote = trimmedNote;
        analysis.ReviewedAt = DateTime.UtcNow;
        analysis.ReviewedByEmployeeId = employeeId;
        _activityLogger.Log(ActivityAction.AiFindingsReviewed, analysis.ClaimId, nameof(ClaimDocument), analysis.ClaimDocumentId,
            newState: $"{char.ToUpperInvariant(label[0])}{label[1..]} review {outcome.ToString().ToLowerInvariant()}", reason: trimmedNote);

        // Confirming or flagging is also the adjuster's review of the estimate document itself:
        // Confirmed -> Reviewed, Flagged -> Needs attention (normal document review, audited).
        // Rejecting only discards the AI's reading; the document still needs its own review.
        var documentStatus = outcome switch
        {
            AnalysisReviewOutcome.Confirmed => DocumentReviewStatus.Reviewed,
            AnalysisReviewOutcome.Flagged => DocumentReviewStatus.NeedsAttention,
            _ => (DocumentReviewStatus?)null,
        };
        var document = analysis.ClaimDocument;
        if (documentStatus is not null && document.ReviewStatus != documentStatus)
        {
            var previous = document.ReviewStatus;
            document.ReviewStatus = documentStatus.Value;
            document.ReviewNote = trimmedNote;
            document.ReviewedAt = DateTime.UtcNow;
            document.ReviewedByEmployeeId = employeeId;
            document.ReviewedAutomatically = false;
            _activityLogger.Log(ActivityAction.DocumentReviewed, document.ClaimId, nameof(ClaimDocument), document.Id,
                previous.ToString(), documentStatus.Value.ToString(), trimmedNote);
        }

        await _context.SaveChangesAsync();
        return DocumentAnalysisResult.Ok(ToDto(analysis, analysis.ClaimDocument));
    }

    public async Task<DocumentAnalysisResult> ApplyToEvaluationAsync(DocumentAnalysis analysis, int? claimCoverageId, int employeeId)
    {
        if (analysis.AnalysisType != AnalysisType)
        {
            return DocumentAnalysisResult.BadRequest("Only a repair estimate's lines can be added to the evaluation.");
        }
        if (analysis.Status != DocumentAnalysisStatus.Reviewed || analysis.ReviewOutcome != AnalysisReviewOutcome.Confirmed)
        {
            return DocumentAnalysisResult.BadRequest("Confirm the estimate on the Verification tab before adding its lines.");
        }
        // The ClaimSphere review and the AI review read the same estimate: its lines are added once.
        if (analysis.AppliedToEvaluationAt is not null
            || await _context.DocumentAnalyses.AnyAsync(a => a.ClaimDocumentId == analysis.ClaimDocumentId && a.AppliedToEvaluationAt != null))
        {
            return DocumentAnalysisResult.BadRequest("This estimate's lines were already added to the evaluation.");
        }

        var extraction = Extraction(analysis);
        if (extraction is null)
        {
            return DocumentAnalysisResult.BadRequest("This analysis has no readable lines.");
        }

        var result = await _evaluation.AddAnalyzedLinesAsync(analysis.Claim, claimCoverageId, analysis.Id,
            analysis.ClaimDocumentId, extraction.Lines, employeeId);
        if (!result.Success)
        {
            return DocumentAnalysisResult.BadRequest(result.ErrorMessage!);
        }

        analysis.AppliedToEvaluationAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return DocumentAnalysisResult.Ok(ToDto(analysis, analysis.ClaimDocument), result.Evaluation);
    }

    private static string DocumentLabel(string analysisType) => analysisType switch
    {
        DocumentReviewService.PoliceReportType => "police report",
        DocumentReviewService.PhotoType => "photo",
        _ => "estimate",
    };

    private static RepairEstimateExtraction? Extraction(DocumentAnalysis analysis) =>
        analysis.AnalysisType != AnalysisType || analysis.ExtractedJson is null ? null : JsonSerializer.Deserialize<RepairEstimateExtraction>(analysis.ExtractedJson, Json);

    private static List<ComparisonRow> Comparison(DocumentAnalysis analysis) =>
        analysis.ComparisonJson is null
            ? new List<ComparisonRow>()
            : JsonSerializer.Deserialize<List<ComparisonRow>>(analysis.ComparisonJson, Json) ?? new List<ComparisonRow>();

    private static DocumentAnalysisDto ToDto(DocumentAnalysis a, ClaimDocument document)
    {
        var comparison = Comparison(a);
        return new DocumentAnalysisDto(
            a.Id, a.ClaimDocumentId, document.FileName, a.Status, a.Provider, a.Model,
            Utc(a.RequestedAt), a.CompletedAt is null ? null : Utc(a.CompletedAt.Value), a.ErrorMessage,
            Extraction(a), comparison,
            a.Status == DocumentAnalysisStatus.Completed && comparison.All(r => r.Result != ComparisonResult.Mismatch),
            a.ReviewOutcome, a.ReviewNote, a.ReviewedAt is null ? null : Utc(a.ReviewedAt.Value),
            a.AppliedToEvaluationAt is null ? null : Utc(a.AppliedToEvaluationAt.Value));
    }

    // Stored as UTC; SQL Server returns it without a kind, so mark it for correct browser display.
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

public record DocumentAnalysisDto(
    int Id,
    int ClaimDocumentId,
    string FileName,
    DocumentAnalysisStatus Status,
    string Provider,
    string Model,
    DateTime RequestedAt,
    DateTime? CompletedAt,
    string? ErrorMessage,
    RepairEstimateExtraction? Extraction,
    List<ComparisonRow> Comparison,
    bool CanConfirm,
    AnalysisReviewOutcome? ReviewOutcome,
    string? ReviewNote,
    DateTime? ReviewedAt,
    DateTime? AppliedToEvaluationAt);

public record AnalysisHistoryRow(int Id, DocumentAnalysisStatus Status, string Provider, string Model, DateTime RequestedAt,
    AnalysisReviewOutcome? ReviewOutcome);

public record DocumentAnalysisHistoryDto(DocumentAnalysisDto? Latest, List<AnalysisHistoryRow> History);

public record ReviewAnalysisRequest(AnalysisReviewOutcome Outcome, string? Note);

public record ApplyAnalysisRequest(int? ClaimCoverageId);

public class DocumentAnalysisResult
{
    public bool Success { get; private init; }
    public string? ErrorMessage { get; private init; }
    public DocumentAnalysisDto? Analysis { get; private init; }
    public ClaimEvaluationResult? Evaluation { get; private init; }

    public static DocumentAnalysisResult Ok(DocumentAnalysisDto analysis, ClaimEvaluationResult? evaluation = null) =>
        new() { Success = true, Analysis = analysis, Evaluation = evaluation };
    public static DocumentAnalysisResult BadRequest(string message) => new() { Success = false, ErrorMessage = message };
}
