using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// B2: explainable risk signals across claims. High needs a look, Medium is worth knowing, Low is
// context; none of them decides anything.
public class RiskSignalsTests
{
    private static readonly DateOnly Day = new(2026, 10, 7);
    private const string Vin = "KM8CS24K8RU000007";
    private const string OtherVin = "4T1CS24C5RU000001";

    private static Claim Claim(int customerId = 5, DateOnly? policyStart = null, DateOnly? policyEnd = null, DateTime? reported = null) => new()
    {
        Auto = new AutoClaimDetails { Vehicle = new Vehicle { VIN = Vin, LicensePlate = "NJ-HI2407" } },
        Id = 22, ClaimNumber = "CL22", CustomerId = customerId, IncidentDate = Day, IncidentTime = new TimeOnly(15, 40),
        CreatedAt = reported ?? new DateTime(2026, 10, 8, 9, 0, 0, DateTimeKind.Utc),
        Policy = new Policy { PolicyNumber = "PA05", EffectiveDate = policyStart ?? new DateOnly(2026, 4, 1), ExpirationDate = policyEnd ?? new DateOnly(2027, 3, 31) },
    };

    private static RepairEstimateExtraction Estimate(string shop = "Bayside Auto Body", string? vin = Vin, decimal total = 1000m, params decimal[] lines) =>
        new(shop, "E-1", "2026-10-08", "Daniel Kim", null, null, vin, 2024, "Hyundai", "Ioniq 5", total,
            (lines.Length == 0 ? new[] { 600m, 400m } : lines).Select(a => new ExtractedRepairLine("Line", null, a)).ToList(), new List<string>());

    private static PhotoExtraction Photo(string? taken = "2026-10-07T17:12", double? lat = 40.5249, double? lon = -74.3812) =>
        new(true, "Front", null, null, taken, lat, lon, null, "Edison", "NJ", "08820", new List<string>());

    private static RiskDocument EstimateDoc(int id, RepairEstimateExtraction e, string? hash = null) =>
        new(id, ClaimDocumentType.RepairEstimate, $"estimate-{id}.pdf", hash) { Estimate = e };

    private static RiskDocument PhotoDoc(int id, PhotoExtraction p, string? hash = null) =>
        new(id, ClaimDocumentType.DamagePhoto, $"IMG_{id}.jpg", hash) { Photo = p };

    private static RiskClaim Other(int id, int customerId, params RiskDocument[] docs) =>
        new(id, $"CL{id:00}", customerId, ClaimStatus.Closed, new DateOnly(2026, 8, 3), "OTHERVIN000000001", docs.ToList());

    private static List<RiskSignal> Run(Claim claim, List<RiskDocument> docs, List<RiskClaim>? others = null, bool? shopFound = null,
        List<RiskEarlierFinding>? findings = null, List<RiskEarlierCorrection>? corrections = null, List<ClaimPendingDocument>? pending = null) =>
        RiskSignals.Run(new RiskInputs(claim, docs, others ?? new List<RiskClaim> { Other(1, 1, EstimateDoc(100, Estimate(vin: OtherVin))) },
            pending ?? new List<ClaimPendingDocument>(), findings ?? new List<RiskEarlierFinding>(), corrections ?? new List<RiskEarlierCorrection>(),
            new DateTime(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc)) { ShopFoundOnMap = shopFound });

    [Fact]
    public void A_clean_claim_has_no_signals()
    {
        Assert.Empty(Run(Claim(), new List<RiskDocument> { EstimateDoc(1, Estimate()), PhotoDoc(2, Photo()) }));
    }

    [Fact]
    public void The_same_file_or_the_same_photo_on_another_claim_is_high()
    {
        var others = new List<RiskClaim> { Other(1, 1, EstimateDoc(100, Estimate(vin: OtherVin))), Other(16, 5, PhotoDoc(160, Photo() with { PlaceCity = "Elsewhere" }, "OTHERHASH")) };

        var byCamera = Assert.Single(Run(Claim(), new List<RiskDocument> { PhotoDoc(2, Photo(), "MYHASH") }, others));
        Assert.Equal(RiskStrength.High, byCamera.Strength);
        Assert.Contains("same camera time", byCamera.Reason);
        Assert.Equal("CL16", byCamera.Related.Single().Number);
        Assert.True(byCamera.Related.Single().SameCustomer);
        Assert.NotNull(byCamera.RequestMessage);

        var byFile = Run(Claim(), new List<RiskDocument> { PhotoDoc(2, Photo(taken: null), "OTHERHASH") }, others);
        Assert.Contains(byFile, s => s.Key == "reused:2" && s.Reason.Contains("the same file"));
    }

