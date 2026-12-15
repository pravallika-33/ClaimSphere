using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Smart intake, slice 1b: the claim details are built from what was read plus the customer's
// answers, with plain rules (no AI). One source → Verified; documents that disagree → Conflict;
// nothing → Missing; a value that fails a check → PleaseCheck; an answer → FromCustomer.
public class IntakeDraftBuilderTests
{
    private static readonly DateOnly Today = new(2026, 10, 6);

    private static readonly Vehicle Camry = new()
    {
        Id = 11, Year = 2024, Make = "Toyota", Model = "Camry", VIN = "4T1CS24C5RU000001", LicensePlate = "NJ-CM2401",
    };

    private static readonly Vehicle Bmw = new()
    {
        Id = 12, Year = 2025, Make = "BMW", Model = "X5", VIN = "5UXCS25X9S0000003", LicensePlate = "NJ-BX2503",
    };

    private static List<Policy> Policies(params Vehicle[] vehicles)
    {
        var policy = new Policy
        {
            Id = 1, PolicyNumber = "PA01", IsActive = true,
            EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31),
        };
        foreach (var vehicle in vehicles.Length == 0 ? new[] { Camry } : vehicles)
        {
            policy.PolicyVehicles.Add(new PolicyVehicle { Policy = policy, Vehicle = vehicle });
        }

