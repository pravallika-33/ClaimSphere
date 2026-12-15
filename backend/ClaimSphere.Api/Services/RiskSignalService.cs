using System.Collections.Concurrent;
using System.Security.Cryptography;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Fraud;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// Gathers what the risk signals (B2) need: this claim's documents and what was read from them,
// every other claim with theirs, the customer's earlier evidence findings and type corrections,
// and whether an unknown repair shop is on the map. Then runs RiskSignals.
public class RiskSignalService
{
    // Shop lookups are kept for a day: shops don't appear or vanish by the hour.
    private static readonly ConcurrentDictionary<string, (bool? Found, DateTime At)> ShopCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly IBusinessFinder? _businesses;

    private readonly RiskOptions _options;

    public RiskSignalService(ApplicationDbContext context, IFileStorage storage, IBusinessFinder? businesses = null,
        Microsoft.Extensions.Options.IOptions<RiskOptions>? options = null)
    {
        _options = options?.Value ?? new RiskOptions();
        _context = context;
        _storage = storage;
        _businesses = businesses;
    }

    public async Task<RiskSignalsResult> GetAsync(int claimId, CancellationToken cancellationToken = default)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claimId, CarOnlyFeatures.RiskChecks, cancellationToken);
        var claim = await _context.Claims.AsNoTracking()
            .Include(c => c.Policy).Include(c => c.Auto!.Vehicle).Include(c => c.PendingDocuments)
            .FirstAsync(c => c.Id == claimId, cancellationToken);
        var others = await _context.Claims.AsNoTracking()
            .Where(c => c.Id != claimId && CarOnlyFeatures.AutoProducts.Contains(c.Policy.ProductLine))
            .Select(c => new { c.Id, c.ClaimNumber, c.CustomerId, c.Status, c.IncidentDate, Vin = c.Auto!.Vehicle.VIN })
            .ToListAsync(cancellationToken);

        await FillMissingHashesAsync(cancellationToken);
        var allIds = others.Select(o => o.Id).Append(claimId).ToList();
        var readings = await DocumentReadings.LoadAsync(_context, allIds, cancellationToken);
        var overages = await ClaimFeatures.BenchmarkOveragesAsync(_context, cancellationToken);

        RiskDocument ToRisk(DocumentReading r) => new(r.Document.Id, r.Document.DocumentType, r.Document.FileName, r.Document.FileHash)
        {
            Estimate = r.Estimate, Police = r.Police, Photo = r.Photo, PerceptualHash = r.Document.PerceptualHash,
        };

        var mine = new List<RiskDocument>();
        foreach (var reading in readings.Where(r => r.Document.ClaimId == claimId))
        {
            var doc = ToRisk(reading);
            if (reading.Document.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                doc = doc with { Pdf = await PdfInfoAsync(reading.Document.StoragePath, cancellationToken) };
            }
            mine.Add(doc);
        }
        var byClaim = readings.Where(r => r.Document.ClaimId != claimId).ToLookup(r => r.Document.ClaimId);
        var otherClaims = others.Select(o => new RiskClaim(o.Id, o.ClaimNumber, o.CustomerId, o.Status, o.IncidentDate, o.Vin,
            byClaim[o.Id].Select(ToRisk).ToList()) { BenchmarkOverage = overages.TryGetValue(o.Id, out var x) ? x : null }).ToList();

        var customerClaims = others.Where(o => o.CustomerId == claim.CustomerId).Select(o => o.Id).ToList();
        var unresolved = await _context.ClaimEvidenceFindings.AsNoTracking()
            .Where(f => customerClaims.Contains(f.ClaimId) && f.Outcome == EvidenceOutcome.NotResolved)
            .Select(f => new RiskEarlierFinding(f.Claim.ClaimNumber, f.FindingKey, f.Title, f.Note,
                f.ClosedByEmployee == null ? null : f.ClosedByEmployee.FirstName + " " + f.ClosedByEmployee.LastName))
            .ToListAsync(cancellationToken);
        var corrections = (await _context.ClaimIncidentTypeCorrections.AsNoTracking()
                .Where(c => customerClaims.Contains(c.ClaimId) && c.CustomerVersionPaysMore > 0)
                .Select(c => new { c.Claim.ClaimNumber, c.FromType, c.ToType, c.CustomerVersionPaysMore })
                .ToListAsync(cancellationToken))
            .Select(c => new RiskEarlierCorrection(c.ClaimNumber, EvidenceCheck.Words(c.FromType), EvidenceCheck.Words(c.ToType), c.CustomerVersionPaysMore!.Value))
            .ToList();

        var coveredFrom = await _context.PolicyVehicles.AsNoTracking()
            .Where(pv => pv.PolicyId == claim.PolicyId && pv.VehicleId == claim.Auto!.VehicleId).Select(pv => pv.CoveredFrom).FirstOrDefaultAsync(cancellationToken);
        var input = new RiskInputs(claim, mine, otherClaims, claim.PendingDocuments.ToList(), unresolved, corrections, DateTime.UtcNow)
        {
            VehicleCoveredFrom = coveredFrom,
        };
        var shop = mine.Select(d => d.Estimate?.ShopName).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        if (shop is not null && !_options.KnownShops.Any(k => SameShop(k, shop))
            && !otherClaims.Any(o => o.Documents.Any(d => SameShop(d.Estimate?.ShopName, shop))))
        {
            input = input with { ShopFoundOnMap = await ShopExistsAsync(shop, cancellationToken) };
        }

        // Across all claims: linked customers (graph), how unusual (Isolation Forest), and what
        // closed investigations taught the model.
        var graph = otherClaims.Select(o => new ClaimGraph.GraphClaim(o.Id, o.Number, o.CustomerId, GraphLinks(o.VehicleVin, o.Documents)))
            .Append(new ClaimGraph.GraphClaim(claim.Id, claim.ClaimNumber, claim.CustomerId, GraphLinks(claim.Auto!.Vehicle.VIN, mine)))
            .ToList();
        var features = await ClaimFeatures.LoadAsync(_context, cancellationToken);
        var model = await new FraudModel(_context, _storage).LoadAsync(cancellationToken);
        var myFeatures = features.FirstOrDefault(f => f.ClaimId == claimId)?.Values;
        input = input with
        {
            Ring = ClaimGraph.RingFor(claim.Id, graph),
            Anomaly = AnomalyCheck.Run(claim.Id, features),
            Learned = model is not null && myFeatures is not null ? FraudModel.Score(model, myFeatures) : null,
        };

        return new RiskSignalsResult(RiskSignals.Run(input), RiskSignals.Checks);
    }

    // What joins claims in the graph: the car, a repair shop outside the network, the other driver.
    private List<ClaimGraph.GraphLink> GraphLinks(string? vehicleVin, List<RiskDocument> documents)
    {
        var links = new List<ClaimGraph.GraphLink>();
        foreach (var vin in documents.SelectMany(d => new[] { d.Estimate?.Vin, d.Police?.Vin }).Append(vehicleVin))
        {
            var key = Key(vin);
            if (key.Length >= 11) links.Add(new("car", key, $"VIN {vin!.Trim().ToUpperInvariant()}"));
        }
        foreach (var shop in documents.Select(d => d.Estimate?.ShopName).Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            if (!_options.KnownShops.Any(k => SameShop(k, shop))) links.Add(new("repair shop", Key(shop), shop!.Trim()));
        }
        foreach (var party in documents.Select(d => d.Police?.OtherParty).Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var key = Key(party);
            if (key.Length >= 12) links.Add(new("other driver", key, party!.Trim()));
        }
        return links.DistinctBy(l => (l.Kind, l.Key)).ToList();
    }

    private static string Key(string? value) => value is null ? "" : new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    // Seeded and older documents may have no fingerprint yet; it's worked out once and kept.
    private async Task FillMissingHashesAsync(CancellationToken cancellationToken)
    {
        var missing = await _context.ClaimDocuments
            .Where(d => (d.FileHash == null && DocumentReadings.ReadableTypes.Contains(d.DocumentType))
                || (d.DocumentType == ClaimDocumentType.DamagePhoto && (d.PerceptualHash == null || !d.PerceptualHash.StartsWith(PhotoHash.Version))))
            .ToListAsync(cancellationToken);
        foreach (var document in missing)
        {
            await using var stream = await _storage.OpenReadAsync(document.StoragePath, cancellationToken);
            if (stream is null) continue;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();
            document.FileHash ??= Convert.ToHexString(SHA256.HashData(bytes));
            if (document.DocumentType == ClaimDocumentType.DamagePhoto && !PhotoHash.IsCurrent(document.PerceptualHash))
            {
                // "p1:none" when it isn't a picture ClaimSphere can read, so it isn't tried again.
                document.PerceptualHash = SafeHash(bytes) ?? PhotoHash.Version + "none";
            }
        }
        if (missing.Count > 0)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    private static string? SafeHash(byte[] bytes)
    {
        try
        {
            return PhotoHash.Compute(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Who made the PDF, with what, and when it was last changed.
    private async Task<RiskPdf?> PdfInfoAsync(string storagePath, CancellationToken cancellationToken)
    {
        await using var stream = await _storage.OpenReadAsync(storagePath, cancellationToken);
        if (stream is null) return null;
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        try
        {
            var bytes = buffer.ToArray();
            using var pdf = PdfDocument.Open(bytes);
            var info = pdf.Information;
            var (oddAmount, oddFont, usualFont) = OddAmountFont(pdf);
            return new RiskPdf(Clean(info.Creator), Clean(info.Producer),
                info.GetCreatedDateTimeOffset()?.UtcDateTime, info.GetModifiedDateTimeOffset()?.UtcDateTime)
            {
                Saves = Math.Max(1, CountSaves(bytes)), OddAmount = oddAmount, OddFont = oddFont, UsualFont = usualFont,
            };
        }
        catch (Exception)
        {
            return null; // not a readable PDF: nothing to say about its history
        }
    }

    // Each save of a PDF ends with an end-of-file marker; a document saved again after it was
    // made (an "incremental update") has more than one.
    public static int CountSaves(byte[] pdf)
    {
        var marker = Encoding.ASCII.GetBytes("%%EOF");
        var count = 0;
        for (var i = pdf.AsSpan().IndexOf(marker); i >= 0;)
        {
            count++;
            var next = pdf.AsSpan(i + marker.Length).IndexOf(marker);
            i = next < 0 ? -1 : i + marker.Length + next;
        }
        return count;
    }

    private static readonly Regex Amount = new(@"^\$?\d{1,3}(,\d{3})*\.\d{2}$");

    // An amount written in a font that appears nowhere else in the document while the other amounts
    // share one font: what typing over a total looks like.
    public static (string? Amount, string? Font, string? UsualFont) OddAmountFont(PdfDocument pdf)
    {
        var words = pdf.GetPages().SelectMany(p => p.GetWords())
            .Select(w => (Text: w.Text, Font: w.Letters.GroupBy(l => l.FontName ?? "").OrderByDescending(g => g.Count()).First().Key))
            .Where(w => w.Font.Length > 0).ToList();
        var amounts = words.Where(w => Amount.IsMatch(w.Text)).ToList();
        if (amounts.Count < 3) return (null, null, null);
        var usual = amounts.GroupBy(a => a.Font).OrderByDescending(g => g.Count()).First();
        if (usual.Count() < 2) return (null, null, null);
        foreach (var odd in amounts.Where(a => a.Font != usual.Key))
        {
            var fontUses = words.Count(w => w.Font == odd.Font);
            if (fontUses == amounts.Count(a => a.Font == odd.Font)) return (odd.Text, FontName(odd.Font), FontName(usual.Key));
        }
        return (null, null, null);
    }

    // "ABCDEF+Helvetica-Bold" → "Helvetica-Bold" (the prefix marks an embedded subset).
    private static string FontName(string font) => Regex.Replace(font, "^[A-Z]{6}\\+", "");

    private async Task<bool?> ShopExistsAsync(string shop, CancellationToken cancellationToken)
    {
        if (_businesses is null) return null;
        if (ShopCache.TryGetValue(shop, out var cached) && cached.At > DateTime.UtcNow.AddDays(-1)) return cached.Found;
        var found = await _businesses.ExistsAsync(shop, cancellationToken);
        if (found is not null) ShopCache[shop] = (found, DateTime.UtcNow);
        return found;
    }

    private static bool SameShop(string? a, string? b) =>
        a is not null && b is not null
        && string.Equals(new string(a.Where(char.IsLetterOrDigit).ToArray()), new string(b.Where(char.IsLetterOrDigit).ToArray()), StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
