using System.Security.Cryptography;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Intake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Ai;

// Smart intake: reads a customer's uploaded repair estimate or police report while the claim is
// still a draft, so the claim can be pre-filled. The AI only extracts what is printed; ClaimSphere
// validates the answer, and the customer checks every value before submitting.
public class DraftDocumentReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly AiProviderRegistry _providers;
    private readonly IAiTextService _ai;
    private readonly AiOptions _options;
    private readonly ILogger<DraftDocumentReader> _logger;
    private readonly IReverseGeocoder? _geocoder;
    private readonly IEstimateReader _estimates;

    // estimateReader: the C# or Python reader for repair estimates (stage 14); the C# reader when none is given.
    public DraftDocumentReader(ApplicationDbContext context, IFileStorage storage, AiProviderRegistry providers, IAiTextService ai,
        IOptions<AiOptions> options, ILogger<DraftDocumentReader> logger, IReverseGeocoder? geocoder = null,
        IEstimateReader? estimateReader = null)
    {
        _geocoder = geocoder;
        _estimates = estimateReader ?? new CSharpEstimateReader(ai);
        _context = context;
        _storage = storage;
        _providers = providers;
        _ai = ai;
        _options = options.Value;
        _logger = logger;
    }

    public static bool CanRead(ClaimDocumentType type) =>
        type is ClaimDocumentType.RepairEstimate or ClaimDocumentType.PoliceReport or ClaimDocumentType.DamagePhoto;

    private static string PromptVersionFor(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.RepairEstimate => DocumentAnalysisService.PromptVersion,
        ClaimDocumentType.DamagePhoto => PhotoPrompt.Version,
        _ => PoliceReportPrompt.Version,
    };

    // The document must already be checked as belonging to customerId's own draft.
    public async Task<DraftReadResult> ReadAsync(ClaimDraftDocument document, int customerId, CancellationToken cancellationToken = default)
    {
        if (!CanRead(document.DocumentType))
        {
            return DraftReadResult.BadRequest("Only repair estimates, police reports and damage photos can be read.");
        }

        await using var stream = await _storage.OpenReadAsync(document.StoragePath, cancellationToken);
        if (stream is null)
        {
            return DraftReadResult.BadRequest("This document's file is no longer available. Please upload it again.");
        }
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var fileHash = Convert.ToHexString(SHA256.HashData(bytes));

        // A layout ClaimSphere knows is read with plain rules: no AI call, no cost, no limit.
        if (_options.UseLayoutRules && await ReadByLayoutAsync(document.DocumentType, document.FileName, bytes, cancellationToken) is { } byLayout)
        {
            Record(document, LayoutReading.Provider, LayoutReading.Version, LayoutReading.Version, fileHash, byLayout, failure: null);
            await _context.SaveChangesAsync(cancellationToken);
            return DraftReadResult.Ok(ToDto(document));
        }

        var provider = _providers.Resolve(null, AiTasks.DocumentReading);
        if (provider is null)
        {
            return DraftReadResult.BadRequest("Reading documents isn't available right now. Please fill in the details yourself.");
        }
        var promptVersion = PromptVersionFor(document.DocumentType);

        // Already read: same file, model and instructions.
        if (document.ReadStatus == DocumentAnalysisStatus.Completed && document.FileHash == fileHash
            && document.ReadModel == provider.Model && document.ReadPromptVersion == promptVersion)
        {
            return DraftReadResult.Ok(ToDto(document));
        }

        // The same file was read before for this customer (e.g. uploaded again): reuse it, no AI call.
        var earlier = await _context.ClaimDraftDocuments.AsNoTracking()
            .Where(d => d.Id != document.Id && d.ClaimDraft.CustomerId == customerId && d.DocumentType == document.DocumentType
                && d.FileHash == fileHash && d.ReadModel == provider.Model && d.ReadPromptVersion == promptVersion
                && d.ReadStatus == DocumentAnalysisStatus.Completed)
            .OrderByDescending(d => d.ReadAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (earlier is not null)
        {
            Record(document, provider.Name, provider.Model, promptVersion, fileHash, earlier.ExtractedJson, failure: null);
            await _context.SaveChangesAsync(cancellationToken);
            return DraftReadResult.Ok(ToDto(document));
        }

        var since = DateTime.UtcNow.Date;
        var usedToday = await _context.AiUsageRecords.CountAsync(r => r.CustomerId == customerId && r.CreatedAt >= since, cancellationToken);
        if (usedToday >= _options.MaxDocumentReadsPerCustomerPerDay)
        {
            return DraftReadResult.TooMany("You've reached today's limit for reading documents. Please fill in the remaining details yourself.");
        }

        var (extractedJson, failure, _) = await RunAsync(document.DocumentType, document.FileName, document.Id, customerId, provider, bytes, cancellationToken);
        Record(document, provider.Name, provider.Model, promptVersion, fileHash, extractedJson, failure);
        await _context.SaveChangesAsync(cancellationToken);
        return DraftReadResult.Ok(ToDto(document));
    }

    // A document uploaded to an existing claim (A2): read it like a draft document (layout rules,
    // then AI) and record on it whether it is the kind it was uploaded as. AI trouble never fails
    // the upload: the result is then NotChecked. Null when the type isn't read at all (Other).
    public async Task<DocumentReadCheck?> ReadForClaimAsync(ClaimDocument document, int customerId, CancellationToken cancellationToken = default)
    {
        if (!CanRead(document.DocumentType))
        {
            return null;
        }

        await using var stream = await _storage.OpenReadAsync(document.StoragePath, cancellationToken);
        if (stream is null)
        {
            return RecordOnClaim(document, "none", "none", "none", "", null, "The file is no longer available.", DocumentReadCheck.NotChecked);
        }
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var fileHash = Convert.ToHexString(SHA256.HashData(bytes));

        if (_options.UseLayoutRules && await ReadByLayoutAsync(document.DocumentType, document.FileName, bytes, cancellationToken) is { } byLayout)
        {
            return RecordOnClaim(document, LayoutReading.Provider, LayoutReading.Version, LayoutReading.Version, fileHash, byLayout, null,
                DocumentReadCheck.Confirmed);
        }

        var provider = _providers.Resolve(null, AiTasks.DocumentReading);
        if (provider is null)
        {
            return RecordOnClaim(document, "none", "none", "none", fileHash, null, "No AI is set up to read documents.", DocumentReadCheck.NotChecked);
        }
        var promptVersion = PromptVersionFor(document.DocumentType);

        // The same file was read before on one of this customer's claims: reuse it, no AI call.
        var earlier = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.Id != document.Id && d.Claim.CustomerId == customerId && d.FileHash == fileHash
                && d.ReadModel == provider.Model && d.ReadPromptVersion == promptVersion && d.ReadStatus == DocumentAnalysisStatus.Completed)
            .OrderByDescending(d => d.ReadAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (earlier is not null)
        {
            return RecordOnClaim(document, provider.Name, provider.Model, promptVersion, fileHash, earlier.ExtractedJson, null,
                CheckFor(document.DocumentType, earlier.ExtractedJson!));
        }

        var since = DateTime.UtcNow.Date;
        var usedToday = await _context.AiUsageRecords.CountAsync(r => r.CustomerId == customerId && r.CreatedAt >= since, cancellationToken);
        if (usedToday >= _options.MaxDocumentReadsPerCustomerPerDay)
        {
            return RecordOnClaim(document, provider.Name, provider.Model, promptVersion, fileHash, null, "Today's reading limit was reached.",
                DocumentReadCheck.NotChecked);
        }

        var (json, failure, notThisKind) = await RunAsync(document.DocumentType, document.FileName, document.Id, customerId, provider, bytes, cancellationToken);
        var check = json is not null ? CheckFor(document.DocumentType, json) : notThisKind ? DocumentReadCheck.NotThisKind : DocumentReadCheck.NotChecked;
        return RecordOnClaim(document, provider.Name, provider.Model, promptVersion, fileHash, json, failure, check);
    }

    // A photo counts as a damage photo when the AI saw vehicle damage; read text documents count
    // as soon as the key facts were found.
    private static DocumentReadCheck CheckFor(ClaimDocumentType type, string json)
    {
        if (type != ClaimDocumentType.DamagePhoto)
        {
            return DocumentReadCheck.Confirmed;
        }

        return JsonSerializer.Deserialize<PhotoExtraction>(json, Json)?.ShowsVehicleDamage switch
        {
            true => DocumentReadCheck.Confirmed,
            false => DocumentReadCheck.NotThisKind,
            _ => DocumentReadCheck.NotChecked,
        };
    }

    private static DocumentReadCheck RecordOnClaim(ClaimDocument document, string providerName, string model, string promptVersion,
        string fileHash, string? extractedJson, string? failure, DocumentReadCheck check)
    {
        document.ReadStatus = extractedJson is not null ? DocumentAnalysisStatus.Completed : DocumentAnalysisStatus.Failed;
        document.ReadCheck = check;
        document.ExtractedJson = extractedJson;
        document.ReadError = failure;
        document.ReadProvider = providerName;
        document.ReadModel = model;
        document.ReadPromptVersion = promptVersion;
        document.FileHash = fileHash;
        document.ReadAt = DateTime.UtcNow;
        return check;
    }

    // Returns the validated extraction as JSON, or a safe reason the customer can read. NotThisKind
    // is true when the AI answered but found none of the key facts (not that kind of document).
    private async Task<(string? Json, string? Failure, bool NotThisKind)> RunAsync(ClaimDocumentType type, string fileName, int logId,
        int? customerId, ResolvedAiProvider provider, byte[] bytes, CancellationToken cancellationToken)
    {
        if (type == ClaimDocumentType.DamagePhoto)
        {
            var (photoJson, photoFailure) = await ReadPhotoAsync(fileName, logId, customerId, provider, bytes, cancellationToken);
            return (photoJson, photoFailure, false);
        }

        var isEstimate = type == ClaimDocumentType.RepairEstimate;
        var label = isEstimate ? "Repair estimate" : "Police report";
        const string unavailable = "Reading documents isn't available right now. Please fill in the details yourself.";
        const string noText = "We couldn't read the text in this PDF (it may be a scanned page). Please fill in the details yourself.";

        string answer;
        if (isEstimate)
        {
            // The C# or Python reader (stage 14) asks the AI; the answer is checked below either way.
            EstimateAiAnswer estimate;
            try
            {
                estimate = await _estimates.AskAiAsync(fileName, bytes, provider, _providers.TimeoutFor(AiTasks.DocumentReading), cancellationToken);
            }
            catch (AiUnavailableException ex)
            {
                CountUsage(customerId);
                _logger.LogWarning("Draft document {DocumentId} could not be read: {Reason}", logId, ex.Message);
                return (null, unavailable, false);
            }
            if (estimate.PdfHasNoText)
            {
                return (null, noText, false);
            }

            // Counted only when the AI is actually called on the customer's behalf.
            CountUsage(customerId);
            answer = estimate.Json!;
        }
        else
        {
            AiRequest request;
            if (EstimateContent.IsImage(fileName))
            {
                request = new AiRequest(provider, PoliceReportPrompt.System, $"The {label.ToLowerInvariant()} is in the attached image.",
                    _providers.TimeoutFor(AiTasks.DocumentReading), new[] { EstimateContent.ImageDataUrl(bytes, fileName) },
                    PoliceReportPrompt.Schema, 1500);
            }
            else
            {
                var text = EstimateContent.ExtractPdfText(bytes);
                if (text is null)
                {
                    return (null, noText, false);
                }

                request = new AiRequest(provider, PoliceReportPrompt.System, $"{label} text:\n{text}",
                    _providers.TimeoutFor(AiTasks.DocumentReading), JsonSchema: PoliceReportPrompt.Schema, MaxTokens: 1500);
            }

            // Counted only when the AI is actually called on the customer's behalf.
            CountUsage(customerId);
            try
            {
                answer = await _ai.CompleteJsonAsync(request, cancellationToken);
            }
            catch (AiUnavailableException ex)
            {
                _logger.LogWarning("Draft document {DocumentId} could not be read: {Reason}", logId, ex.Message);
                return (null, unavailable, false);
            }
        }

        object? extraction = isEstimate ? EstimateExtractionParser.Parse(answer) : PoliceReportParser.Parse(answer);
        if (extraction is null)
        {
            // Server log only (never shown to users): helps tune the prompt when a model misbehaves.
            _logger.LogWarning("Unusable {Label} reading from {Model}: {Answer}", label, provider.Model,
                answer.Length > 1500 ? answer[..1500] : answer);
            return (null, $"We couldn't read this {label.ToLowerInvariant()}. Please fill in the details yourself.", true);
        }

        return (JsonSerializer.Serialize(extraction, extraction.GetType(), Json), null, false);
    }

    // A photo: the camera's own data (plain code) plus what the AI sees. Either half is enough;
    // a photo with neither readable fails with a customer-safe message.
    private async Task<(string? Json, string? Failure)> ReadPhotoAsync(string fileName, int logId, int? customerId, ResolvedAiProvider provider,
        byte[] bytes, CancellationToken cancellationToken)
    {
        if (!EstimateContent.IsImage(fileName))
        {
            return (null, "Damage photos must be JPG or PNG images.");
        }

        var warnings = new List<string>();
        var (metadata, place) = await ReadCameraDataAsync(bytes, cancellationToken);
        if (metadata is null)
        {
            warnings.Add("The photo has no date or location stored (e.g. a screenshot or an edited copy).");
        }

        CountUsage(customerId);
        (bool? ShowsDamage, string? Area, string? Description, string? Plate, string? Kind)? seen = null;
        try
        {
            var answer = await _ai.CompleteJsonAsync(new AiRequest(provider, PhotoPrompt.System, "Look at the attached photo.",
                _providers.TimeoutFor(AiTasks.DocumentReading), new[] { EstimateContent.ImageDataUrl(bytes, fileName) },
                PhotoPrompt.Schema, 400), cancellationToken);
            seen = PhotoParser.Parse(answer);
            if (seen is null)
            {
                _logger.LogWarning("Unusable photo reading from {Model}: {Answer}", provider.Model, answer.Length > 500 ? answer[..500] : answer);
            }
        }
        catch (AiUnavailableException ex)
        {
            _logger.LogWarning("Draft photo {DocumentId} could not be read: {Reason}", logId, ex.Message);
        }

        if (seen is null)
        {
            if (metadata is null)
            {
                return (null, "We couldn't read this photo. You can still submit it; please answer the questions yourself.");
            }
            warnings.Add("The damage in this photo couldn't be read.");
        }

        return (JsonSerializer.Serialize(Photo(seen, metadata, place, warnings), Json), null);
    }

    // The camera's own date and GPS (plain code, no AI), with the place the GPS points to.
    private async Task<(PhotoMetadata? Metadata, AddressSuggestion? Place)> ReadCameraDataAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        var metadata = PhotoMetadataReader.Read(bytes);
        AddressSuggestion? place = null;
        if (metadata is { Latitude: { } lat, Longitude: { } lon } && _geocoder is not null)
        {
            place = await _geocoder.ReverseAsync(lat, lon, cancellationToken);
        }
        return (metadata, place);
    }

    private static PhotoExtraction Photo((bool? ShowsDamage, string? Area, string? Description, string? Plate, string? Kind)? seen, PhotoMetadata? metadata,
        AddressSuggestion? place, List<string> warnings) => new(
            seen?.ShowsDamage, seen?.Area, seen?.Description, seen?.Plate,
            metadata?.TakenAt?.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            metadata?.Latitude, metadata?.Longitude,
            string.IsNullOrWhiteSpace(place?.Street) ? null : place.Street,
            string.IsNullOrWhiteSpace(place?.City) ? null : place.City,
            UsStates.ToCode(place?.State),
            place?.Zip is { } zip && System.Text.RegularExpressions.Regex.IsMatch(zip, @"^\d{5}") ? zip[..5] : null,
            warnings,
            seen?.Kind);

    private void CountUsage(int? customerId)
    {
        if (customerId is { } id)
        {
            _context.AiUsageRecords.Add(new AiUsageRecord { CustomerId = id, Task = AiTasks.DocumentReading });
        }
    }

    // An adjuster's AI review of a claim document (A2b): always the AI, never layout rules, and
    // not counted toward the customer's daily limit. Returns the extraction as JSON or a reason.
    public async Task<(string? Json, string? Failure)> ReviewWithAiAsync(ClaimDocument document, ResolvedAiProvider provider, byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        var (json, failure, _) = await RunAsync(document.DocumentType, document.FileName, document.Id, customerId: null, provider, bytes, cancellationToken);
        if (json is not null && document.DocumentType == ClaimDocumentType.DamagePhoto
            && JsonSerializer.Deserialize<PhotoExtraction>(json, Json) is { ShowsVehicleDamage: null, DamagedArea: null })
        {
            return (null, "The AI couldn't see what this photo shows.");
        }
        return (json, json is null ? failure ?? "The AI's answer could not be used." : null);
    }

    // The ClaimSphere review of a photo: its camera date and place only. Never fails; a photo
    // without camera data gives empty values.
    public async Task<string> ReadCameraOnlyAsync(byte[] bytes, CancellationToken cancellationToken = default)
    {
        var (metadata, place) = await ReadCameraDataAsync(bytes, cancellationToken);
        var warnings = metadata is null ? new List<string> { "The photo has no date or location stored (e.g. a screenshot or an edited copy)." } : new List<string>();
        return JsonSerializer.Serialize(Photo(null, metadata, place, warnings), Json);
    }

    // Repair estimates go through the C# or Python reader (stage 14); police reports are read here.
    private async Task<string?> ReadByLayoutAsync(ClaimDocumentType type, string fileName, byte[] bytes, CancellationToken cancellationToken)
    {
        if (type != ClaimDocumentType.RepairEstimate)
        {
            return ReadByLayout(type, fileName, bytes);
        }

        var extraction = await _estimates.ReadLayoutAsync(fileName, bytes, cancellationToken);
        return extraction is null ? null : JsonSerializer.Serialize(extraction, Json);
    }

    // The validated extraction as JSON when the PDF is a known estimate or police report layout.
    internal static string? ReadByLayout(ClaimDocumentType type, string fileName, byte[] bytes)
    {
        if (EstimateContent.IsImage(fileName) || type is not (ClaimDocumentType.RepairEstimate or ClaimDocumentType.PoliceReport))
        {
            return null;
        }

        var text = EstimateContent.ExtractPdfText(bytes);
        object? extraction = text is null ? null
            : type == ClaimDocumentType.RepairEstimate ? LayoutReading.ReadEstimate(text) : LayoutReading.ReadPoliceReport(text);
        return extraction is null ? null : JsonSerializer.Serialize(extraction, extraction.GetType(), Json);
    }

    private static void Record(ClaimDraftDocument document, string providerName, string model, string promptVersion, string fileHash,
        string? extractedJson, string? failure)
    {
        document.ReadStatus = failure is null ? DocumentAnalysisStatus.Completed : DocumentAnalysisStatus.Failed;
        document.ExtractedJson = failure is null ? extractedJson : null;
        document.ReadError = failure;
        document.ReadProvider = providerName;
        document.ReadModel = model;
        document.ReadPromptVersion = promptVersion;
        document.FileHash = fileHash;
        document.ReadAt = DateTime.UtcNow;
    }

    public static DraftDocumentReadingDto ToDto(ClaimDraftDocument document)
    {
        RepairEstimateExtraction? estimate = null;
        PoliceReportExtraction? policeReport = null;
        PhotoExtraction? photo = null;
        if (document.ReadStatus == DocumentAnalysisStatus.Completed && document.ExtractedJson is not null)
        {
            switch (document.DocumentType)
            {
                case ClaimDocumentType.RepairEstimate:
                    estimate = JsonSerializer.Deserialize<RepairEstimateExtraction>(document.ExtractedJson, Json);
                    break;
                case ClaimDocumentType.DamagePhoto:
                    photo = JsonSerializer.Deserialize<PhotoExtraction>(document.ExtractedJson, Json);
                    break;
                default:
                    policeReport = JsonSerializer.Deserialize<PoliceReportExtraction>(document.ExtractedJson, Json);
                    break;
            }
        }

        return new DraftDocumentReadingDto(document.Id, document.DocumentType, document.ReadStatus, estimate, policeReport, document.ReadError, photo);
    }
}

// What the customer's wizard receives: the validated reading, never the provider, model or file hash.
public record DraftDocumentReadingDto(
    int DocumentId,
    ClaimDocumentType DocumentType,
    DocumentAnalysisStatus? Status,
    RepairEstimateExtraction? Estimate,
    PoliceReportExtraction? PoliceReport,
    string? Error,
    PhotoExtraction? Photo = null);

public enum DraftReadOutcome
{
    Ok,
    BadRequest,
    TooMany
}

public record DraftReadResult(DraftReadOutcome Outcome, DraftDocumentReadingDto? Reading, string? Error)
{
    public static DraftReadResult Ok(DraftDocumentReadingDto reading) => new(DraftReadOutcome.Ok, reading, null);
    public static DraftReadResult BadRequest(string error) => new(DraftReadOutcome.BadRequest, null, error);
    public static DraftReadResult TooMany(string error) => new(DraftReadOutcome.TooMany, null, error);
}