        policy.Coverages.Add(new PolicyCoverage { Id = 101, CoverageType = CoverageType.Collision, IsIncluded = true, Deductible = 500m, Limit = 50000m });
        policy.Coverages.Add(new PolicyCoverage { Id = 102, CoverageType = CoverageType.Comprehensive, IsIncluded = true, Deductible = 500m, Limit = 50000m });
        policy.Coverages.Add(new PolicyCoverage { Id = 103, CoverageType = CoverageType.PropertyDamageLiability, IsIncluded = true, PerAccidentLimit = 50000m });
        policy.Coverages.Add(new PolicyCoverage { Id = 104, CoverageType = CoverageType.BodilyInjuryLiability, IsIncluded = true, PerPersonLimit = 50000m, PerAccidentLimit = 100000m });
        policy.Coverages.Add(new PolicyCoverage { Id = 105, CoverageType = CoverageType.RoadsideMobility, IsIncluded = true, Limit = 500m });
        return new List<Policy> { policy };
    }

    private static RepairEstimateExtraction Estimate(string? vin = "4T1CS24C5RU000001", string? dateOfLoss = "2026-10-02",
        string? typeOfLoss = "Collision - rear-ended", string? pointOfImpact = "Rear", decimal? total = 1640m) =>
        new("Bayside Auto Body", "E-24410", "2026-10-04", "Jordan Rivera", null, "PA01", vin, 2024, "Toyota", "Camry", total,
            new List<ExtractedRepairLine>
            {
                new("Rear bumper cover repair", RepairCategory.BodyExterior, 690m),
                new("Refinish rear bumper", RepairCategory.PaintRefinish, 560m),
                new("Rear parking sensor, right", RepairCategory.CalibrationElectronics, 390m),
            },
            new List<string>(), dateOfLoss, typeOfLoss, pointOfImpact, "NJ-CM2401");

    private static PoliceReportExtraction Police(string? date = "2026-10-02", string? zip = "08817", string? city = "Edison",
        bool? injuries = false, string? vin = "4T1CS24C5RU000001") =>
        new("MCPD-26-20412", date, "17:20", "Route 1 & Plainfield Ave, Edison, NJ 08817", "Route 1 & Plainfield Ave", city, "NJ", zip,
            "Rear-end", "Jordan Rivera", vin, "NJ-CM2401", "Driver of a 2019 Ford Escape", "Garden State Mutual",
            injuries, injuries == true ? "Passenger of Vehicle 2 complained of neck pain" : null, false, null, false,
            "Vehicle 1 was stopped at a red light. Vehicle 2 struck it from behind.", "Ofc. M. Brennan #2204", new List<string>());

    private static PhotoExtraction Photo(string? area = "Rear", string? plate = "NJ-CM2401", string? takenAt = "2026-10-02T17:35",
        bool? showsDamage = true, string? street = "Route 1", string? city = "Edison") =>
        new(showsDamage, area, "dented rear bumper", plate, takenAt, 40.5136, -74.3735, street, city, "NJ", "08817", new List<string>());

    private static IntakeBuildResult Build(RepairEstimateExtraction? estimate, PoliceReportExtraction? police,
        Dictionary<string, string>? answers = null, List<Policy>? policies = null, List<PhotoExtraction>? photos = null) =>
        IntakeDraftBuilder.Build(new IntakeSources("Jordan", policies ?? Policies(), estimate, police,
            answers ?? new Dictionary<string, string>(), Today, photos ?? new List<PhotoExtraction> { Photo() }));

    private static IEnumerable<string> OpenIds(IntakeBuildResult result) => result.Fields.Where(f => f.IsOpen).Select(f => f.Id);

    [Fact]
    public void AllDocuments_FillEverything_NothingToAsk()
    {
        var result = Build(Estimate(), Police());

        Assert.Empty(OpenIds(result));
        Assert.Empty(result.Blockers);
        var vehicle = result.Field(IntakeFieldIds.Vehicle)!;
        Assert.Equal(IntakeFieldStatus.Verified, vehicle.Status);
        Assert.Equal("11", vehicle.Value);
        Assert.Equal("VIN on estimate and VIN on police report and plate in your photo agree", vehicle.Source);
        Assert.Equal("Estimate and Photo agree", result.Field(IntakeFieldIds.DamagedArea)!.Source);
        Assert.Equal("1 photo", result.Field(IntakeFieldIds.Photos)!.Display);
        Assert.Equal("1", result.Field(IntakeFieldIds.Policy)!.Value);
        Assert.Equal("CollisionWithVehicleOrObject", result.Field(IntakeFieldIds.IncidentType)!.Value);
        Assert.Equal("Police report and Estimate agree", result.Field(IntakeFieldIds.IncidentDate)!.Source);
        Assert.Equal("2026-10-02", result.Field(IntakeFieldIds.IncidentDate)!.Value);
        Assert.Equal("17:20", result.Field(IntakeFieldIds.IncidentTime)!.Value);
        Assert.Equal("5:20 pm", result.Field(IntakeFieldIds.IncidentTime)!.Display);
        Assert.Equal("08817", result.Field(IntakeFieldIds.Zip)!.Value);
        Assert.Equal("Rear", result.Field(IntakeFieldIds.DamagedArea)!.Value);
        Assert.Equal("true", result.Field(IntakeFieldIds.OwnVehicleDamaged)!.Value);
        Assert.Equal("false", result.Field(IntakeFieldIds.NeededTowingOrRental)!.Value);
        Assert.Equal("MCPD-26-20412", result.Field(IntakeFieldIds.PoliceReport)!.Display);
        Assert.Equal("1640", result.Field(IntakeFieldIds.Estimate)!.Value);
        Assert.Null(result.Field(IntakeFieldIds.CostRange));
        Assert.Equal(new[] { "Collision · $500 deductible" }, result.Coverage);

        var description = result.Field(IntakeFieldIds.Description)!.Value!;
        Assert.StartsWith("Jordan's 2024 Toyota Camry was damaged at the rear in a collision on 2 Oct 2026 at Route 1 & Plainfield Ave, Edison.", description);
        Assert.Contains("The police report says: Vehicle 1 was stopped at a red light.", description);
        Assert.EndsWith("Bayside Auto Body estimates $1,640 for 3 repairs.", description);
    }

    [Fact]
    public void EstimateOnly_AsksWhatOnlyAPoliceReportWouldSay()
    {
        var result = Build(Estimate(), null);

        Assert.Equal(new[]
        {
            IntakeFieldIds.IncidentTime, IntakeFieldIds.Street, IntakeFieldIds.City, IntakeFieldIds.State, IntakeFieldIds.Zip,
            IntakeFieldIds.OtherPropertyDamaged, IntakeFieldIds.OtherPersonInjured, IntakeFieldIds.NeededTowingOrRental, IntakeFieldIds.PoliceReport,
        }, OpenIds(result));
        Assert.Equal(IntakeFieldStatus.Verified, result.Field(IntakeFieldIds.IncidentDate)!.Status);
        Assert.Equal("Estimate", result.Field(IntakeFieldIds.IncidentDate)!.Source);
        Assert.DoesNotContain("police report", result.Field(IntakeFieldIds.Description)!.Value!);
    }

    [Fact]
    public void DatesDisagree_IsAConflict_UntilTheCustomerPicks()
    {
        var result = Build(Estimate(dateOfLoss: "2026-10-04"), Police(date: "2026-09-29"));

        var date = result.Field(IntakeFieldIds.IncidentDate)!;
        Assert.Equal(IntakeFieldStatus.Conflict, date.Status);
        Assert.Equal(new[] { ("2026-09-29", "Police report"), ("2026-10-04", "Estimate") }, date.Options!.Select(o => (o.Value, o.Source!)));
        Assert.Contains(IntakeFieldIds.IncidentDate, OpenIds(result));

        var answered = Build(Estimate(dateOfLoss: "2026-10-04"), Police(date: "2026-09-29"),
            new Dictionary<string, string> { [IntakeFieldIds.IncidentDate] = "2026-09-29" });
        var picked = answered.Field(IntakeFieldIds.IncidentDate)!;
        Assert.Equal(IntakeFieldStatus.FromCustomer, picked.Status);
        Assert.Equal("You chose this; your adjuster sees both documents", picked.Source);
        Assert.Equal("2026-09-29 / 2026-10-04", picked.OriginalValue);
        Assert.Empty(OpenIds(answered));
    }

    [Fact]
    public void VinNotOnThePolicy_AsksWhichCar()
    {
        var result = Build(Estimate(vin: "WRONGVIN000000000"), Police(vin: "4T1CS24C5RU000001"));

        var vehicle = result.Field(IntakeFieldIds.Vehicle)!;
        Assert.Equal(IntakeFieldStatus.PleaseCheck, vehicle.Status);
        Assert.Contains("Estimate shows VIN WRONGVIN000000000, which isn't one of your insured cars", vehicle.Help);
        Assert.Null(result.Field(IntakeFieldIds.Policy));
        Assert.Empty(result.Coverage);
    }

    [Fact]
    public void NoIdentifiers_OneCar_IsUsed_TwoCars_AreAsked()
    {
        var police = Police(vin: null) with { Plate = null };
        var noPlate = new List<PhotoExtraction> { Photo(plate: null) };

        var single = Build(null, police, photos: noPlate);
        Assert.Equal(IntakeFieldStatus.Verified, single.Field(IntakeFieldIds.Vehicle)!.Status);
        Assert.Equal("Your only insured car", single.Field(IntakeFieldIds.Vehicle)!.Source);

        var two = Build(null, police, policies: Policies(Camry, Bmw), photos: noPlate);
        var vehicle = two.Field(IntakeFieldIds.Vehicle)!;
        Assert.Equal(IntakeFieldStatus.Missing, vehicle.Status);
        Assert.Equal(new[] { "11", "12" }, vehicle.Options!.Select(o => o.Value));

        var picked = Build(null, police, new Dictionary<string, string> { [IntakeFieldIds.Vehicle] = "12" }, Policies(Camry, Bmw), noPlate);
        Assert.Equal("2025 BMW X5 · NJ-BX2503", picked.Field(IntakeFieldIds.Vehicle)!.Display);

        var foreign = Build(null, police, new Dictionary<string, string> { [IntakeFieldIds.Vehicle] = "999" }, Policies(Camry, Bmw), noPlate);
        Assert.Equal(IntakeFieldStatus.PleaseCheck, foreign.Field(IntakeFieldIds.Vehicle)!.Status);
    }

    [Theory]
    [InlineData("2025-12-30", "outside your policy period")]
    [InlineData("2026-10-20", "in the future")]
    public void DateThatFailsAPolicyCheck_IsPleaseCheck(string date, string expected)
    {
        var result = Build(Estimate(dateOfLoss: date), Police(date: date));

        var field = result.Field(IntakeFieldIds.IncidentDate)!;
        Assert.Equal(IntakeFieldStatus.PleaseCheck, field.Status);
        Assert.Contains(expected, field.Help);
    }

    [Fact]
    public void HighwayReport_AsksOnlyForTheZip_AndValidatesTheAnswer()
    {
        Assert.Equal(new[] { IntakeFieldIds.Zip }, OpenIds(Build(Estimate(), Police(zip: null))));
        Assert.Contains("doesn't give a ZIP code", Build(Estimate(), Police(zip: null)).Field(IntakeFieldIds.Zip)!.Help);

        var bad = Build(Estimate(), Police(zip: null), new Dictionary<string, string> { [IntakeFieldIds.Zip] = "123" });
        Assert.Equal(IntakeFieldStatus.PleaseCheck, bad.Field(IntakeFieldIds.Zip)!.Status);

        var good = Build(Estimate(), Police(zip: null), new Dictionary<string, string> { [IntakeFieldIds.Zip] = "08840" });
        Assert.Empty(OpenIds(good));
        Assert.Equal(IntakeFieldStatus.FromCustomer, good.Field(IntakeFieldIds.Zip)!.Status);
    }

    [Fact]
    public void NoEstimateYet_AsksForARoughCostRange()
    {
        var pending = new Dictionary<string, string> { [IntakeFieldIds.Estimate] = IntakeDocumentAnswers.Pending };

        var result = Build(null, Police(), pending);
        Assert.Equal("Pending · add it when you get it", result.Field(IntakeFieldIds.Estimate)!.Display);
        Assert.Equal(IntakeFieldStatus.Missing, result.Field(IntakeFieldIds.CostRange)!.Status);
        Assert.Contains("A repair estimate will follow.", result.Field(IntakeFieldIds.Description)!.Value);

        pending[IntakeFieldIds.CostRange] = IntakeCostRanges.From3000To10000;
        pending[IntakeFieldIds.DamagedArea] = "Rear";
        pending[IntakeFieldIds.OwnVehicleDamaged] = "true";
        var answered = Build(null, Police(), pending);
        Assert.Empty(OpenIds(answered));
        Assert.Equal("$3,000 – $10,000", answered.Field(IntakeFieldIds.CostRange)!.Display);
    }

    [Fact]
    public void InjuriesInThePoliceReport_AreCheckedWithTheCustomer()
    {
        var injured = Build(Estimate(), Police(injuries: true)).Field(IntakeFieldIds.OtherPersonInjured)!;

        Assert.Equal(IntakeFieldStatus.PleaseCheck, injured.Status);
        Assert.Contains("neck pain", injured.Help);
    }

    [Fact]
    public void ChangingAVerifiedValue_KeepsTheDocumentsValueForTheAdjuster()
    {
        var result = Build(Estimate(), Police(), new Dictionary<string, string> { [IntakeFieldIds.IncidentTime] = "17:40" });

        var time = result.Field(IntakeFieldIds.IncidentTime)!;
        Assert.Equal(IntakeFieldStatus.FromCustomer, time.Status);
        Assert.Equal("Changed by you", time.Source);
        Assert.Equal("17:20", time.OriginalValue);
    }

    [Fact]
    public void Hail_NeedsNoOtherPartyQuestions_AndIsComprehensive()
    {
        var hailPhoto = new List<PhotoExtraction> { Photo(area: "Hood and roof") };
        var result = Build(Estimate(typeOfLoss: "Hail", pointOfImpact: "Hood and roof"), null,
            new Dictionary<string, string> { [IntakeFieldIds.PoliceReport] = IntakeDocumentAnswers.NotAvailable }, photos: hailPhoto);

        Assert.Equal("false", result.Field(IntakeFieldIds.OtherPropertyDamaged)!.Value);
        Assert.Equal("Weather damage", result.Field(IntakeFieldIds.OtherPropertyDamaged)!.Source);
        Assert.Equal("No report was made", result.Field(IntakeFieldIds.PoliceReport)!.Display);

        var answered = Build(Estimate(typeOfLoss: "Hail", pointOfImpact: "Hood and roof"), null, new Dictionary<string, string>
        {
            [IntakeFieldIds.PoliceReport] = IntakeDocumentAnswers.NotAvailable, [IntakeFieldIds.IncidentTime] = "15:00",
            [IntakeFieldIds.Street] = "22 Lake St", [IntakeFieldIds.City] = "Woodbridge", [IntakeFieldIds.State] = "nj", [IntakeFieldIds.Zip] = "07095",
            [IntakeFieldIds.OtherPersonInjured] = "false", [IntakeFieldIds.NeededTowingOrRental] = "false",
        }, photos: hailPhoto);
        Assert.Empty(OpenIds(answered));
        Assert.Equal("NJ", answered.Field(IntakeFieldIds.State)!.Display);
        Assert.Equal(new[] { "Comprehensive · $500 deductible" }, answered.Coverage);
    }

    [Fact]
    public void NothingHappened_IsABlocker()
    {
        var result = Build(Estimate(), Police(), new Dictionary<string, string> { [IntakeFieldIds.OwnVehicleDamaged] = "false" });

        Assert.Contains(result.Blockers, b => b.StartsWith("Tell us at least one thing that happened"));
    }

    [Fact]
    public void PhotosOnly_FillWhatTheySee_AndSuggestWhenAndWhere()
    {
        var photos = new List<PhotoExtraction> { Photo(plate: null, takenAt: "2026-10-05T18:10", street: "Oak Tree Rd") };

        var result = Build(null, null, policies: Policies(Camry, Bmw), photos: photos);

        Assert.Equal(IntakeFieldStatus.Missing, result.Field(IntakeFieldIds.Vehicle)!.Status);
        Assert.Equal(("Rear", "Photo"), (result.Field(IntakeFieldIds.DamagedArea)!.Value, result.Field(IntakeFieldIds.DamagedArea)!.Source));
        Assert.Equal(("true", "Photo"), (result.Field(IntakeFieldIds.OwnVehicleDamaged)!.Value, result.Field(IntakeFieldIds.OwnVehicleDamaged)!.Source));

        var date = result.Field(IntakeFieldIds.IncidentDate)!;
        Assert.Equal(IntakeFieldStatus.Missing, date.Status);
        Assert.Equal(("2026-10-05", "5 Oct 2026", "When your photos were taken"), (date.Suggestion, date.SuggestionDisplay, date.SuggestionSource));
        Assert.Equal(("18:10", "6:10 pm"), (result.Field(IntakeFieldIds.IncidentTime)!.Suggestion, result.Field(IntakeFieldIds.IncidentTime)!.SuggestionDisplay));
        Assert.Equal("Oak Tree Rd", result.Field(IntakeFieldIds.Street)!.Suggestion);
        Assert.Equal("08817", result.Field(IntakeFieldIds.Zip)!.Suggestion);
        Assert.Contains(IntakeFieldIds.Estimate, OpenIds(result));
        Assert.Contains(IntakeFieldIds.PoliceReport, OpenIds(result));
        Assert.Empty(result.Blockers);
    }

    [Fact]
    public void Suggestions_AreNeverPutOnValuesTheDocumentsGave()
    {
        var result = Build(Estimate(), Police());

        Assert.Null(result.Field(IntakeFieldIds.IncidentDate)!.Suggestion);
        Assert.Null(result.Field(IntakeFieldIds.IncidentTime)!.Suggestion);
        Assert.Null(result.Field(IntakeFieldIds.Street)!.Suggestion);
    }

    [Fact]
    public void APlateInAPhoto_PicksTheCar_ButAMisreadPlateIsIgnored()
    {
        var bmw = Build(null, null, policies: Policies(Camry, Bmw), photos: new List<PhotoExtraction> { Photo(plate: "NJ BX 2503") });
        Assert.Equal(("12", "plate in your photo"), (bmw.Field(IntakeFieldIds.Vehicle)!.Value, bmw.Field(IntakeFieldIds.Vehicle)!.Source));

        var misread = Build(null, null, policies: Policies(Camry, Bmw), photos: new List<PhotoExtraction> { Photo(plate: "NJ-8X25O3") });
        Assert.Equal(IntakeFieldStatus.Missing, misread.Field(IntakeFieldIds.Vehicle)!.Status);
    }

    [Fact]
    public void NoPhotos_AsksWhetherTheyComeLater()
    {
        var result = Build(Estimate(), Police(), photos: new List<PhotoExtraction>());
        Assert.Equal(new[] { IntakeFieldIds.Photos }, OpenIds(result));
        Assert.Equal("Estimate", result.Field(IntakeFieldIds.DamagedArea)!.Source);

        var later = Build(Estimate(), Police(), new Dictionary<string, string> { [IntakeFieldIds.Photos] = IntakeDocumentAnswers.Pending },
            photos: new List<PhotoExtraction>());
        Assert.Empty(OpenIds(later));
        Assert.Equal("Pending · add it when you get it", later.Field(IntakeFieldIds.Photos)!.Display);
    }

    [Fact]
    public void NothingRead_AsksEverything_WithoutBlocking()
    {
        // e.g. every reading failed while the AI was unavailable: the customer answers instead.
        var result = Build(null, null, photos: new List<PhotoExtraction>());

        Assert.Empty(result.Blockers);
        Assert.Contains(IntakeFieldIds.IncidentDate, OpenIds(result));
    }

    [Theory]
    [InlineData("Rear-end", "CollisionWithVehicleOrObject")]
    [InlineData("Collision - sideswipe", "CollisionWithVehicleOrObject")]
    [InlineData("Hail", "WeatherOrNaturalEvent")]
    [InlineData("Vandalism - keyed doors", "Vandalism")]
    [InlineData("Vehicle stolen", "Theft")]
    [InlineData("Glass breakage", null)]
    [InlineData(null, null)]
    public void IncidentTypeWording_IsMapped(string? text, string? expected)
    {
        Assert.Equal(expected, IntakeDraftBuilder.MapIncidentType(text));
    }

    [Theory]
    [InlineData("Front", "Front")]
    [InlineData("Right side", "Right side")]
    [InlineData("Left side (driver)", "Left side")]
    [InlineData("Hood and roof", "Hood and roof")]
    [InlineData("Windshield", "Glass")]
    [InlineData("Undercarriage", "Other")]
    public void PointOfImpactWording_IsMapped(string text, string expected)
    {
        Assert.Equal(expected, IntakeDraftBuilder.MapDamagedArea(text));
    }
}

