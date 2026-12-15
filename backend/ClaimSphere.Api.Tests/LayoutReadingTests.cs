using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Known layouts are read with plain rules (no AI): every sample estimate, supplement and police
// report in sample-documents must read cleanly, and anything else must be left to the AI.
public class LayoutReadingTests
{
    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "sample-documents");
            if (Directory.Exists(path)) return path;
        }
        throw new DirectoryNotFoundException("sample-documents not found.");
    }

    private static string Text(string relative) => EstimateContent.ExtractPdfText(File.ReadAllBytes(Path.Combine(Root(), relative)))!;

    private static IEnumerable<string> SamplePdfs(string nameContains)
    {
        var root = Root();
        // Car documents only: live/ is generated per claim, home/ holds home documents (read from 4c on).
        // Folders are checked inside sample-documents only: CI checks out under /home/runner/...
        return Directory.EnumerateFiles(root, "*.pdf", SearchOption.AllDirectories)
            .Where(f =>
            {
                var folders = Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar);
                return !folders.Contains("live") && !folders.Contains("home")
                    && Path.GetFileName(f).Contains(nameContains, StringComparison.OrdinalIgnoreCase);
            });
    }

    [Fact]
    public void EverySampleEstimate_IsReadByRules_AndItsLinesAddUpToItsTotal()
    {
        var files = SamplePdfs("estimate").Concat(SamplePdfs("supplement")).ToList();
        Assert.True(files.Count >= 15, $"expected the sample estimates, found {files.Count}");

        foreach (var file in files)
        {
            var reading = LayoutReading.ReadEstimate(EstimateContent.ExtractPdfText(File.ReadAllBytes(file))!);
            Assert.True(reading is not null, $"{Path.GetFileName(file)} was not read");
            Assert.Equal(reading!.Total, reading.Lines.Sum(l => l.Amount));
            Assert.NotNull(reading.Vin);
            Assert.All(reading.Lines, l => Assert.DoesNotMatch(@"\b(Body|Refinish|Lighting|Glass|ADAS)$", l.Description));
        }
    }

    [Fact]
    public void EverySamplePoliceReport_IsReadByRules()
    {
        var files = SamplePdfs("police-report").ToList();
        Assert.True(files.Count >= 8, $"expected the sample police reports, found {files.Count}");

        foreach (var file in files)
        {
            var reading = LayoutReading.ReadPoliceReport(EstimateContent.ExtractPdfText(File.ReadAllBytes(file))!);
            Assert.True(reading is not null, $"{Path.GetFileName(file)} was not read");
            Assert.NotNull(reading!.ReportNumber);
            Assert.NotNull(reading.Date);
            Assert.NotNull(reading.Time);
            Assert.NotNull(reading.Vin);
            Assert.NotNull(reading.Narrative);
        }
    }

    [Fact]
    public void PoliceReport_FieldsAreRead()
    {
        var r = LayoutReading.ReadPoliceReport(Text("intake/1-jordan-rear-end-complete/camry-police-report.pdf"))!;

        Assert.Equal(("MCPD-26-20412", "2026-10-02", "17:20"), (r.ReportNumber, r.Date, r.Time));
        Assert.Equal(("Route 1 & Plainfield Ave", "Edison", "NJ", "08817"), (r.Street, r.City, r.State, r.Zip));
        Assert.Equal("Rear-end", r.CrashType);
        Assert.Equal(("Jordan Rivera", "4T1CS24C5RU000001", "NJ-CM2401"), (r.DriverName, r.Vin, r.Plate));
        Assert.Equal("Driver of a 2019 Ford Escape; admitted following too closely.", r.OtherParty);
        Assert.Equal("Garden State Mutual", r.OtherInsurer);
        Assert.Equal((false, false, false), (r.Injuries, r.OtherPropertyDamaged, r.Towed));
        Assert.StartsWith("Vehicle 1 was stopped at a red light.", r.Narrative);
        Assert.Equal("Ofc. M. Brennan #2204", r.Officer);
    }

    [Fact]
    public void PoliceReport_LocationsWithoutAZipOrCity_AreKeptAsPrinted()
    {
        var highway = LayoutReading.ReadPoliceReport(Text("intake/3-marcus-sideswipe-report-later/later/model-y-police-report.pdf"))!;
        Assert.Equal(("US-9 Southbound near Exit 135", "Woodbridge", "NJ", null), (highway.Street, highway.City, highway.State, highway.Zip));

        var freeway = LayoutReading.ReadPoliceReport(Text("CL03/to-upload/bmw-x5-police-report.pdf"))!;
        Assert.Equal(("Route 9 Freeway, Northbound", null, null, null), (freeway.Street, freeway.City, freeway.State, freeway.Zip));
        Assert.True(freeway.Towed);
    }

    [Fact]
    public void PoliceReport_InjuriesAndPropertyDamage_KeepTheirDetails()
    {
        var r = LayoutReading.ReadPoliceReport(Text("CL13/attached/civic-police-report.pdf"))!;

        Assert.True(r.Injuries);
        Assert.Equal("Driver evaluated on scene and released", r.InjuryDetails);
        Assert.True(r.OtherPropertyDamaged);
        Assert.Equal("Guardrail, I-287 near Exit 10", r.OtherPropertyDetails);
        Assert.Null(r.OtherInsurer); // "Not known"
    }

    [Fact]
    public void Estimate_LinesTypesAndLossDetailsAreRead()
    {
        var e = LayoutReading.ReadEstimate(Text("intake/1-jordan-rear-end-complete/camry-repair-estimate.pdf"))!;

        Assert.Equal(("Bayside Auto Body", "E-24410", "2026-10-04"), (e.ShopName, e.EstimateNumber, e.EstimateDate));
        Assert.Equal(("Jordan Rivera", null, "PA01"), (e.CustomerName, e.ClaimNumber, e.PolicyNumber));
        Assert.Equal(("4T1CS24C5RU000001", "NJ-CM2401", 2024, "Toyota", "Camry"), (e.Vin, e.Plate, e.VehicleYear, e.VehicleMake, e.VehicleModel));
        Assert.Equal(("2026-10-02", "Collision - rear-ended", "Rear"), (e.DateOfLoss, e.TypeOfLoss, e.PointOfImpact));
        Assert.Equal(1640m, e.Total);
        Assert.Equal(new[]
        {
            ("Rear bumper cover repair", (RepairCategory?)RepairCategory.BodyExterior, 690m),
            ("Refinish rear bumper", RepairCategory.PaintRefinish, 560m),
            ("Rear parking sensor, right", RepairCategory.CalibrationElectronics, 390m), // type wrapped onto the next line
        }, e.Lines.Select(l => (l.Description, l.Category, l.Amount)));
    }

    [Fact]
    public void Estimate_OtherTypesHaveNoCategory_AndASupplementHasNoLossDetails()
    {
        var civic = LayoutReading.ReadEstimate(Text("CL13/attached/civic-repair-estimate.pdf"))!;
        Assert.Equal("CL13", civic.ClaimNumber);
        Assert.Equal(24200m, civic.Total);
        Assert.Null(civic.Lines.Single(l => l.Description.StartsWith("Frame")).Category);
        Assert.Null(civic.Lines.Single(l => l.Description.StartsWith("Airbag")).Category);

        var supplement = LayoutReading.ReadEstimate(Text("CL03/to-upload/bmw-x5-supplement-1.pdf"))!;
        Assert.Equal("S-30982-1", supplement.EstimateNumber);
        Assert.Null(supplement.DateOfLoss);
        Assert.Equal(1500m, supplement.Total);
    }

    [Fact]
    public void UnknownLayouts_AreLeftToTheAi()
    {
        var police = Text("intake/1-jordan-rear-end-complete/camry-police-report.pdf");
        var estimate = Text("intake/1-jordan-rear-end-complete/camry-repair-estimate.pdf");

        Assert.Null(LayoutReading.ReadEstimate(police));
        Assert.Null(LayoutReading.ReadPoliceReport(estimate));
        Assert.Null(LayoutReading.ReadEstimate("ACME BODY SHOP\nQuote 123\nBumper 500\nTotal 500"));
        Assert.Null(LayoutReading.ReadEstimate(estimate.Replace("$1,640.00", "$9,999.00")));   // lines don't add up
        Assert.Null(LayoutReading.ReadEstimate(estimate.Replace(" Refinish $560.00", " Upholstery $560.00"))); // unknown line type
    }
}
