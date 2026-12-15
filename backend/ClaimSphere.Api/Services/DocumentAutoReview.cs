using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// Documents reviewed automatically (B1c): each estimate, police report and photo is read twice,
// by ClaimSphere's rules and by the AI. When the readings agree (or ClaimSphere's rules read it
// alone) and neither the evidence check nor a high risk signal points at it, ClaimSphere marks it
// reviewed. Otherwise it needs the adjuster, with the reason. A document the adjuster reviewed or
// flagged is never changed; one reviewed automatically goes back to pending if something later
// points at it.
public class DocumentAutoReview
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly EvidenceCheckService _evidence;
    private readonly RiskSignalService _risk;

    public DocumentAutoReview(ApplicationDbContext context, EvidenceCheckService evidence, RiskSignalService risk)
    {
        _context = context;
        _evidence = evidence;
        _risk = risk;
    }

    public async Task<List<DocumentState>> RunAsync(int claimId, CancellationToken cancellationToken = default)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claimId, CarOnlyFeatures.DocumentReviews, cancellationToken);
        var claim = await _context.Claims.AsNoTracking().FirstAsync(c => c.Id == claimId, cancellationToken);
        var documents = await _context.ClaimDocuments.Where(d => d.ClaimId == claimId).OrderBy(d => d.UploadedAt).ToListAsync(cancellationToken);
        var analyses = await _context.DocumentAnalyses
            .Where(a => a.ClaimId == claimId && (a.Status == DocumentAnalysisStatus.Completed || a.Status == DocumentAnalysisStatus.Reviewed) && a.ExtractedJson != null && a.ReviewOutcome != AnalysisReviewOutcome.Rejected)
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

        // What points at a document: an open evidence finding, or a high risk signal.
        var pointers = new Dictionary<int, string>();
        if (documents.Any(d => DocumentReadings.ReadableTypes.Contains(d.DocumentType)))
        {
            var evidence = await _evidence.GetAsync(claimId, cancellationToken);
            foreach (var f in evidence.Findings.Where(f => f.Current && !f.Minor && f.Resolution is null))
            {
                foreach (var id in f.DocumentIds) pointers.TryAdd(id, $"The evidence check points at it: “{f.Title}”");
            }
            var risk = await _risk.GetAsync(claimId, cancellationToken);
            foreach (var s in risk.Signals.Where(s => s.Strength == RiskStrength.High))
            {
                foreach (var id in s.DocumentIds) pointers.TryAdd(id, $"A high risk signal points at it: “{s.Title}”");
            }
        }

        var open = claim.Status is ClaimStatus.New or ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired;
        var states = new List<DocumentState>();
        foreach (var document in documents)
        {
            var mine = analyses.Where(a => a.ClaimDocumentId == document.Id).ToList();
            var claimSphere = mine.FirstOrDefault(a => DocumentReviewService.IsClaimSphere(a.Provider));
            var ai = mine.FirstOrDefault(a => !DocumentReviewService.IsClaimSphere(a.Provider));
            var readings = Readings(document.DocumentType, claimSphere?.ExtractedJson, ai?.ExtractedJson);
            var reason = Reason(document, claimSphere, ai, readings)
                ?? DiffersFromClaim(claimSphere, ai)
                ?? (pointers.TryGetValue(document.Id, out var p) ? p : null);

            if (open)
            {
                if (reason is null && document.ReviewStatus == DocumentReviewStatus.PendingReview)
                {
                    (document.ReviewStatus, document.ReviewedAutomatically, document.ReviewedAt, document.ReviewedByEmployeeId, document.ReviewNote) =
                        (DocumentReviewStatus.Reviewed, true, DateTime.UtcNow, null, null);
                    // An estimate's agreed reading is confirmed too, so its lines can go to the evaluation.
                    if (document.DocumentType == ClaimDocumentType.RepairEstimate && (claimSphere ?? ai) is { ReviewOutcome: null } trusted)
                    {
                        (trusted.Status, trusted.ReviewOutcome, trusted.ReviewedAt, trusted.ReviewedByEmployeeId, trusted.ReviewNote) =
                            (DocumentAnalysisStatus.Reviewed, AnalysisReviewOutcome.Confirmed, DateTime.UtcNow, null, "Confirmed automatically: the readings agree");
                    }
                }
                else if (reason is not null && document.ReviewedAutomatically && document.ReviewStatus == DocumentReviewStatus.Reviewed)
                {
                    (document.ReviewStatus, document.ReviewedAutomatically, document.ReviewedAt) = (DocumentReviewStatus.PendingReview, false, null);
                    foreach (var auto in mine.Where(a => a.ReviewOutcome == AnalysisReviewOutcome.Confirmed && a.ReviewedByEmployeeId is null && a.AppliedToEvaluationAt is null))
                    {
                        (auto.Status, auto.ReviewOutcome, auto.ReviewedAt, auto.ReviewNote) = (DocumentAnalysisStatus.Completed, null, null, null);
                    }
                }
            }

            states.Add(new DocumentState(document.Id, document.ReviewedAutomatically, document.ReviewStatus == DocumentReviewStatus.PendingReview ? reason : null,
                readings, claimSphere?.Id, ai?.Id));
        }

        if (_context.ChangeTracker.HasChanges())
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        return states;
    }

    // Why the document can't be reviewed automatically, from its readings alone; null when it can.
    private static string? Reason(ClaimDocument document, DocumentAnalysis? claimSphere, DocumentAnalysis? ai, List<ReadingRow> readings)
    {
        switch (document.DocumentType)
        {
            case ClaimDocumentType.RepairEstimate or ClaimDocumentType.PoliceReport:
                if (claimSphere is null && ai is null)
                {
                    return document.ReadStatus == DocumentAnalysisStatus.Failed ? "It couldn't be read automatically" : "It hasn't been read yet";
                }
                var differ = readings.Where(r => r.Agree == false).Select(r => r.Field).ToList();
                if (differ.Count > 0) return $"The two readings disagree on: {string.Join(", ", differ)}";
                return claimSphere is null ? "Only the AI read it: check its reading once" : null;
            case ClaimDocumentType.DamagePhoto:
                var seen = Read<PhotoExtraction>(ai?.ExtractedJson);
                if (seen is null || (seen.ShowsVehicleDamage is null && seen.DamagedArea is null))
                {
                    return "Nobody has seen what the photo shows yet (no AI reading)";
                }
                return seen.ShowsVehicleDamage == false ? "The AI saw no vehicle damage in it" : null;
            default:
                return "ClaimSphere doesn't read this kind of document";
        }
    }

    // A reading that differs from what ClaimSphere holds (customer, policy, vehicle...) is never
    // reviewed automatically.
    private static string? DiffersFromClaim(params DocumentAnalysis?[] readings)
    {
        var fields = readings.Where(a => a?.ComparisonJson is not null)
            .SelectMany(a => JsonSerializer.Deserialize<List<ComparisonRow>>(a!.ComparisonJson!, Json) ?? new List<ComparisonRow>())
            .Where(r => r.Result == ComparisonResult.Mismatch)
            .Select(r => r.Field).Distinct().ToList();
        return fields.Count == 0 ? null : $"It differs from the claim on: {string.Join(", ", fields)}";
    }

    // The two readings side by side, field by field.
    public static List<ReadingRow> Readings(ClaimDocumentType type, string? claimSphereJson, string? aiJson)
    {
        var rows = new List<ReadingRow>();
        void Add(string field, string? cs, string? ai, bool compare = true) =>
            rows.Add(new ReadingRow(field, cs, ai, !compare || cs is null || ai is null ? null : Normalize(cs) == Normalize(ai)));

        switch (type)
        {
            case ClaimDocumentType.RepairEstimate:
            {
                var cs = Read<RepairEstimateExtraction>(claimSphereJson);
                var ai = Read<RepairEstimateExtraction>(aiJson);
                Add("Shop", cs?.ShopName, ai?.ShopName, compare: false);
                Add("VIN", cs?.Vin, ai?.Vin);
                Add("Date of loss", Day(cs?.DateOfLoss), Day(ai?.DateOfLoss));
                Add("Point of impact", cs?.PointOfImpact, ai?.PointOfImpact, compare: false);
                Add("Type of loss", cs?.TypeOfLoss, ai?.TypeOfLoss, compare: false);
                Add("Repair lines", cs is null ? null : $"{cs.Lines.Count}", ai is null ? null : $"{ai.Lines.Count}");
                Add("Total", Money(cs?.Total), Money(ai?.Total));
                break;
            }
            case ClaimDocumentType.PoliceReport:
            {
                var cs = Read<PoliceReportExtraction>(claimSphereJson);
                var ai = Read<PoliceReportExtraction>(aiJson);
                Add("Report", cs?.ReportNumber, ai?.ReportNumber);
                Add("Date", Day(cs?.Date), Day(ai?.Date));
                Add("Time", cs?.Time, ai?.Time);
                Add("Town", Join(cs?.City, cs?.Zip), Join(ai?.City, ai?.Zip), compare: false);
                Add("Crash type", cs?.CrashType, ai?.CrashType, compare: false);
                Add("VIN", cs?.Vin, ai?.Vin);
                Add("Injuries", YesNo(cs?.Injuries), YesNo(ai?.Injuries));
                break;
            }
            case ClaimDocumentType.DamagePhoto:
            {
                var camera = Read<PhotoExtraction>(claimSphereJson);
                var ai = Read<PhotoExtraction>(aiJson);
                Add("Taken", Taken(camera?.TakenAt), null);
                Add("Place", Join(camera?.PlaceCity, camera?.PlaceZip), null);
                Add("What it shows", null, ai is null ? null : Join(ai.DamageDescription, ai.DamageKind is null ? null : $"{ai.DamageKind.ToLowerInvariant()} damage"));
                Add("Damaged area", null, ai?.DamagedArea);
                Add("Plate", null, ai?.Plate);
                break;
            }
        }
        return rows.Where(r => r.ClaimSphere is not null || r.Ai is not null).ToList();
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

    private static string? Day(string? iso) =>
        DateOnly.TryParseExact(iso ?? "", "yyyy-MM-dd", Us, DateTimeStyles.None, out var d) ? d.ToString("d MMM yyyy", Us) : iso;
    private static string? Taken(string? iso) =>
        DateTime.TryParseExact(iso ?? "", "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var t) ? t.ToString("d MMM yyyy, h:mm tt", Us) : null;
    private static string? Money(decimal? amount) => amount?.ToString("C2", Us);
    private static string? YesNo(bool? value) => value is null ? null : value.Value ? "Yes" : "None";
    private static string? Join(string? a, string? b)
    {
        var text = string.Join(" · ", new[] { a, b }.Where(v => !string.IsNullOrWhiteSpace(v)));
        return text.Length == 0 ? null : text;
    }
    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();
}

// Agree: null when only one reading has the field, or it isn't compared (wording differs by nature).
public record ReadingRow(string Field, string? ClaimSphere, string? Ai, bool? Agree);

// NeedsReview: why the adjuster should look, while the document is still pending; null otherwise.
public record DocumentState(int ClaimDocumentId, bool ReviewedAutomatically, string? NeedsReview, List<ReadingRow> Readings,
    int? ClaimSphereReviewId, int? AiReviewId);
