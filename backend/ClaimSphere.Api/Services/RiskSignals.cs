using System.Globalization;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Fraud;

namespace ClaimSphere.Api.Services;

// Risk signals (B2): explainable reasons to look closer at a claim, from ClaimSphere's own rules
// across all claims. Never a decision: most claims with a signal are genuine. High signals need
// the adjuster's look, Medium ones are worth knowing, Low ones are context.
public static class RiskSignals
{
    public const int PolicyStartDays = 30;
    public const int PolicyEndDays = 14;
    public const int LateReportDays = 30;
    public const int LongOverdueDays = 14;
    public const int ClaimsInYear = 3;
    public const int VehicleAddedDays = 30;
    public const decimal ShopOveragePercent = 20m;
    public const int ShopMinimumClaims = 3;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    // Software that rewrites a PDF someone else made: online editors and image editors.
    private static readonly Regex EditorSoftware = new(
        @"ilovepdf|smallpdf|sejda|pdfescape|pdf24|pdffiller|foxit\s*phantom|nitro|photoshop|gimp|pdf-?xchange|soda\s*pdf",
        RegexOptions.IgnoreCase);

    // Every check, for "What ClaimSphere checks".
    public static readonly string[] Checks =
    {
        "Same file or photo on another claim",
        "Same VIN on another customer's claim",
        "Same other driver in other police reports",
        "Repair shop that is often above benchmark",
        "Repair shop not found and seen on no other claim",
        "PDF edited after it was made",
        "Estimate lines that don't add up",
        "Photos without camera data",
        "Incident soon after the policy started",
        "Incident just before the policy ended",
        "Car added to the policy shortly before the incident",
        "Reported long after the incident",
        "Documents the customer promised, sent late or never",
        "Several claims in 12 months",
        "Earlier findings left \"Not resolved\"",
        "Earlier type corrections that would have paid more",
        "Same photo resized or cropped on another claim (perceptual hashing)",
        "An amount in a PDF typed in a different font",
        "Three or more customers linked by car, repair shop or other driver (graph)",
        "Unusual compared with all claims (Isolation Forest)",
        "Looks like claims that turned out to be fraud (learned from investigations)",
    };