    [Fact]
    public void An_edited_pdf_is_medium_and_a_word_document_is_not()
    {
        var edited = EstimateDoc(1, Estimate()) with { Pdf = new RiskPdf("Quick Fix Estimating 2.1", "iLovePDF", new DateTime(2026, 10, 8), new DateTime(2026, 10, 9)) };
        var signal = Assert.Single(Run(Claim(), new List<RiskDocument> { edited }));
        Assert.Equal(RiskStrength.Medium, signal.Strength);
        Assert.Contains("“iLovePDF”", signal.Reason);

        var word = EstimateDoc(1, Estimate()) with { Pdf = new RiskPdf("Microsoft Word", "Microsoft Word", new DateTime(2026, 10, 8, 9, 0, 0), new DateTime(2026, 10, 8, 9, 5, 0)) };
        Assert.Empty(Run(Claim(), new List<RiskDocument> { word }));
    }

    [Fact]
    public void The_daniel_sample_estimate_reads_as_edited()
    {
        var bytes = File.ReadAllBytes(DraftDocumentReadingTests.Sample("ioniq5-collision-estimate.pdf", "intake/8-daniel-hail-made-to-look-like-collision"));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var info = pdf.Information;

        var edit = RiskSignals.PdfEdited(new RiskPdf(info.Creator, info.Producer?.Trim(),
            info.GetCreatedDateTimeOffset()?.UtcDateTime, info.GetModifiedDateTimeOffset()?.UtcDateTime));

        Assert.Equal("Made 8 Oct 2026 by “Chromium”, modified 9 Oct 2026 with “iLovePDF”.", edit);
        Assert.NotNull(EstimateContent.ExtractPdfText(bytes));   // still a readable PDF
    }

    [Fact]
    public void Low_signals_are_context()
    {
        var docs = new List<RiskDocument> { EstimateDoc(1, Estimate(total: 1200m)), PhotoDoc(2, Photo(taken: null, lat: null, lon: null)) };
        var signals = Run(Claim(reported: new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc), policyEnd: new DateOnly(2026, 10, 15)), docs);

