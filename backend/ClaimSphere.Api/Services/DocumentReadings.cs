using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// What was read from claim documents, one best reading per document: a confirmed review, then
// the latest ClaimSphere review, then the latest AI review, then what was read at upload. A
// photo's camera data comes from its ClaimSphere review and what it shows from its AI review.
// Used by the evidence check (B1) and the risk signals (B2).
public static class DocumentReadings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly ClaimDocumentType[] ReadableTypes =
        { ClaimDocumentType.RepairEstimate, ClaimDocumentType.PoliceReport, ClaimDocumentType.DamagePhoto };

    // Estimates, police reports and photos of these claims, newest first, with what was read.
    public static async Task<List<DocumentReading>> LoadAsync(ApplicationDbContext context, IReadOnlyCollection<int> claimIds,
        CancellationToken cancellationToken = default)
    {
        var documents = await context.ClaimDocuments.AsNoTracking()
            .Where(d => claimIds.Contains(d.ClaimId) && ReadableTypes.Contains(d.DocumentType))
            .OrderByDescending(d => d.UploadedAt).ThenByDescending(d => d.Id)
            .ToListAsync(cancellationToken);
        var analyses = await context.DocumentAnalyses.AsNoTracking()
            .Where(a => claimIds.Contains(a.ClaimId) && (a.Status == DocumentAnalysisStatus.Completed || a.Status == DocumentAnalysisStatus.Reviewed) && a.ExtractedJson != null
                && a.ReviewOutcome != AnalysisReviewOutcome.Rejected)
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);
        var byDocument = analyses.ToLookup(a => a.ClaimDocumentId);

        return documents.Select(d =>
        {
            var mine = byDocument[d.Id].ToList();
            var fromUpload = d.ReadStatus == DocumentAnalysisStatus.Completed && d.ReadCheck != DocumentReadCheck.NotThisKind ? d.ExtractedJson : null;
            var reading = new DocumentReading(d, Unread: d.ReadStatus is null && mine.Count == 0);
            switch (d.DocumentType)
            {
                case ClaimDocumentType.DamagePhoto:
                    var camera = Read<PhotoExtraction>(mine.FirstOrDefault(a => a.Provider == DocumentReviewService.CameraProvider)?.ExtractedJson ?? fromUpload);
                    var ai = Read<PhotoExtraction>((mine.FirstOrDefault(a => a.ReviewOutcome == AnalysisReviewOutcome.Confirmed && !DocumentReviewService.IsClaimSphere(a.Provider))
                        ?? mine.FirstOrDefault(a => !DocumentReviewService.IsClaimSphere(a.Provider)))?.ExtractedJson ?? fromUpload);
                    return camera is null && ai is null ? reading : reading with
                    {
                        Photo = new PhotoExtraction(ai?.ShowsVehicleDamage, ai?.DamagedArea, ai?.DamageDescription, ai?.Plate,
                            camera?.TakenAt, camera?.Latitude, camera?.Longitude, camera?.PlaceStreet, camera?.PlaceCity, camera?.PlaceState, camera?.PlaceZip,
                            new List<string>(), ai?.DamageKind),
                    };
                default:
                    var best = (mine.FirstOrDefault(a => a.ReviewOutcome == AnalysisReviewOutcome.Confirmed)
                        ?? mine.FirstOrDefault(a => DocumentReviewService.IsClaimSphere(a.Provider))
                        ?? mine.FirstOrDefault())?.ExtractedJson ?? fromUpload;
                    return d.DocumentType == ClaimDocumentType.RepairEstimate
                        ? reading with { Estimate = Read<RepairEstimateExtraction>(best) }
                        : reading with { Police = Read<PoliceReportExtraction>(best) };
            }
        }).ToList();
    }

    private static T? Read<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

// One document and its best reading. Unread: nothing has read it yet (uploaded before reading
// existed); a reading that failed was at least tried.
public record DocumentReading(ClaimDocument Document, bool Unread)
{
    public RepairEstimateExtraction? Estimate { get; init; }
    public PoliceReportExtraction? Police { get; init; }
    public PhotoExtraction? Photo { get; init; }
}