    public static List<RiskSignal> Run(RiskInputs input)
    {
        var signals = new List<RiskSignal>();
        var claim = input.Claim;
        var others = input.OtherClaims;

        // Documents and photos ------------------------------------------------------------------

        foreach (var doc in input.Documents)
        {
            // The same file (byte for byte) on another claim.
            var sameFile = doc.FileHash is null ? new List<(RiskClaim Claim, RiskDocument Doc)>()
                : others.SelectMany(o => o.Documents.Where(d => d.FileHash == doc.FileHash).Select(d => (Claim: o, Doc: d))).ToList();
            // The same photo: the same camera time and place (a re-saved or resized copy keeps them).
            var samePhoto = doc.Photo is { TakenAt: { } taken, Latitude: { } lat, Longitude: { } lon }
                ? others.SelectMany(o => o.Documents.Where(d => d.Photo is { TakenAt: { } t, Latitude: { } la, Longitude: { } lo }
                    && t == taken && Math.Abs(la - lat) < 0.0005 && Math.Abs(lo - lon) < 0.0005).Select(d => (Claim: o, Doc: d))).ToList()
                : new List<(RiskClaim Claim, RiskDocument Doc)>();
            var matches = sameFile.Concat(samePhoto).DistinctBy(m => m.Doc.Id).ToList();
            if (matches.Count > 0)
            {
                var kind = doc.Type == ClaimDocumentType.DamagePhoto ? "photo" : "document";
                var first = matches[0];
                var how = sameFile.Count > 0 ? "the same file" : $"the same photo (same camera time{CameraTime(doc.Photo)} and place)";
                signals.Add(new RiskSignal($"reused:{doc.Id}", RiskGroup.Documents, RiskStrength.High,
                    $"{Cap(kind == "photo" ? "a photo" : "a document")} was already used on another claim",
                    $"{doc.FileName} is {how} as {first.Doc.FileName} on {first.Claim.Number}{(first.Claim.IncidentDate != claim.IncidentDate ? $", whose incident was on {Day(first.Claim.IncidentDate)}" : "")}.")
                {
                    Related = matches.Select(m => m.Claim).DistinctBy(c => c.Id).Select(c => Related(c, claim)).ToList(),
                    DocumentIds = new List<int> { doc.Id },
                    NextStep = kind == "photo"
                        ? "Open the photo and ask the customer for photos taken of this incident."
                        : "Open the document and ask the customer where it comes from.",
                    RequestMessage = kind == "photo"
                        ? "Please send the original photos you took of the damage from this incident, straight from your phone or camera."
                        : $"Please tell us where {doc.FileName} comes from, or send the original from the repair shop.",
                });
            }

            // The same photo, resized, recompressed or cropped a little: a different file that looks
            // the same (perceptual hashing). Exact copies are the signal above.
            if (matches.Count == 0 && doc.Type == ClaimDocumentType.DamagePhoto && doc.PerceptualHash is not null)
            {
                var near = others.SelectMany(o => o.Documents
                        .Where(d => d.Type == ClaimDocumentType.DamagePhoto && d.FileHash != doc.FileHash)
                        .Select(d => (Claim: o, Doc: d, Distance: PhotoHash.Distance(doc.PerceptualHash, d.PerceptualHash))))
                    .Where(m => m.Distance is <= PhotoHash.SamePhotoDistance)
                    .OrderBy(m => m.Distance).ToList();
                if (near.Count > 0)
                {
                    var best = near[0];
                    signals.Add(new RiskSignal($"near-copy:{doc.Id}", RiskGroup.Documents, RiskStrength.High,
                        $"A photo looks like a resized or cropped copy of a photo on {best.Claim.Number}",
                        $"{doc.FileName} matches a photo on {(best.Claim.CustomerId == claim.CustomerId ? "an earlier claim of the same customer" : "another customer's claim")} although the files differ: {PhotoHash.Bits - best.Distance} of the {PhotoHash.Bits} points of the photos' fingerprints are the same.")
                    {
                        Method = "Photo match",
                        Related = near.Select(m => m.Claim).DistinctBy(c => c.Id).Select(c => Related(c, claim)).ToList(),
                        DocumentIds = new List<int> { doc.Id },
                        Details = new()
                        {
                            new("This photo", $"{doc.FileName} · fingerprint {Spaced(doc.PerceptualHash)}"),
                            new($"On {best.Claim.Number}", $"fingerprint {Spaced(best.Doc.PerceptualHash!)} · {best.Distance} of {PhotoHash.Bits} points differ"),
                            new("How it works", "Perceptual hashing compares what the picture looks like, not the file, so resizing, recompressing or a small crop doesn't hide a reused photo."),
                        },
                        NextStep = "Open the photo and ask the customer for the original photos of this incident.",
                        RequestMessage = "Please send the original photos you took of the damage from this incident, straight from your phone or camera.",
                    });
                }
            }

            // A PDF rewritten after it was made, or by an editing tool, or saved again.
            if (doc.Pdf is { } pdf && (PdfEdited(pdf) is not null || pdf.Saves > 1))
            {
                var edit = PdfEdited(pdf) ?? "It was saved again after it was first made.";
                signals.Add(new RiskSignal($"pdf-edited:{doc.Id}", RiskGroup.Documents, RiskStrength.Medium,
                    $"The {Words(doc.Type)} PDF was edited after it was made",
                    $"{doc.FileName}: {edit}{(pdf.Saves > 1 ? $" Saved {pdf.Saves} times; a PDF made once is saved once." : "")} Amounts or dates may have been changed.")
                {
                    Method = "PDF check",
                    DocumentIds = new List<int> { doc.Id },
                    Details = PdfDetails(pdf),
                });
            }
            // An amount typed over in another font: the classic sign of a changed total.
            if (doc.Pdf is { OddAmount: { } oddAmount, OddFont: { } oddFont } odd)
            {
                signals.Add(new RiskSignal($"pdf-font:{doc.Id}", RiskGroup.Documents, RiskStrength.High,
                    $"An amount in the {Words(doc.Type)} is in a different font",
                    $"{doc.FileName}: {oddAmount} is written in {oddFont}, a font used nowhere else in the document; the other amounts are in {odd.UsualFont}. Someone may have typed over the original amount.")
                {
                    Method = "PDF check",
                    DocumentIds = new List<int> { doc.Id },
                    Details = PdfDetails(odd),
                    NextStep = "Ask the shop or the customer for the original document.",
                    RequestMessage = $"Please send the original {Words(doc.Type)} as you received it, straight from the repair shop or the police.",
                });
            }

            if (doc.Estimate is { } e && e.Total is { } total && e.Lines.Count > 0 && Math.Abs(e.Lines.Sum(l => l.Amount) - total) > 1m)
            {
                signals.Add(new RiskSignal($"lines-total:{doc.Id}", RiskGroup.Documents, RiskStrength.Low,
                    "The estimate's lines don't add up to its total",
                    $"{doc.FileName}: the lines add up to {e.Lines.Sum(l => l.Amount).ToString("C2", Us)}, the total says {total.ToString("C2", Us)}. The evaluation pays line by line, so nothing needs doing.")
                    { DocumentIds = new List<int> { doc.Id } });
            }
        }

        var noCamera = input.Documents.Where(d => d.Type == ClaimDocumentType.DamagePhoto && d.Photo is not null && d.Photo.TakenAt is null).ToList();
        if (noCamera.Count > 0)
        {
            signals.Add(new RiskSignal("photos-no-camera", RiskGroup.Documents, RiskStrength.Low,
                $"{(noCamera.Count == 1 ? "A photo has" : $"{noCamera.Count} photos have")} no camera data",
                $"{string.Join(", ", noCamera.Select(d => d.FileName))}: no date or location stored, as with a screenshot, a download or an edited copy.")
                { DocumentIds = noCamera.Select(d => d.Id).ToList() });
        }

        // The estimate's shop: known from other claims, else looked up on the map.
        var shop = input.Documents.Select(d => d.Estimate?.ShopName).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        if (shop is not null)
        {
            var seen = others.Any(o => o.Documents.Any(d => SameShop(d.Estimate?.ShopName, shop)));
            if (!seen && input.ShopFoundOnMap == false)
            {
                var estimate = input.Documents.First(d => d.Estimate?.ShopName == shop);
                signals.Add(new RiskSignal("shop-unknown", RiskGroup.Documents, RiskStrength.Medium,
                    "The repair shop can't be found",
                    $"“{shop}” appears on no other claim, and ClaimSphere couldn't find it on the map. It may be new, or the estimate may not come from a real shop.")
                    { DocumentIds = new List<int> { estimate.Id } });
            }

            // A shop whose estimates are usually well above the benchmark.
            var overages = others.Where(o => SameShop(o.Documents.Select(d => d.Estimate?.ShopName).FirstOrDefault(s => s is not null), shop) && o.BenchmarkOverage is not null)
                .Select(o => o.BenchmarkOverage!.Value).ToList();
            if (overages.Count >= ShopMinimumClaims && overages.Average() * 100 > ShopOveragePercent)
            {
                signals.Add(new RiskSignal("shop-above-benchmark", RiskGroup.Links, RiskStrength.Medium,
                    "The repair shop is usually above the benchmark",
                    $"On {overages.Count} other claims, {shop}'s estimates were on average {overages.Average() * 100:0}% above ClaimSphere's benchmarks. The evaluation applies the benchmarks line by line."));
            }
        }

        // Timing --------------------------------------------------------------------------------

        var policy = claim.Policy;
        var sinceStart = claim.IncidentDate.DayNumber - policy.EffectiveDate.DayNumber;
        if (sinceStart is >= 0 and < PolicyStartDays)
        {
            signals.Add(new RiskSignal("policy-start", RiskGroup.Timing, RiskStrength.Medium,
                $"The incident happened {Days(sinceStart)} after the policy started",
                $"{policy.PolicyNumber} started on {Day(policy.EffectiveDate)}; the incident was on {Day(claim.IncidentDate)}. Damage that existed before a policy starts is a common reason for early claims.")
                { NextStep = "Check that the photos' camera dates and any police report confirm the incident date." });
        }
        var untilEnd = policy.ExpirationDate.DayNumber - claim.IncidentDate.DayNumber;
        if (untilEnd is >= 0 and < PolicyEndDays)
        {
            signals.Add(new RiskSignal("policy-end", RiskGroup.Timing, RiskStrength.Low,
                $"The incident happened {Days(untilEnd)} before the policy ended",
                $"{policy.PolicyNumber} ends on {Day(policy.ExpirationDate)}."));
        }
        // C2: a car added to the policy shortly before the incident.
        if (input.VehicleCoveredFrom is { } added && added > policy.EffectiveDate)
        {
            var sinceAdded = claim.IncidentDate.DayNumber - added.DayNumber;
            if (sinceAdded is >= 0 and < VehicleAddedDays)
            {
                signals.Add(new RiskSignal("vehicle-added", RiskGroup.Timing, RiskStrength.Medium,
                    $"The car was added to the policy {Days(sinceAdded)} before the incident",
                    $"{claim.Auto!.Vehicle.Year} {claim.Auto!.Vehicle.Make} {claim.Auto!.Vehicle.Model} has been covered on {policy.PolicyNumber} since {Day(added)}; the incident was on {Day(claim.IncidentDate)}. Damage that existed before the car was added is a common reason for early claims.")
                    { NextStep = "Check that the photos' camera dates and any police report confirm the incident date." });
            }
        }

        var reportedAfter = DateOnly.FromDateTime(claim.CreatedAt).DayNumber - claim.IncidentDate.DayNumber;
        if (reportedAfter > LateReportDays)
        {
            signals.Add(new RiskSignal("late-report", RiskGroup.Timing, RiskStrength.Low,
                $"Reported {Days(reportedAfter)} after the incident",
                $"The incident was on {Day(claim.IncidentDate)}; the claim was reported on {Day(DateOnly.FromDateTime(claim.CreatedAt))}."));
        }
        foreach (var pending in input.Pending.Where(p => p.IsOverdue))
        {
            var late = DateOnly.FromDateTime(input.Today).DayNumber - DateOnly.FromDateTime(pending.DueAt).DayNumber;
            var never = late > LongOverdueDays;
            signals.Add(new RiskSignal($"promised:{pending.Id}", RiskGroup.Timing, never ? RiskStrength.Medium : RiskStrength.Low,
                never ? $"The promised {Words(pending.DocumentType)} never arrived" : $"The promised {Words(pending.DocumentType)} is late",
                $"Promised on {Day(DateOnly.FromDateTime(pending.PromisedAt))}, due {Day(DateOnly.FromDateTime(pending.DueAt))}: {Days(late)} late. Approval waits for it unless it's waived."));
        }

        // This customer's history -------------------------------------------------------------------

        var mine = others.Where(o => o.CustomerId == claim.CustomerId).ToList();
        var lastYear = mine.Where(o => Math.Abs(o.IncidentDate.DayNumber - claim.IncidentDate.DayNumber) <= 365).OrderBy(o => o.IncidentDate).ToList();
        if (lastYear.Count + 1 >= ClaimsInYear)
        {
            signals.Add(new RiskSignal("claims-in-year", RiskGroup.History, RiskStrength.Medium,
                $"{lastYear.Count + 1} claims within 12 months",
                $"{string.Join(", ", lastYear.Select(o => $"{o.Number} ({o.IncidentDate.ToString("MMM yyyy", Us)})"))} and this one.")
                { Related = lastYear.Select(o => Related(o, claim)).ToList() });
        }
        foreach (var finding in input.UnresolvedFindings)
        {
            signals.Add(new RiskSignal($"not-resolved:{finding.ClaimNumber}:{finding.Key}", RiskGroup.History, RiskStrength.High,
                "An earlier claim had a finding left “Not resolved”",
                $"{finding.ClaimNumber}: “{finding.Title}”. {finding.ClosedBy ?? "The adjuster"} wrote: “{finding.Note}”.")
                {
                    Related = mine.Where(o => o.Number == finding.ClaimNumber).Select(o => Related(o, claim)).ToList(),
                    NextStep = "Compare this claim's story and documents with the earlier one: is it the same pattern?",
                });
        }
        foreach (var correction in input.PaidMoreCorrections)
        {
            signals.Add(new RiskSignal($"correction:{correction.ClaimNumber}", RiskGroup.History, RiskStrength.Medium,
                "An earlier claim was corrected to a version that paid less",
                $"{correction.ClaimNumber}: the incident type was corrected from {correction.From} to {correction.To}; the customer's version would have paid {correction.PaysMore.ToString("C0", Us)} more."));
        }

        // Links to other customers' claims -----------------------------------------------------------

        var vins = new HashSet<string>(input.Documents.SelectMany(d => new[] { d.Estimate?.Vin, d.Police?.Vin }).Where(v => v is not null).Select(v => Normalize(v!)))
        {
            Normalize(claim.Auto!.Vehicle.VIN),
        };
        vins.RemoveWhere(v => v.Length < 11);
        var vinClaims = others.Where(o => o.CustomerId != claim.CustomerId
            && (vins.Contains(Normalize(o.VehicleVin)) || o.Documents.Any(d => new[] { d.Estimate?.Vin, d.Police?.Vin }.Any(v => v is not null && vins.Contains(Normalize(v)))))).ToList();
        if (vinClaims.Count > 0)
        {
            var vin = vins.First(v => vinClaims.Any(o => Normalize(o.VehicleVin) == v
                || o.Documents.Any(d => new[] { d.Estimate?.Vin, d.Police?.Vin }.Any(x => x is not null && Normalize(x) == v))));
            signals.Add(new RiskSignal("vin-other-customer", RiskGroup.Links, RiskStrength.High,
                "The same VIN appears on another customer's claim",
                $"VIN {vin} is also on {string.Join(", ", vinClaims.Select(o => o.Number))}, filed by a different customer. The car may have changed owners, or an estimate may have been copied.")
                {
                    Related = vinClaims.Select(o => Related(o, claim)).ToList(),
                    NextStep = "Ask the customer when they bought the car and where the estimate comes from.",
                    RequestMessage = "Please tell us when you bought this vehicle, and send the repair estimate directly as you received it from the shop.",
                });
        }

        var otherParty = input.Documents.Select(d => d.Police?.OtherParty).FirstOrDefault(p => p is not null);
        if (otherParty is not null && Normalize(otherParty).Length >= 12)
        {
            var same = others.Where(o => o.CustomerId != claim.CustomerId
                && o.Documents.Any(d => d.Police?.OtherParty is { } p && Normalize(p) == Normalize(otherParty))).ToList();
            if (same.Count > 0)
            {
                signals.Add(new RiskSignal("other-party", RiskGroup.Links, same.Count >= 2 ? RiskStrength.High : RiskStrength.Medium,
                    "The same other driver is in other police reports",
                    $"“{otherParty}” is also the other party on {string.Join(", ", same.Select(o => o.Number))}. Repeated people across accidents can point to staged accidents.")
                    {
                        Related = same.Select(o => Related(o, claim)).ToList(),
                        NextStep = same.Count >= 2 ? "Compare the police reports of these accidents." : null,
                    });
            }
        }

        // Machine learning and graph analysis across all claims -------------------------------------

        if (input.Ring is { } ring)
        {
            signals.Add(new RiskSignal("ring", RiskGroup.Links, RiskStrength.High,
                $"Possible fraud ring: {ring.CustomerIds.Count} customers linked",
                $"This claim connects to {string.Join(", ", ring.ClaimNumbers)} through shared cars, repair shops or other drivers, involving {ring.CustomerIds.Count} different customers.")
            {
                Method = "Graph",
                Details = ring.Steps.Select((step, i) => new RiskDetail($"Link {i + 1}", step)).ToList(),
                NextStep = "Open the linked claims and compare their shops, other drivers and documents.",
            });
        }

        if (input.Anomaly is { } anomaly && anomaly.Percentile >= AnomalyCheck.WorthKnowing && anomaly.Score >= AnomalyCheck.MinimumScore)
        {
            var strong = anomaly.Percentile >= AnomalyCheck.NeedsALook && anomaly.ClaimsCompared >= AnomalyCheck.NeedsALookMinimumClaims;
            var top = anomaly.Factors.Where(f => f.Extremeness >= 0.8).Take(3).ToList();
            signals.Add(new RiskSignal("unusual", RiskGroup.History, strong ? RiskStrength.High : RiskStrength.Medium,
                $"More unusual than {anomaly.Percentile.ToString("P0", Us)} of claims",
                top.Count == 0
                    ? $"Compared with all {anomaly.ClaimsCompared} claims, this one's mix of numbers is rare, though no single number stands out."
                    : $"Compared with all {anomaly.ClaimsCompared} claims: {string.Join("; ", top.Select(f => f.Text))}.")
            {
                Method = "Anomaly",
                Details = anomaly.Factors.Take(5).Select(f => new RiskDetail(f.Name, f.Text, f.Extremeness)).Append(
                    new RiskDetail("How it works", "Isolation Forest, an unsupervised model: it finds claims that are easy to separate from the rest. It needs no examples of fraud. Unusual is not the same as fraud.")).ToList(),
            });
        }

        if (input.Learned is { } learned && learned.Probability >= FraudModel.WorthKnowing)
        {
            var model = learned.Model;
            var up = learned.Contributions.Where(c => c.Effect > 0).Take(2).Select(c => c.Name.ToLowerInvariant()).ToList();
            var max = learned.Contributions.Count == 0 ? 1 : learned.Contributions.Max(c => Math.Abs(c.Effect));
            signals.Add(new RiskSignal("learned", RiskGroup.History, learned.Probability >= FraudModel.NeedsALook ? RiskStrength.High : RiskStrength.Medium,
                $"Looks like claims that turned out to be fraud: {learned.Probability.ToString("P0", Us)}",
                $"Learned from {model.Labels} investigations adjusters closed ({model.FraudConfirmed} fraud confirmed, {model.Cleared} cleared).{(up.Count > 0 ? $" What pushed it up most: {string.Join(" and ", up)}." : "")}")
            {
                Method = "Learned",
                Details = learned.Contributions.Take(5).Select(c => new RiskDetail(c.Name, c.Effect > 0 ? "raises the score" : "lowers the score", Math.Abs(c.Effect) / max, c.Effect < 0))
                    .Append(new RiskDetail("How it works", $"Logistic regression (ML.NET), retrained each time an investigation closes. Right on {model.Accuracy.ToString("P0", Us)} of claims it hadn't seen. It informs the risk level; it never decides."))
                    .ToList(),
            });
        }

        return signals.OrderBy(s => s.Strength).ThenBy(s => s.Group).ToList();
    }

    private static List<RiskDetail> PdfDetails(RiskPdf pdf)
    {
        var details = new List<RiskDetail>();
        if (pdf.Creator is not null || pdf.Created is not null)
            details.Add(new("Made with", $"{pdf.Creator ?? "unknown software"}{(pdf.Created is { } c ? $" ({c.ToString("d MMM yyyy h:mm tt", Us)})" : "")}"));
        if (pdf.Producer is not null || pdf.Modified is not null)
            details.Add(new("Last saved with", $"{pdf.Producer ?? "unknown software"}{(pdf.Modified is { } m ? $" ({m.ToString("d MMM yyyy h:mm tt", Us)})" : "")}"));
        details.Add(new("Times saved", pdf.Saves == 1 ? "1" : $"{pdf.Saves} (a PDF made once is saved once)"));
        if (pdf.OddAmount is not null)
            details.Add(new("Odd amount", $"{pdf.OddAmount} in {pdf.OddFont}; the other amounts are in {pdf.UsualFont}"));
        return details;
    }

    private static string Spaced(string stored)
    {
        var hash = stored.StartsWith(PhotoHash.Version) ? stored[PhotoHash.Version.Length..] : stored;
        return string.Join(" ", Enumerable.Range(0, hash.Length / 4).Select(i => hash.Substring(i * 4, 4)));
    }

    // Why a PDF looks rewritten, or null: modified a day or more after it was made, or by an editor.
    public static string? PdfEdited(RiskPdf pdf)
    {
        var editor = new[] { pdf.Producer, pdf.Creator }.FirstOrDefault(s => s is not null && EditorSoftware.IsMatch(s));
        var later = pdf.Created is { } c && pdf.Modified is { } m && (m - c).TotalHours >= 24;
        if (editor is null && !later) return null;
        var when = pdf.Created is { } created && pdf.Modified is { } modified
            ? $"made {created.ToString("d MMM yyyy", Us)}{(pdf.Creator is null ? "" : $" by “{pdf.Creator}”")}, modified {modified.ToString("d MMM yyyy", Us)}"
            : "modified after it was made";
        return editor is not null ? $"{Cap(when)} with “{editor}”." : $"{Cap(when)}{(pdf.Producer is null ? "" : $" with “{pdf.Producer}”")}.";
    }

    private static RelatedClaim Related(RiskClaim other, Claim claim) =>
        new(other.Number, other.CustomerId == claim.CustomerId, other.Status);

    private static bool SameShop(string? a, string? b) =>
        a is not null && b is not null && Normalize(a) == Normalize(b);

    private static string CameraTime(PhotoExtraction? photo) =>
        DateTime.TryParseExact(photo?.TakenAt ?? "", "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var t)
            ? $" {t.ToString("d MMM yyyy, h:mm tt", Us).Replace("AM", "am").Replace("PM", "pm")}" : "";

    private static string Words(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.PoliceReport => "police report",
        ClaimDocumentType.RepairEstimate => "repair estimate",
        ClaimDocumentType.DamagePhoto => "damage photos",
        _ => "document",
    };

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", Us);
    private static string Days(int days) => days == 1 ? "1 day" : $"{days} days";
    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();
}

public enum RiskStrength
{
    High,       // needs the adjuster's look
    Medium,     // worth knowing
    Low,        // context
}

public enum RiskGroup
{
    Documents,
    Timing,
    History,
    Links,
}

// What the rules work from: this claim (Policy and Vehicle loaded), its documents, and the
// other claims (all customers) with theirs.
public record RiskInputs(
    Claim Claim,
    List<RiskDocument> Documents,
    List<RiskClaim> OtherClaims,
    List<ClaimPendingDocument> Pending,
    List<RiskEarlierFinding> UnresolvedFindings,
    List<RiskEarlierCorrection> PaidMoreCorrections,
    DateTime Today)
{
    public bool? ShopFoundOnMap { get; init; }   // null: not looked up
    public DateOnly? VehicleCoveredFrom { get; init; }   // when the claim's car was added to the policy (C2)
    public ClaimGraph.Ring? Ring { get; init; }            // three or more customers linked (graph)
    public AnomalyCheck.Result? Anomaly { get; init; }      // how unusual among all claims (Isolation Forest)
    public FraudModel.ScoreResult? Learned { get; init; }   // the model learned from investigations
}

public record RiskDocument(int Id, ClaimDocumentType Type, string FileName, string? FileHash)
{
    public RepairEstimateExtraction? Estimate { get; init; }
    public PoliceReportExtraction? Police { get; init; }
    public PhotoExtraction? Photo { get; init; }
    public RiskPdf? Pdf { get; init; }
    public string? PerceptualHash { get; init; }
}

// Saves: how many times the file was saved (each save adds an end-of-file marker). OddAmount: an
// amount written in a font used nowhere else in the document, with that font and the usual one.
public record RiskPdf(string? Creator, string? Producer, DateTime? Created, DateTime? Modified)
{
    public int Saves { get; init; } = 1;
    public string? OddAmount { get; init; }
    public string? OddFont { get; init; }
    public string? UsualFont { get; init; }
}

public record RiskClaim(int Id, string Number, int CustomerId, ClaimStatus Status, DateOnly IncidentDate, string VehicleVin, List<RiskDocument> Documents)
{
    // How far its evaluated estimate lines were above the benchmarks (0.25 = 25%), or null.
    public decimal? BenchmarkOverage { get; init; }
}

public record RiskEarlierFinding(string ClaimNumber, string Key, string Title, string? Note, string? ClosedBy);

public record RiskEarlierCorrection(string ClaimNumber, string From, string To, decimal PaysMore);

public record RelatedClaim(string Number, bool SameCustomer, ClaimStatus Status);

public record RiskSignal(string Key, RiskGroup Group, RiskStrength Strength, string Title, string Reason)
{
    public List<RelatedClaim> Related { get; init; } = new();
    public List<int> DocumentIds { get; init; } = new();
    public string? NextStep { get; init; }
    public string? RequestMessage { get; init; }   // written for the customer, editable before sending
    public string? Method { get; init; }           // the algorithm that found it, for the adjuster
    public List<RiskDetail> Details { get; init; } = new();
}

// One line of a signal's evidence. Bar (0–1), when present, is drawn as a bar: how far out of the
// usual range, or how strongly it pushed the score.
public record RiskDetail(string Label, string Text, double? Bar = null, bool Lowers = false);

public record RiskSignalsResult(List<RiskSignal> Signals, string[] Checks);
