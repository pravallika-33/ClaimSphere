using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Fraud;
using ClaimSphere.Api.Tests.Helpers;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace ClaimSphere.Api.Tests;

// The five fraud algorithms, each with data where the answer is known.
public class FraudDetectionTests
{
    // Perceptual hashing ------------------------------------------------------------------------

    private static byte[] Picture(int width, int height, SKColor dent, int dx = 0)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        using var sky = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height),
            new[] { new SKColor(120, 140, 160), new SKColor(30, 35, 45) }, SKShaderTileMode.Clamp) };
        canvas.DrawRect(0, 0, width, height, sky);
        using var paint = new SKPaint { Color = dent, IsAntialias = true };
        canvas.DrawOval(new SKRect(width * 0.35f + dx, height * 0.4f, width * 0.75f + dx, height * 0.7f), paint);
        using var bar = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(width * 0.1f, height * 0.1f, width * 0.15f, height * 0.5f, bar);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static byte[] Resave(byte[] jpeg, int width, int height, int cropPixels, int quality)
    {
        using var original = SKBitmap.Decode(jpeg);
        using var cropped = new SKBitmap(original.Width - 2 * cropPixels, original.Height - 2 * cropPixels);
        original.ExtractSubset(cropped, new SKRectI(cropPixels, cropPixels, original.Width - cropPixels, original.Height - cropPixels));
        using var resized = cropped.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }

    [Fact]
    public void A_resized_cropped_recompressed_copy_has_nearly_the_same_fingerprint_and_another_photo_does_not()
    {
        var original = Picture(1200, 900, new SKColor(200, 205, 210));
        var copy = Resave(original, 640, 480, cropPixels: 20, quality: 60);
        var different = Picture(1200, 900, new SKColor(40, 40, 40), dx: -300);

        var a = PhotoHash.Compute(original);
        var b = PhotoHash.Compute(copy);
        var c = PhotoHash.Compute(different);

        Assert.NotEqual(Convert.ToHexString(original), Convert.ToHexString(copy));   // different files
        Assert.True(PhotoHash.Distance(a, b) <= PhotoHash.SamePhotoDistance, $"copy distance {PhotoHash.Distance(a, b)}");
        Assert.True(PhotoHash.Distance(a, c) > PhotoHash.SamePhotoDistance, $"different distance {PhotoHash.Distance(a, c)}");
        Assert.Null(PhotoHash.Compute(new byte[] { 1, 2, 3 }));
    }

    // PDF tampering -----------------------------------------------------------------------------

    private static byte[] Estimate(bool typedOverTotal)
    {
        var builder = new PdfDocumentBuilder();
        var helvetica = builder.AddStandard14Font(Standard14Font.Helvetica);
        var courier = builder.AddStandard14Font(Standard14Font.Courier);
        var page = builder.AddPage(PageSize.A4);
        var lines = new[] { ("Bumper", "$640.00"), ("Labor", "$520.00"), ("Paint", "$480.00") };
        var y = 700;
        foreach (var (label, amount) in lines)
        {
            page.AddText(label, 12, new PdfPoint(50, y), helvetica);
            page.AddText(amount, 12, new PdfPoint(300, y), helvetica);
            y -= 20;
        }
        page.AddText("Total", 12, new PdfPoint(50, y), helvetica);
        page.AddText(typedOverTotal ? "$4,640.00" : "$1,640.00", 12, new PdfPoint(300, y), typedOverTotal ? courier : helvetica);
        return builder.Build();
    }

    [Fact]
    public void A_total_typed_in_another_font_is_found_and_a_clean_estimate_is_not()
    {
        using (var tampered = PdfDocument.Open(Estimate(typedOverTotal: true)))
        {
            var (amount, font, usual) = RiskSignalService.OddAmountFont(tampered);
            Assert.Equal(("$4,640.00", "Courier", "Helvetica"), (amount, font, usual));
        }
        using var clean = PdfDocument.Open(Estimate(typedOverTotal: false));
        Assert.Null(RiskSignalService.OddAmountFont(clean).Amount);
    }

    [Fact]
    public void A_pdf_saved_again_has_more_than_one_end_marker()
    {
        var once = Estimate(false);
        Assert.Equal(1, RiskSignalService.CountSaves(once));
        var again = once.Concat(System.Text.Encoding.ASCII.GetBytes("\n1 0 obj\n<<>>\nendobj\nstartxref\n0\n%%EOF\n")).ToArray();
        Assert.Equal(2, RiskSignalService.CountSaves(again));

        var signals = RiskSignals.Run(Inputs() with
        {
            Documents = new()
            {
                new RiskDocument(1, ClaimDocumentType.RepairEstimate, "estimate.pdf", "H1")
                {
                    Pdf = new RiskPdf("QuickBooks", "QuickBooks", null, null) { Saves = 2, OddAmount = "$4,640.00", OddFont = "Courier", UsualFont = "Helvetica" },
                },
            },
        });
        Assert.Contains(signals, s => s.Key == "pdf-edited:1" && s.Strength == RiskStrength.Medium && s.Reason.Contains("Saved 2 times"));
        var font = Assert.Single(signals, s => s.Key == "pdf-font:1");
        Assert.Equal((RiskStrength.High, "PDF check"), (font.Strength, font.Method));
    }

    // Graph -------------------------------------------------------------------------------------

    private static ClaimGraph.GraphLink Shop(string name) => new("repair shop", name.ToUpperInvariant().Replace(" ", ""), name);
    private static ClaimGraph.GraphLink Driver(string name) => new("other driver", name.ToUpperInvariant().Replace(" ", ""), name);

    [Fact]
    public void Three_customers_joined_through_a_shop_and_an_other_driver_are_a_ring_two_are_not()
    {
        var claims = new List<ClaimGraph.GraphClaim>
        {
            new(1, "CL24", 10, new() { Shop("Quick Fix Auto Body") }),
            new(2, "CL11", 20, new() { Shop("Quick Fix Auto Body"), Driver("M Torres NJ-KT4410") }),
            new(3, "CL19", 30, new() { Driver("M Torres NJ-KT4410") }),
            new(4, "CL02", 40, new() { Shop("Bayside Auto Body") }),
        };

        var ring = ClaimGraph.RingFor(1, claims)!;
        Assert.Equal(new[] { 10, 20, 30 }, ring.CustomerIds.OrderBy(x => x));
        Assert.Equal(new[] { "CL11", "CL19" }, ring.ClaimNumbers);
        Assert.Contains("This claim → same repair shop (Quick Fix Auto Body) → CL11", ring.Steps);
        Assert.Contains("CL11 → same other driver (M Torres NJ-KT4410) → CL19", ring.Steps);

        Assert.Null(ClaimGraph.RingFor(4, claims));
        Assert.Null(ClaimGraph.RingFor(1, claims.Take(2).ToList()));
    }

    // Isolation Forest --------------------------------------------------------------------------

    private static List<ClaimFeatures.Row> Ordinary(int count)
    {
        var random = new Random(7);
        return Enumerable.Range(1, count).Select(i => new ClaimFeatures.Row(i, new double[]
        {
            0.05 + random.NextDouble() * 0.1, 0.05 * random.NextDouble(), 120 + random.Next(200), random.Next(1, 6),
            random.Next(0, 2), 150 + random.Next(200), 0, 2 + random.Next(3), 1,
        })).ToList();
    }

    [Fact]
    public void The_forest_singles_out_an_outlier_and_says_what_is_out_of_line()
    {
        var rows = Ordinary(40);
        rows.Add(new ClaimFeatures.Row(99, new double[] { 0.92, 0.6, 6, 30, 3, 5, 2, 0, 0 }));

        var outlier = AnomalyCheck.Run(99, rows)!;
        Assert.Equal(41, outlier.ClaimsCompared);
        Assert.Equal(1.0, outlier.Percentile);
        Assert.True(outlier.Score >= AnomalyCheck.MinimumScore, $"outlier score {outlier.Score}");
        Assert.StartsWith("the amount is 92% of the car's value, higher than 100% of claims",
            outlier.Factors.First(f => f.Name == "Amount ÷ car value").Text);
        Assert.Contains(outlier.Factors, f => f.Text.StartsWith("it happened 6 days after the policy started"));

        var ordinary = rows.Where(r => r.ClaimId != 99).Select(r => AnomalyCheck.Run(r.ClaimId, rows)!).ToList();
        Assert.DoesNotContain(ordinary, r => r.Percentile >= AnomalyCheck.WorthKnowing && r.Score >= AnomalyCheck.MinimumScore);
        Assert.Null(AnomalyCheck.Run(1, Ordinary(AnomalyCheck.MinimumClaims - 1)));   // too few claims to compare
    }

    // Learning from outcomes --------------------------------------------------------------------

    [Fact]
    public async Task The_model_trains_only_with_enough_outcomes_and_then_scores_fraud_like_claims_higher()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var root = Path.Combine(Path.GetTempPath(), "claimsphere-fraud-" + Guid.NewGuid());
        var storage = new LocalFileStorage(root);
        try
        {
            seed.VehicleA.VehicleValue = 30000m;
            var policyStart = seed.PolicyA.EffectiveDate;
            var number = 0;
            void AddLabelled(bool fraud, int count)
            {
                for (var i = 0; i < count; i++)
                {
                    var claim = new Claim
                    {
                        Auto = new AutoClaimDetails { VehicleId = seed.VehicleA.Id },
                        ClaimNumber = $"CLM-F{++number}", CustomerId = seed.CustomerA.Id, PolicyId = seed.PolicyA.Id,
                        IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
                        // Fraud: a big amount soon after the policy started, reported late, no police report.
                        IncidentDate = policyStart.AddDays(fraud ? 3 + i : 150 + i),
                        CreatedAt = policyStart.AddDays(fraud ? 3 + i + 25 : 150 + i + 1).ToDateTime(TimeOnly.MinValue),
                        EstimatedLossAmount = fraud ? 22000m + i * 300 : 1500m + i * 120,
                        PoliceReportStatus = fraud ? PoliceReportStatus.NotAvailable : PoliceReportStatus.Available,
                        Status = fraud ? ClaimStatus.Denied : ClaimStatus.Closed,
                    };
                    context.Claims.Add(claim);
                    context.ClaimInvestigations.Add(new ClaimInvestigation
                    {
                        Claim = claim, Reason = "Test", OpenedByEmployeeId = seed.Adjuster.Id, ClosedAt = DateTime.UtcNow,
                        Outcome = fraud ? InvestigationOutcome.FraudConfirmed : InvestigationOutcome.Cleared, ClosedByEmployeeId = seed.Adjuster.Id,
                    });
                }
                context.SaveChanges();
            }
            var model = new FraudModel(context, storage);

            AddLabelled(fraud: true, 4);
            AddLabelled(fraud: false, 12);
            var early = await model.TrainAsync();
            Assert.Null(early.Model);   // 16 outcomes, only 4 fraud: still learning
            Assert.Equal((16, 4, 12), (early.Labels, early.FraudConfirmed, early.Cleared));

            AddLabelled(fraud: true, 6);
            var trained = await model.TrainAsync();
            Assert.NotNull(trained.Model);
            Assert.True(trained.Model!.Accuracy >= 0.8, $"accuracy {trained.Model.Accuracy}");
            var loaded = (await model.LoadAsync())!;

            var fraudLike = FraudModel.Score(loaded, new double[] { 0.8, double.NaN, 5, 25, 0, 5, 0, 0, 0 });
            var ordinary = FraudModel.Score(loaded, new double[] { 0.06, double.NaN, 160, 1, 0, 160, 0, 0, 1 });
            Assert.True(fraudLike.Probability > 0.7, $"fraud-like {fraudLike.Probability}");
            Assert.True(ordinary.Probability < 0.3, $"ordinary {ordinary.Probability}");
            Assert.Contains(fraudLike.Contributions.Take(3), c => c.Name == "Amount ÷ car value" && c.Effect > 0);

            var signal = Assert.Single(RiskSignals.Run(Inputs() with { Learned = fraudLike }), s => s.Key == "learned");
            Assert.Equal("Learned", signal.Method);
            Assert.StartsWith("Learned from 22 investigations adjusters closed (10 fraud confirmed, 12 cleared).", signal.Reason);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static RiskInputs Inputs() => new(
        new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = new Vehicle { Year = 2023, Make = "Toyota", Model = "RAV4", VIN = "2T3RWRFV3PW000321" } },
            Id = 1, ClaimNumber = "CLM-1", CustomerId = 1, IncidentDate = new DateOnly(2026, 6, 1), CreatedAt = new DateTime(2026, 6, 2),
            Policy = new Policy { PolicyNumber = "POL-1", EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31) },
        },
        new(), new(), new(), new(), new(), new DateTime(2026, 6, 2));
}
