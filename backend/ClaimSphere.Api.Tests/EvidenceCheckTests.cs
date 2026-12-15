using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// B1: the evidence check compares the customer's story with the police report, the estimate and
// the photos, and the adjuster can explain what doesn't fit. Information only, never a block.
public class EvidenceCheckTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Day = new(2026, 10, 3);

    private static Claim Story(string description = "I was stopped at a red light and was rear-ended.", IncidentType type = IncidentType.CollisionWithVehicleOrObject,
        string? area = null) => new()
    {
        Auto = new AutoClaimDetails { Vehicle = new Vehicle { Year = 2022, Make = "Toyota", Model = "Camry", VIN = "TESTVINA000000001", LicensePlate = "TS-A001" }, DamagedArea = area },
        Id = 1, IncidentType = type, IncidentTypeLabel = "", IncidentDescription = description, IncidentDate = Day, IncidentTime = new TimeOnly(17, 30),
        IncidentLocation = "Oak Tree Rd & Grove Ave, Edison, NJ 08820",
    };

    private static RepairEstimateExtraction Estimate(string? impact = "Rear", string? written = "2026-10-04", string? loss = "2026-10-03",
        string? typeOfLoss = "Collision", string? vin = "TESTVINA000000001", params string[] lines) =>
        new("Raritan Auto Body", "RS-2304", written, "Jordan", null, null, vin, 2022, "Toyota", "Camry", 3460m,
            (lines.Length == 0 ? new[] { "Rear bumper cover", "Trunk lid", "Tail lamp" } : lines).Select(l => new ExtractedRepairLine(l, null, 500m)).ToList(),
            new List<string>(), loss, typeOfLoss, impact, null);

    private static PoliceReportExtraction Police(string narrative = "Vehicle 1 was stopped at a red light. Vehicle 2 struck it from behind.",
        string? date = "2026-10-03", string? city = "Edison", string? zip = "08820", string? crashType = "Rear-end", string? vin = "TESTVINA000000001") =>
        new("EPD-26-1190", date, "17:25", "Oak Tree Rd & Grove Ave", "Oak Tree Rd", city, "NJ", zip, crashType, "Jordan", vin, null, "T. Nguyen", "Geico",
            false, null, true, null, false, narrative, "R. Malik", new List<string>());

    private static PhotoExtraction Photo(string? area = "Rear", string? taken = "2026-10-03T17:41", string? city = "Edison", string? zip = "08820") =>
        new(true, area, "Rear bumper pushed in", null, taken, 40.5, -74.3, null, city, "NJ", zip, new List<string>());

    private static EvidenceInputs Inputs(Claim claim, RepairEstimateExtraction? estimate = null, PoliceReportExtraction? police = null,
        params PhotoExtraction[] photos) =>
        new(claim,
            estimate is null ? null : new EvidenceDocument<RepairEstimateExtraction>(10, "estimate.pdf", estimate),
            police is null ? null : new EvidenceDocument<PoliceReportExtraction>(11, "police.pdf", police),
            photos.Select((p, i) => new EvidenceDocument<PhotoExtraction>(20 + i, $"IMG_{i + 1}.jpg", p)).ToList());

    private static EvidenceCheckResult Run(Claim claim, RepairEstimateExtraction? estimate = null, PoliceReportExtraction? police = null,
        params PhotoExtraction[] photos) => EvidenceCheck.Run(Inputs(claim, estimate, police, photos));

    // Collision with a $500 deductible, no Comprehensive (like Daniel's policy).
    private static readonly List<PolicyCoverage> NoComprehensive = new()
    {
        new() { CoverageType = CoverageType.Collision, IsIncluded = true, Deductible = 500m, Limit = 15000m },
        new() { CoverageType = CoverageType.Comprehensive, IsIncluded = false },
    };

    private static WeatherRecord Storm => new(new WeatherDay(Day, true, true, 70, 18, 0, "2 pm–5 pm"), "Edison, New Jersey");
    private static WeatherRecord Calm => new(new WeatherDay(Day, false, false, 20, 0, 0, null), "Edison, New Jersey");

    [Fact]
    public void Story_and_documents_that_agree_are_consistent()
    {
        var result = Run(Story(), Estimate(), Police(), Photo(), Photo());

        Assert.Equal(EvidenceStatus.Consistent, result.Status);
        Assert.Empty(result.Findings);
        Assert.Equal(5, result.Topics.Count);
        Assert.All(result.Topics, t => Assert.DoesNotContain(t.Cells, c => c.Mark == EvidenceMark.DoesNotFit));
    }

    [Fact]
    public void Front_repairs_on_a_rear_end_story_are_flagged_against_the_estimate()
    {
        var result = Run(Story(), Estimate(impact: null, lines: new[] { "Front bumper cover", "Grille", "Hood panel", "Headlamp assembly LH" }), Police(), Photo());

        var finding = Assert.Single(result.Findings);
        Assert.Equal("area", finding.Key);
        Assert.StartsWith("The estimate repairs the front", finding.Title);
        Assert.Contains("everything else points to the rear", finding.Title);
        Assert.Equal(new[] { 10 }, finding.DocumentIds);
        var area = result.Topics.Single(t => t.Name == EvidenceCheck.TopicArea);
        Assert.Equal(EvidenceMark.DoesNotFit, area.Cells[2].Mark);
        Assert.Equal(EvidenceMark.Fits, area.Cells[0].Mark);
        Assert.Equal(EvidenceStatus.ToLookAt, result.Status);
    }

    [Fact]
    public void A_chain_collision_with_front_and_rear_damage_is_not_flagged()
    {
        var result = Run(Story("Struck from behind and pushed into the vehicle ahead."), Estimate(impact: "Front and rear"),
            Police("Vehicle 1 was struck from behind and pushed into the vehicle ahead."), Photo("Front"), Photo("Rear"));

        Assert.DoesNotContain(result.Findings, f => f.Key == "area");
    }

    [Fact]
    public void An_even_split_names_no_odd_source()
    {
        var result = Run(Story(), Estimate(impact: "Front"), Police(), Photo("Front"));

        var finding = Assert.Single(result.Findings);
        Assert.Equal("The evidence disagrees on which end of the car was damaged", finding.Title);
    }

    [Fact]
    public void An_estimate_written_before_the_incident_is_flagged()
    {
        var result = Run(Story(), Estimate(written: "2026-09-30"), Police());

        var finding = Assert.Single(result.Findings);
        Assert.Equal("estimate-date", finding.Key);
        Assert.Equal("The estimate is dated 3 days before the incident", finding.Title);
    }

    [Fact]
    public void A_photo_taken_before_the_incident_somewhere_else_is_one_finding()
    {
        var result = Run(Story(), Estimate(), Police(), Photo(taken: "2026-09-27T11:03", city: "Newark", zip: "07102"), Photo());

        var finding = Assert.Single(result.Findings);
        Assert.Equal("photo:20", finding.Key);
        Assert.Contains("6 days before the incident", finding.Title);
        Assert.Contains("taken in Newark, NJ 07102", finding.Title);
    }

    [Fact]
    public void A_photo_long_after_the_incident_is_flagged_but_a_few_days_later_is_fine()
    {
        Assert.Empty(Run(Story(), Estimate(), Police(), Photo(taken: "2026-10-10T09:00")).Findings);
        Assert.Contains("after the incident", Assert.Single(Run(Story(), Estimate(), Police(), Photo(taken: "2026-11-20T09:00")).Findings).Title);
    }

    [Fact]
    public void A_weather_claim_with_a_collision_estimate_on_a_calm_day_is_flagged()
    {
        var input = Inputs(Story("Hail storm dented the whole car.", IncidentType.WeatherOrNaturalEvent, "Hood and roof"),
            Estimate(impact: "Front left", typeOfLoss: "Collision")) with { Weather = Calm };

        var finding = Assert.Single(EvidenceCheck.Run(input).Findings, f => f.Key == "happened");
        Assert.Equal("The estimate points to a collision and the weather records show no storm that day, but the claim says weather damage", finding.Title);
        Assert.Contains("no storm recorded", finding.Reason);
    }

    [Fact]
    public void Hail_made_to_look_like_a_collision_is_money_at_stake()
    {
        // Daniel's case: no Comprehensive, so a collision pays and hail doesn't.
        var input = Inputs(Story("Hit by a car that drove off.", area: "Front"), Estimate(impact: "Front", typeOfLoss: "Collision"), null,
            Photo("Hood and roof") with { DamageKind = "Hail" }, Photo("Hood and roof") with { DamageKind = "Hail" })
            with { Weather = Storm, Coverages = NoComprehensive };

        var result = EvidenceCheck.Run(input);

        var finding = result.Findings.Single(f => f.Key == "happened");
        Assert.Equal("The photos and the weather records point to weather damage, but the claim and the estimate say a collision", finding.Title);
        Assert.Equal("Weather damage isn't covered on this policy (no Comprehensive); a collision is (Collision, $500 deductible). "
            + "Only the customer's own documents (customer's story and repair estimate) support a collision.", finding.MoneyAtStake);
        Assert.Equal(EvidenceMark.DoesNotFit, result.Topics[0].Cells[3].Mark);
        Assert.Equal(EvidenceMark.DoesNotFit, result.Topics[0].Cells[4].Mark);
        Assert.Contains(result.Support, s => s.Source == "Weather records" && s.Supports == IncidentType.WeatherOrNaturalEvent && s.Independent);
    }

    [Fact]
    public void A_storm_alone_never_flags_a_collision()
    {
        var input = Inputs(Story(), Estimate(), Police(), Photo() with { DamageKind = "Impact" }) with { Weather = Storm };

        Assert.Empty(EvidenceCheck.Run(input).Findings);
        Assert.False(EvidenceCheck.NeedsWeather(Inputs(Story(), Estimate(), Police(), Photo() with { DamageKind = "Impact" })));
    }

    [Fact]
    public void Likely_typos_are_minor_and_not_counted()
    {
        var claim = Story();
        var result = Run(claim, Estimate(vin: "TESTVINA00000000I", loss: "2026-10-02"), Police(), Photo(taken: "2026-10-03T16:50"));

        Assert.All(result.Findings, f => Assert.True(f.Minor));
        Assert.Equal(new[] { "dates", "photo:20", "vehicle" }, result.Findings.Select(f => f.Key).OrderBy(k => k).ToArray());
        Assert.Contains("40 minutes before the reported time", result.Findings.Single(f => f.Key == "photo:20").Title);
        Assert.Equal(EvidenceStatus.Consistent, result.Status);
    }

    [Fact]
    public void Weather_records_are_read_from_open_meteo_hours()
    {
        var json = JsonDocument.Parse("""
            {"hourly":{"weather_code":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,95,96,95,3,3,3,3,3,3,3],
             "precipitation":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,6,9,3,0,0,0,0,0,0,0],
             "wind_gusts_10m":[10,10,10,10,10,10,10,10,10,10,10,10,10,10,55,72,40,20,10,10,10,10,10,10],
             "snowfall":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0]}}
            """).RootElement;

        var day = OpenMeteoWeatherHistory.Parse(json, Day)!;

        Assert.True(day.Storm);
        Assert.Equal("Thunderstorm with hail (2 pm–5 pm), gusts up to 72 km/h", day.Summary());
    }

    [Fact]
    public void Different_dates_and_a_different_car_are_flagged()
    {
        var result = Run(Story(), Estimate(loss: "2026-10-01", vin: "OTHERVIN000000009"), Police());

        Assert.Contains(result.Findings, f => f.Key == "dates" && f.Title.Contains("1 Oct 2026"));
        Assert.Contains(result.Findings, f => f.Key == "vehicle" && f.Title == "The estimate is for a different car");
    }

    [Fact]
    public void A_police_report_from_another_town_is_flagged()
    {
        var result = Run(Story(), Estimate(), Police(city: "Trenton", zip: "08608"));

        Assert.Equal("police-place", Assert.Single(result.Findings).Key);
    }

    [Fact]
    public void Only_photos_is_not_enough_and_says_what_is_awaited()
    {
        var claim = Story();
        var result = EvidenceCheck.Run(new EvidenceInputs(claim, null, null,
            new List<EvidenceDocument<PhotoExtraction>> { new(20, "IMG_1.jpg", Photo()) }, "the repair estimate (due 22 Oct)"));

        Assert.Equal(EvidenceStatus.NotEnough, result.Status);
        Assert.Contains("the repair estimate (due 22 Oct)", result.Note);
    }

    // The demo sample documents, read by the layout rules and the camera data as in the app.

    private static T Layout<T>(ClaimDocumentType type, string folder, string file) where T : class
    {
        var text = EstimateContent.ExtractPdfText(System.IO.File.ReadAllBytes(DraftDocumentReadingTests.Sample(file, folder)))!;
        return (type == ClaimDocumentType.RepairEstimate ? LayoutReading.ReadEstimate(text) as T : LayoutReading.ReadPoliceReport(text) as T)!;
    }

    private static PhotoExtraction Camera(string folder, string file, string city, string zip)
    {
        var meta = PhotoMetadataReader.Read(System.IO.File.ReadAllBytes(DraftDocumentReadingTests.Sample(file, folder)))!;
        return new PhotoExtraction(null, null, null, null, meta.TakenAt!.Value.ToString("yyyy-MM-dd'T'HH:mm"), meta.Latitude, meta.Longitude,
            null, city, "NJ", zip, new List<string>());
    }

    [Fact]
    public void Sample_front_estimate_on_the_rear_photo_claim_is_flagged()
    {
        var claim = Story("Damaged at the rear in a parking lot.", area: "Rear");
        claim.IncidentDate = new DateOnly(2026, 10, 5);
        claim.Auto!.Vehicle.VIN = "1N4CS23B7PC000002";
        var estimate = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, "intake/5-priya-photos-only/later", "altima-front-estimate.pdf");

        Assert.Equal("area", Assert.Single(Run(claim, estimate).Findings).Key);
        var rear = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, "intake/5-priya-photos-only/later", "altima-rear-estimate.pdf");
        Assert.Empty(Run(claim, rear).Findings);
    }

    [Fact]
    public void Sample_dates_that_dont_fit_are_flagged()
    {
        const string folder = "intake/6-elena-dates-dont-fit";
        var claim = Story("Sideswiped while parked.", area: "Right side");
        claim.IncidentDate = new DateOnly(2026, 10, 6);
        claim.IncidentLocation = "Main St, Woodbridge, NJ 07095";
        var estimate = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, folder, "gle-repair-estimate.pdf");
        estimate = estimate with { Vin = claim.Auto!.Vehicle.VIN };

        var result = Run(claim, estimate, null, Camera(folder, "IMG_6001.jpg", "Newark", "07102"), Camera(folder, "IMG_6002.jpg", "Woodbridge", "07095"));

        Assert.Equal(new[] { "estimate-date", "photo:20" }, result.Findings.Select(f => f.Key).OrderBy(k => k).ToArray());
        Assert.Contains("7 days before the incident", result.Findings.Single(f => f.Key == "photo:20").Title);
    }

    [Fact]
    public void Sample_hail_claim_with_a_collision_estimate_is_flagged()
    {
        var claim = Story("Hail storm dented the hood and roof.", IncidentType.WeatherOrNaturalEvent, "Hood and roof");
        claim.IncidentDate = new DateOnly(2026, 10, 6);
        var estimate = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, "intake/7-jordan-hail-claim-collision-estimate", "camry-front-estimate.pdf");

        Assert.Equal("The estimate points to a collision, but the claim says weather damage",
            Run(claim, estimate with { Vin = claim.Auto!.Vehicle.VIN }).Findings.Single(f => f.Key == "happened").Title);
    }

    [Fact]
    public void Sample_daniel_documents_disagree_on_the_damaged_area()
    {
        const string folder = "intake/4-daniel-conflicting-documents";
        var claim = Story("Rear-ended on Oak Tree Rd.", area: "Rear");
        claim.IncidentDate = new DateOnly(2026, 9, 29);
        claim.Auto!.Vehicle.VIN = "KM8CS24K8RU000007";
        var police = Layout<PoliceReportExtraction>(ClaimDocumentType.PoliceReport, folder, "ioniq5-police-report.pdf");
        var estimate = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, folder, "ioniq5-repair-estimate.pdf");

        var result = Run(claim, estimate, police);

        Assert.Equal("The estimate repairs the front, but everything else points to the rear", result.Findings.Single(f => f.Key == "area").Title);
        Assert.Contains(result.Findings, f => f.Key == "dates");
        Assert.DoesNotContain(result.Findings, f => f.Key == "vehicle");
    }

    [Fact]
    public void Sample_daniel_hail_made_to_look_like_a_collision_is_money_at_stake()
    {
        const string folder = "intake/8-daniel-hail-made-to-look-like-collision";
        var claim = Story("Hit by a car that drove off while parked.", area: "Front");
        claim.IncidentDate = new DateOnly(2026, 10, 7);
        claim.IncidentTime = new TimeOnly(15, 40);
        claim.Auto!.Vehicle.VIN = "KM8CS24K8RU000007";
        var estimate = Layout<RepairEstimateExtraction>(ClaimDocumentType.RepairEstimate, folder, "ioniq5-collision-estimate.pdf");
        Assert.Equal(4950m, estimate.Total);

        var hail = Camera(folder, "ioniq5-hood.jpg", "Edison", "08820") with { DamageKind = "Hail", DamagedArea = "Hood and roof" };
        var result = EvidenceCheck.Run(Inputs(claim, estimate, null, hail) with { Coverages = NoComprehensive });

        var finding = result.Findings.Single(f => f.Key == "happened");
        Assert.StartsWith("The photos point to weather damage, but the claim and the estimate say a collision", finding.Title);
        Assert.StartsWith("Weather damage isn't covered on this policy", finding.MoneyAtStake);
    }

    // The service: readings come from the documents; findings are kept, resolved and closed.

    private static (ApplicationDbContext Context, TestSeed Seed, Claim Claim) Setup(ClaimStatus status = ClaimStatus.UnderReview,
        IncidentType type = IncidentType.CollisionWithVehicleOrObject)
    {
        var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-EV", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = seed.Adjuster, IncidentType = type, IncidentTypeLabel = "Collision",
            IncidentDescription = "Rear-ended at a red light.", IncidentDate = Day, IncidentTime = new TimeOnly(17, 30),
            IncidentLocation = "Oak Tree Rd, Edison, NJ 08820", Status = status, Severity = ClaimSeverity.Medium,
            EstimatedLossAmount = 3460m,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = type == IncidentType.CollisionWithVehicleOrObject ? seed.PolicyACollision : seed.PolicyAComprehensive });
        context.ClaimDocuments.Add(new ClaimDocument
        {
            Claim = claim, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf", StoragePath = "x",
            ReadStatus = DocumentAnalysisStatus.Completed, ReadCheck = DocumentReadCheck.Confirmed,
            ExtractedJson = JsonSerializer.Serialize(Estimate(impact: "Front", vin: "TESTVINA000000001"), Json),
        });
        context.ClaimDocuments.Add(new ClaimDocument
        {
            Claim = claim, DocumentType = ClaimDocumentType.PoliceReport, FileName = "police.pdf", StoragePath = "y",
            ReadStatus = DocumentAnalysisStatus.Completed, ReadCheck = DocumentReadCheck.Confirmed, ExtractedJson = JsonSerializer.Serialize(Police(), Json),
        });
        context.SaveChanges();
        return (context, seed, claim);
    }

    private static EvidenceCheckService Service(ApplicationDbContext context, IWeatherHistory? weather = null, IPlaceLocator? places = null) =>
        new(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }), weather, places);

    private sealed class FakeWeather(WeatherDay day) : IWeatherHistory
    {
        public int Calls { get; private set; }
        public Task<WeatherDay?> GetDayAsync(double latitude, double longitude, DateOnly date, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<WeatherDay?>(day);
        }
    }

    private sealed class FakePlaces : IPlaceLocator
    {
        public Task<PlaceLocation?> LocateAsync(string query, CancellationToken cancellationToken = default) =>
            Task.FromResult<PlaceLocation?>(new PlaceLocation(40.5, -74.4, "Edison, New Jersey"));
    }

    [Fact]
    public async Task The_service_reads_the_documents_and_a_confirmed_review_wins()
    {
        var (context, _, claim) = Setup();
        var service = Service(context);
        Assert.Contains((await service.GetAsync(claim.Id)).Findings, f => f.Key == "area");

        // The adjuster confirmed a review that reads the estimate as rear damage: the finding
        // closes itself and stays on record.
        var estimate = context.ClaimDocuments.Single(d => d.DocumentType == ClaimDocumentType.RepairEstimate);
        context.DocumentAnalyses.Add(new DocumentAnalysis
        {
            ClaimDocumentId = estimate.Id, ClaimId = claim.Id, Status = DocumentAnalysisStatus.Completed, Provider = "TestAi",
            ExtractedJson = JsonSerializer.Serialize(Estimate(impact: "Rear"), Json), ReviewOutcome = AnalysisReviewOutcome.Confirmed,
        });
        context.SaveChanges();

        var result = await service.GetAsync(claim.Id);
        Assert.Equal(EvidenceStatus.AllExplained, result.Status);
        var closed = Assert.Single(result.Findings);
        Assert.False(closed.Current);
        Assert.Equal(EvidenceOutcome.FixedByNewDocument, closed.Resolution!.Outcome);
        Assert.True(closed.Resolution.Automatic);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.EvidenceExplained && a.NewState!.StartsWith("Fixed by a new document"));
    }

    [Fact]
    public async Task Resolving_needs_an_outcome_and_a_note_when_not_resolved_and_can_be_reopened()
    {
        var (context, seed, claim) = Setup();
        var service = Service(context);
        await service.GetAsync(claim.Id);

        Assert.Equal("Write what doesn't hold up (at least 10 characters).",
            await service.ResolveAsync(claim, "area", EvidenceOutcome.NotResolved, "short", seed.Adjuster.Id));
        Assert.Equal("This finding is no longer in the evidence check.",
            await service.ResolveAsync(claim, "nope", EvidenceOutcome.HonestMistake, null, seed.Adjuster.Id));
        Assert.Null(await service.ResolveAsync(claim, "area", EvidenceOutcome.HonestMistake, null, seed.Adjuster.Id));

        var result = await service.GetAsync(claim.Id);
        Assert.Equal(EvidenceStatus.AllExplained, result.Status);
        Assert.Equal(EvidenceOutcome.HonestMistake, result.Findings.Single().Resolution!.Outcome);
        Assert.Equal("Ada Adjuster", result.Findings.Single().Resolution!.ByName);
        Assert.Equal("This finding has already been resolved.",
            await service.ResolveAsync(claim, "area", EvidenceOutcome.HonestMistake, null, seed.Adjuster.Id));

        Assert.Null(await service.ReopenAsync(claim, "area"));
        Assert.Equal(EvidenceStatus.ToLookAt, (await service.GetAsync(claim.Id)).Status);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.EvidenceExplanationRemoved);
    }

    [Fact]
    public async Task An_answered_request_about_a_finding_suggests_explained_by_the_customer()
    {
        var (context, seed, claim) = Setup();
        var request = new InformationRequest
        {
            ClaimId = claim.Id, RequestedByEmployeeId = seed.Adjuster.Id, Message = "About the damaged area: ", EvidenceFindingKey = "area",
            Status = InformationRequestStatus.Resolved, ResolvedAt = DateTime.UtcNow,
        };
        context.InformationRequests.Add(request);
        context.SaveChanges();
        context.ClaimDocuments.Add(new ClaimDocument { ClaimId = claim.Id, DocumentType = ClaimDocumentType.Other, FileName = "shop-letter.pdf", StoragePath = "z", InformationRequestId = request.Id });
        context.SaveChanges();

        var finding = (await Service(context).GetAsync(claim.Id)).Findings.Single(f => f.Key == "area");

        Assert.Equal(EvidenceOutcome.ExplainedByCustomer, finding.SuggestedOutcome);
        Assert.Equal(new[] { "shop-letter.pdf" }, finding.Request!.Files);
    }

    [Fact]
    public async Task Findings_can_only_be_resolved_while_under_review()
    {
        var (context, seed, claim) = Setup(ClaimStatus.New);

        Assert.Equal("Start review to resolve findings.",
            await Service(context).ResolveAsync(claim, "area", EvidenceOutcome.HonestMistake, null, seed.Adjuster.Id));
    }

    [Fact]
    public async Task The_weather_is_looked_up_once_for_a_weather_claim()
    {
        var (context, _, claim) = Setup(type: IncidentType.WeatherOrNaturalEvent);
        var weather = new FakeWeather(new WeatherDay(Day, false, false, 20, 0, 0, null));
        var service = Service(context, weather, new FakePlaces());

        var result = await service.GetAsync(claim.Id);
        await service.GetAsync(claim.Id);

        Assert.Equal(1, weather.Calls);
        Assert.Equal("Edison, New Jersey", result.WeatherPlace);
        Assert.Contains("weather records show no storm", result.Findings.Single(f => f.Key == "happened").Title);
    }

    [Fact]
    public async Task Correcting_the_incident_type_moves_the_coverage_records_the_money_and_closes_the_finding()
    {
        // Reported as weather (no Comprehensive on the policy, so $0); the estimate says collision.
        var (context, seed, claim) = Setup(type: IncidentType.WeatherOrNaturalEvent);
        var estimate = context.ClaimDocuments.Single(d => d.DocumentType == ClaimDocumentType.RepairEstimate);
        estimate.ExtractedJson = JsonSerializer.Serialize(Estimate(impact: "Front") with { Total = 3460m }, Json);
        context.SaveChanges();
        var service = Service(context);

        var (preview, _) = await service.PreviewCorrectionAsync(claim, IncidentType.CollisionWithVehicleOrObject);
        Assert.Equal("no Comprehensive", preview!.FromCoverage);
        Assert.Equal("Collision, $500 deductible", preview.ToCoverage);
        Assert.Equal(-2960m, preview.CustomerVersionPaysMore);
        Assert.Contains(preview.SupportTo, s => s.Source == "Repair estimate");
        Assert.Null(preview.Blocker);

        Assert.Equal("Write why the type is corrected (at least 10 characters).",
            await service.CorrectIncidentTypeAsync(claim, IncidentType.CollisionWithVehicleOrObject, "typo", seed.Adjuster.Id));
        Assert.Null(await service.CorrectIncidentTypeAsync(claim, IncidentType.CollisionWithVehicleOrObject, "Called the customer: it was a pole.", seed.Adjuster.Id));

        var saved = context.Claims.Single(c => c.Id == claim.Id);
        Assert.Equal(IncidentType.CollisionWithVehicleOrObject, saved.IncidentType);
        Assert.Equal(new[] { seed.PolicyACollision.Id }, context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id).Select(cc => cc.PolicyCoverageId).ToArray());
        var correction = context.ClaimIncidentTypeCorrections.Single();
        Assert.Equal(-2960m, correction.CustomerVersionPaysMore);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.IncidentTypeCorrected);

        var happened = (await service.GetAsync(claim.Id)).Findings.Single(f => f.Key == "happened");
        Assert.Equal(EvidenceOutcome.ClaimCorrected, happened.Resolution!.Outcome);
    }

    [Fact]
    public async Task The_type_cant_be_corrected_once_an_evaluation_exists()
    {
        var (context, seed, claim) = Setup();
        var link = context.ClaimCoverages.Single(cc => cc.ClaimId == claim.Id);
        context.ClaimEvaluations.Add(new ClaimEvaluation { ClaimId = claim.Id, ClaimCoverageId = link.Id, CreatedByEmployeeId = seed.Adjuster.Id });
        context.SaveChanges();

        Assert.StartsWith("An evaluation has already been started",
            await Service(context).CorrectIncidentTypeAsync(claim, IncidentType.WeatherOrNaturalEvent, "Photos show hail damage.", seed.Adjuster.Id));
    }
}