// The intake endpoints: the draft's owner only, answers merged and validated, unknown ids ignored.
public class IntakeEndpointTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-intake-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private ClaimDraftsController Controller(ApplicationDbContext context, int customerId)
    {
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) };
        var storage = new LocalFileStorage(_storageRoot);
        return new ClaimDraftsController(context, storage,
            new ClaimCreationService(context, new AssignmentService(context), new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext }), new TestNumberGenerator()),
            TestDraftReader.WithoutAi(context, storage), new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static ClaimDraft DraftWithReadEstimate(ApplicationDbContext context, Customer customer)
    {
        var draft = new ClaimDraft { CustomerId = customer.Id };
        context.ClaimDrafts.Add(draft);
        context.SaveChanges();
        context.ClaimDraftDocuments.Add(new ClaimDraftDocument
        {
            ClaimDraftId = draft.Id, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf", StoragePath = "x",
            ReadStatus = DocumentAnalysisStatus.Completed, ReadAt = DateTime.UtcNow,
            ExtractedJson = """
                {"shopName":"Bayside Auto Body","vin":"TESTVINA000000001","total":1640,"dateOfLoss":"2026-09-02",
                 "typeOfLoss":"Collision","pointOfImpact":"Rear","lines":[],"warnings":[]}
                """,
        });
        context.SaveChanges();
        return draft;
    }

    private static IntakeDraftDto Dto(IActionResult result) => Assert.IsType<IntakeDraftDto>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task Get_BuildsFromTheReadingAndTheCustomersPolicies()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = DraftWithReadEstimate(context, seed.CustomerA);

        var dto = Dto(await Controller(context, seed.CustomerA.Id).GetIntake(draft.Id, default));

        var vehicle = dto.Fields.Single(f => f.Id == IntakeFieldIds.Vehicle);
        Assert.Equal(seed.VehicleA.Id.ToString(), vehicle.Value);
        Assert.Equal(IntakeFieldStatus.Verified, vehicle.Status);
        Assert.Equal("2026-09-02", dto.Fields.Single(f => f.Id == IntakeFieldIds.IncidentDate).Value);
        Assert.False(dto.ReadyToSubmit);
        Assert.True(dto.QuestionsLeft > 0);
        Assert.Single(dto.Documents);
    }

    [Fact]
    public async Task Put_MergesAnswers_IgnoresUnknownIds_AndNullRemoves()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = DraftWithReadEstimate(context, seed.CustomerA);
        var controller = Controller(context, seed.CustomerA.Id);

        await controller.SaveIntakeAnswers(draft.Id, new SaveIntakeAnswersRequest(new Dictionary<string, string?>
        {
            [IntakeFieldIds.IncidentTime] = "09:15", [IntakeFieldIds.Zip] = "08817", ["payableAmount"] = "99999",
        }), default);
        var dto = Dto(await controller.SaveIntakeAnswers(draft.Id, new SaveIntakeAnswersRequest(new Dictionary<string, string?>
        {
            [IntakeFieldIds.Zip] = null,
        }), default));

        var stored = IntakeDraftService.ReadAnswers(context.ClaimDrafts.Single());
        Assert.Equal(new[] { IntakeFieldIds.IncidentTime }, stored.Keys);
        Assert.Equal("9:15 am", dto.Fields.Single(f => f.Id == IntakeFieldIds.IncidentTime).Display);
        Assert.Equal(IntakeFieldStatus.Missing, dto.Fields.Single(f => f.Id == IntakeFieldIds.Zip).Status);
    }

    [Fact]
    public async Task AnotherCustomersDraft_IsForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = DraftWithReadEstimate(context, seed.CustomerA);
        var controller = Controller(context, seed.CustomerB.Id);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await controller.GetIntake(draft.Id, default)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await controller.SaveIntakeAnswers(draft.Id,
            new SaveIntakeAnswersRequest(new Dictionary<string, string?> { [IntakeFieldIds.Zip] = "08817" }), default)).StatusCode);
        Assert.Null(context.ClaimDrafts.Single().IntakeAnswersJson);
    }

    [Fact]
    public async Task DraftWithoutDocuments_IsABlocker()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = new ClaimDraft { CustomerId = seed.CustomerA.Id };
        context.ClaimDrafts.Add(draft);
        context.SaveChanges();

        var dto = Dto(await Controller(context, seed.CustomerA.Id).GetIntake(draft.Id, default));

        Assert.Equal("Add at least one document, or fill in the form yourself.", dto.Blockers[0]);
        Assert.False(dto.ReadyToSubmit);
    }

    [Fact]
    public async Task UnreadDocument_IsABlocker()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = DraftWithReadEstimate(context, seed.CustomerA);
        context.ClaimDraftDocuments.Add(new ClaimDraftDocument { ClaimDraftId = draft.Id, DocumentType = ClaimDocumentType.PoliceReport, FileName = "r.pdf", StoragePath = "y" });
        context.SaveChanges();

        var dto = Dto(await Controller(context, seed.CustomerA.Id).GetIntake(draft.Id, default));

        Assert.Equal("Some documents haven't been read yet.", dto.Blockers[0]);
    }

    // Reporting by documents shows the form's early checks as soon as there's a policy and a date.
    [Fact]
    public async Task The_early_eligibility_checks_run_on_the_documents_and_block_a_car_not_yet_covered()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = DraftWithReadEstimate(context, seed.CustomerA);
        var controller = Controller(context, seed.CustomerA.Id);

        var ok = Dto(await controller.GetIntake(draft.Id, default));
        Assert.Equal(new[] { "Policy is yours and active", "Incident date is in the policy period", "Car covered on the incident date" },
            ok.Eligibility!.Select(c => c.Label));
        Assert.All(ok.Eligibility!, c => Assert.True(c.Passed));

        // The car joined the policy after the date on the estimate.
        context.PolicyVehicles.Single(pv => pv.VehicleId == seed.VehicleA.Id && pv.PolicyId == seed.PolicyA.Id).CoveredFrom = new DateOnly(2026, 9, 15);
        context.SaveChanges();
        var blocked = Dto(await controller.GetIntake(draft.Id, default));
        var car = blocked.Eligibility!.Single(c => c.Label == "Car covered on the incident date");
        Assert.False(car.Passed);
        Assert.Contains("is covered on this policy from Sep 15, 2026", car.Message);
        Assert.Contains(car.Message, blocked.Blockers);
        Assert.False(blocked.ReadyToSubmit);
    }
}