        Assert.Equal(new[] { "late-report", "lines-total:1", "photos-no-camera", "policy-end" }, signals.Select(s => s.Key).OrderBy(k => k).ToArray());
        Assert.All(signals, s => Assert.Equal(RiskStrength.Low, s.Strength));
    }

    [Fact]
    public void An_unknown_shop_is_flagged_only_when_the_map_doesnt_know_it_either()
    {
        var docs = new List<RiskDocument> { EstimateDoc(1, Estimate(shop: "Route 1 Quick Fix Auto")) };

        Assert.Equal("shop-unknown", Assert.Single(Run(Claim(), docs, shopFound: false)).Key);
        Assert.Empty(Run(Claim(), docs, shopFound: true));
        Assert.Empty(Run(Claim(), docs, shopFound: null));   // the lookup failed: say nothing
        Assert.Empty(Run(Claim(), new List<RiskDocument> { EstimateDoc(1, Estimate(shop: "BAYSIDE AUTO BODY")) }, shopFound: false));
    }

    [Fact]
    public void A_shop_usually_above_benchmark_is_medium()
    {
        var others = Enumerable.Range(1, 3).Select(i => Other(i, i, EstimateDoc(100 + i, Estimate(vin: OtherVin))) with { BenchmarkOverage = 0.3m }).ToList();

        Assert.Equal("shop-above-benchmark", Assert.Single(Run(Claim(), new List<RiskDocument> { EstimateDoc(1, Estimate()) }, others)).Key);
    }

    [Fact]
    public void Timing_after_the_policy_start_and_late_promised_documents()
    {
        var pending = new List<ClaimPendingDocument>
        {
            new() { Id = 1, DocumentType = ClaimDocumentType.PoliceReport, PromisedAt = new DateTime(2026, 9, 1), DueAt = new DateTime(2026, 9, 15) },
            new() { Id = 2, DocumentType = ClaimDocumentType.RepairEstimate, PromisedAt = new DateTime(2026, 9, 25), DueAt = new DateTime(2026, 10, 5) },
        };

        var signals = Run(Claim(policyStart: new DateOnly(2026, 9, 25)), new List<RiskDocument>(), pending: pending);

        Assert.Equal("The incident happened 12 days after the policy started", signals.Single(s => s.Key == "policy-start").Title);
        Assert.Equal(RiskStrength.Medium, signals.Single(s => s.Key == "promised:1").Strength);   // 24 days late: never arrived
        Assert.Equal(RiskStrength.Low, signals.Single(s => s.Key == "promised:2").Strength);
    }

    [Fact]
    public void History_several_claims_an_unresolved_finding_and_a_correction_that_paid_more()
    {
        var others = new List<RiskClaim> { Other(14, 5), Other(9, 5) with { IncidentDate = new DateOnly(2026, 2, 1) }, Other(1, 1) };
        var signals = Run(Claim(), new List<RiskDocument>(), others,
            findings: new List<RiskEarlierFinding> { new("CL14", "photo:3", "Photo taken somewhere else", "Different parking lot.", "Alex Morgan") },
            corrections: new List<RiskEarlierCorrection> { new("CL09", "a collision", "weather damage", 3950m) });

        Assert.Equal("3 claims within 12 months", signals.Single(s => s.Key == "claims-in-year").Title);
        Assert.Equal(RiskStrength.High, signals.Single(s => s.Key.StartsWith("not-resolved")).Strength);
        Assert.Contains("$3,950 more", signals.Single(s => s.Key.StartsWith("correction")).Reason);
        Assert.Equal(RiskStrength.High, signals[0].Strength);   // strongest first
    }

    [Fact]
    public void The_same_vin_on_another_customers_claim_is_high_but_the_customers_own_claim_is_not()
    {
        var copied = Other(19, 3, EstimateDoc(190, Estimate(vin: Vin)));
        var signal = Assert.Single(Run(Claim(), new List<RiskDocument>(), new List<RiskClaim> { copied }));
        Assert.Equal("vin-other-customer", signal.Key);
        Assert.False(signal.Related.Single().SameCustomer);

        Assert.Empty(Run(Claim(), new List<RiskDocument>(), new List<RiskClaim> { Other(9, 5, EstimateDoc(90, Estimate(vin: Vin))) }));
    }

    [Fact]
    public void The_same_other_driver_in_two_other_reports_is_high()
    {
        PoliceReportExtraction Police(string party) => new("R-1", "2026-10-07", "15:40", null, null, "Edison", "NJ", "08820", "Rear-end", null, null, null,
            party, null, false, null, true, null, false, null, null, new List<string>());
        RiskDocument Report(int id, string party) => new(id, ClaimDocumentType.PoliceReport, $"report-{id}.pdf", null) { Police = Police(party) };
        const string party = "Driver of a grey 2015 Honda Accord, NJ plate KX-4410";

        var one = Run(Claim(), new List<RiskDocument> { Report(1, party) }, new List<RiskClaim> { Other(2, 2, Report(20, party)) });
        Assert.Equal(RiskStrength.Medium, Assert.Single(one).Strength);

        var two = Run(Claim(), new List<RiskDocument> { Report(1, party) }, new List<RiskClaim> { Other(2, 2, Report(20, party)), Other(3, 3, Report(30, party)) });
        Assert.Equal(RiskStrength.High, Assert.Single(two).Strength);
    }

    [Fact]
    public async Task The_service_fingerprints_files_and_finds_a_reused_photo()
    {
        var root = Path.Combine(Path.GetTempPath(), "claimsphere-risk-" + Guid.NewGuid());
        try
        {
            var storage = new LocalFileStorage(root);
            await storage.SaveAsync(new MemoryStream(new byte[] { 1, 2, 3, 4 }), "uploads/a/photo.jpg");
            await storage.SaveAsync(new MemoryStream(new byte[] { 1, 2, 3, 4 }), "uploads/b/photo.jpg");
            using var context = TestDb.Create();
            var seed = TestSeed.Build(context);
            Claim New(string number) => new()
            {
                Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
                ClaimNumber = number, Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
                AssignedEmployee = seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentDescription = "Dent",
                IncidentDate = Day, IncidentLocation = "Edison", Status = ClaimStatus.UnderReview,
            };
            var first = New("CLM-A");
            var second = New("CLM-B");
            context.Claims.AddRange(first, second);
            context.ClaimDocuments.Add(new ClaimDocument { Claim = first, DocumentType = ClaimDocumentType.DamagePhoto, FileName = "IMG_1.jpg", StoragePath = "uploads/a/photo.jpg" });
            context.ClaimDocuments.Add(new ClaimDocument { Claim = second, DocumentType = ClaimDocumentType.DamagePhoto, FileName = "IMG_9.jpg", StoragePath = "uploads/b/photo.jpg" });
            context.SaveChanges();

            var result = await new RiskSignalService(context, storage).GetAsync(second.Id);

            Assert.All(context.ClaimDocuments, d => Assert.NotNull(d.FileHash));
            Assert.Equal(RiskSignals.Checks.Length, result.Checks.Length);
            // Unread photos carry no reading, but the same file is still found by its fingerprint.
            Assert.Contains(result.Signals, s => s.Key.StartsWith("reused:") && s.Related.Single().Number == "CLM-A");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
