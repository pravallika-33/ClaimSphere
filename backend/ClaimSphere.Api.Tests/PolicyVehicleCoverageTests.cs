using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Phase 1 data foundation (Refer_Doc/ClaimSphere_01_Policy_Vehicle_Coverage_Rules.md §17):
// policies insure specific vehicles, every claim names one, five coverage types, and
// backend-owned repair benchmarks.
public class PolicyVehicleCoverageTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-vehicles-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private static CreateClaimRequest Request(int policyId, int coverageId, int? vehicleId) =>
        new(
            PolicyId: policyId,
            IncidentType: IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel: "Collision",
            IncidentDescription: "Test incident.",
            IncidentDate: new DateOnly(2026, 9, 1),
            IncidentTime: new TimeOnly(10, 0),
            IncidentLocation: "123 Test St",
            EstimatedLossAmount: 2000m,
            PoliceReportStatus: PoliceReportStatus.Available,
            OwnVehicleDamaged: true,
            VehicleId: vehicleId);

    // Adds a second vehicle to PolicyA, making it a multi-vehicle policy.
    private static Vehicle AddSecondVehicleToPolicyA(ApplicationDbContext context, TestSeed seed)
    {
        var second = new Vehicle
        {
            CustomerId = seed.CustomerA.Id, Year = 2023, Make = "Nissan", Model = "Altima", VIN = "TESTVINA000000003",
            LicensePlate = "TS-A003", VehicleClass = VehicleClass.Standard, VehicleValue = 24000m,
        };
        context.Vehicles.Add(second);
        context.PolicyVehicles.Add(new PolicyVehicle { PolicyId = seed.PolicyA.Id, Vehicle = second });
        context.SaveChanges();
        return second;
    }

    // ---------- Policy / vehicle ----------

    [Fact]
    public async Task Policies_CustomerSeesOnlyOwnPolicies_WithOnlyThatPolicysVehicles()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = new PoliciesController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) },
            },
        };

        var ok = Assert.IsType<OkObjectResult>(await controller.GetPolicies());
        var policy = Assert.Single(Assert.IsAssignableFrom<IEnumerable<Policy>>(ok.Value));

        var vehicle = Assert.Single(policy.PolicyVehicles).Vehicle;
        Assert.Equal(seed.VehicleA.Id, vehicle.Id);
    }

    [Fact]
    public async Task CreateClaim_SingleVehiclePolicy_WithoutVehicle_UsesThePolicysVehicle()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var created = Assert.IsType<CreatedResult>(
            await controller.CreateClaim(Request(seed.PolicyA.Id, seed.PolicyACollision.Id, vehicleId: null)));

        Assert.Equal(seed.VehicleA.Id, TestResults.CreatedClaim(context, created).Auto!.VehicleId);
    }

    [Fact]
    public async Task CreateClaim_MultiVehiclePolicy_RequiresAVehicle()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        AddSecondVehicleToPolicyA(context, seed);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(Request(seed.PolicyA.Id, seed.PolicyACollision.Id, vehicleId: null));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(context.Claims);
    }

    [Fact]
    public async Task CreateClaim_MultiVehiclePolicy_StoresTheChosenVehicle()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var second = AddSecondVehicleToPolicyA(context, seed);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var created = Assert.IsType<CreatedResult>(
            await controller.CreateClaim(Request(seed.PolicyA.Id, seed.PolicyACollision.Id, second.Id)));

        var claimId = TestResults.CreatedClaim(context, created).Id;
        Assert.Equal(second.Id, (await context.Claims.SingleAsync(c => c.Id == claimId)).Auto!.VehicleId);
    }

    [Fact]
    public async Task CreateClaim_RejectsAnotherCustomersVehicle()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(Request(seed.PolicyA.Id, seed.PolicyACollision.Id, seed.VehicleB.Id));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(context.Claims);
    }

    [Fact]
    public async Task CreateClaim_RejectsOwnVehicleThatIsNotOnTheSelectedPolicy()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var uninsured = new Vehicle
        {
            CustomerId = seed.CustomerA.Id, Year = 2020, Make = "Ford", Model = "Focus", VIN = "TESTVINA000000004",
            LicensePlate = "TS-A004", VehicleClass = VehicleClass.Standard, VehicleValue = 12000m,
        };
        context.Vehicles.Add(uninsured);
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(Request(seed.PolicyA.Id, seed.PolicyACollision.Id, uninsured.Id));

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task DraftFinalize_UsesTheDraftsVehicle_AndRejectsAForeignOne()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) };
        var storage = new LocalFileStorage(_storageRoot);
        var controller = new ClaimDraftsController(
            context,
            storage,
            new ClaimCreationService(context, new AssignmentService(context),
                new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext }), new TestNumberGenerator()),
            TestDraftReader.WithoutAi(context, storage),
            new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var draftRequest = new SaveClaimDraftRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", "Edison", "NJ", "08817",
            true, false, false, false, 2000m, PoliceReportStatus.Available, 3,
            VehicleId: seed.VehicleB.Id);
        var draft = Assert.IsType<ClaimDraftDto>(Assert.IsType<CreatedResult>(await controller.Create(draftRequest)).Value);
        Assert.Equal(seed.VehicleB.Id, draft.VehicleId);

        Assert.IsType<BadRequestObjectResult>(await controller.Finalize(draft.Id));
        Assert.Empty(context.Claims);
    }

    [Fact]
    public async Task CheckPolicySelection_RejectsAVehicleNotOnThePolicy()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var service = new ClaimEligibilityService(context);

        var ok = await service.CheckPolicySelectionAsync(seed.CustomerA.Id, seed.PolicyA.Id, seed.VehicleA.Id);
        var foreign = await service.CheckPolicySelectionAsync(seed.CustomerA.Id, seed.PolicyA.Id, seed.VehicleB.Id);

        Assert.True(ok.Eligible);
        Assert.False(foreign.Eligible);
    }

    // ---------- Coverage ----------

    [Fact]
    public void ExactlyFiveCoverageTypes_WithRoadsideMobilityReplacingRentalAndTowing()
    {
        // Personal Auto offers exactly these five (Homeowners' six follow them in the enum, LOB Phase 4a).
        using var context = TestDb.Create();
        var auto = context.CoverageDefinitions.Where(d => d.ProductLine == ProductLine.Auto).Select(d => d.CoverageType).AsEnumerable().Order()
            .Select(t => t.ToString());

        Assert.Equal(
            new[] { "Collision", "Comprehensive", "PropertyDamageLiability", "BodilyInjuryLiability", "RoadsideMobility" },
            auto);
        Assert.Equal(new[] { "Dwelling", "OtherStructures", "PersonalProperty", "LossOfUse", "PersonalLiability", "MedicalPayments" },
            Enum.GetNames<CoverageType>().Skip(5).Take(6));
    }

    [Fact]
    public async Task Seed_MatchesTheDesign_CustomersVehiclesPoliciesAndCoverageCombinations()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        // + two policyholders who haven't signed up yet (C1): Alicia (PA06) and Noah (PA07).
        Assert.Equal(7, context.Customers.Count());
        Assert.Equal(2, context.Customers.Count(c => c.AwaitingSignUp));
        Assert.Equal(9, context.Vehicles.Count());
        Assert.Equal(10, context.Policies.Count());   // 7 auto + Jordan's home (PH01) + GL01 and WC01 (stage 5)
        Assert.Equal(new[] { "PH01" }, context.Policies.Where(p => p.ProductLine == ProductLine.Homeowners).Select(p => p.PolicyNumber));

        var vehiclesPerPolicy = context.PolicyVehicles
            .GroupBy(pv => pv.PolicyId)
            .Select(g => new { PolicyNumber = context.Policies.Single(p => p.Id == g.Key).PolicyNumber, Count = g.Count() })
            .ToDictionary(x => x.PolicyNumber, x => x.Count);
        Assert.Equal(1, vehiclesPerPolicy["PA01"]);
        Assert.Equal(2, vehiclesPerPolicy["PA02"]);
        Assert.Equal(1, vehiclesPerPolicy["PA03"]);
        Assert.Equal(2, vehiclesPerPolicy["PA04"]);
        Assert.Equal(1, vehiclesPerPolicy["PA05"]);

        // Spec §7: the "Not Included" cells, everything else included. Every policy has all 5 rows.
        var notIncluded = new HashSet<(string, CoverageType)>
        {
            ("PA01", CoverageType.RoadsideMobility),
            ("PA03", CoverageType.BodilyInjuryLiability),
            ("PA05", CoverageType.Comprehensive),
            ("PA05", CoverageType.RoadsideMobility),
        };
        var coverages = context.PolicyCoverages.Include(c => c.Policy).Where(c => c.Policy.ProductLine == ProductLine.Auto).ToList();
        Assert.Equal(35, coverages.Count);
        Assert.Equal(6, context.PolicyCoverages.Count(c => c.Policy.PolicyNumber == "PH01" && c.IsIncluded));
        foreach (var coverage in coverages)
        {
            Assert.Equal(!notIncluded.Contains((coverage.Policy.PolicyNumber, coverage.CoverageType)), coverage.IsIncluded);
        }

        // Spot-check terms: PA02 Collision $100,000 / $1,000; Roadside cap $2,000.
        var pol1002 = coverages.Where(c => c.Policy.PolicyNumber == "PA02").ToList();
        var collision = pol1002.Single(c => c.CoverageType == CoverageType.Collision);
        Assert.Equal(100000m, collision.Limit);
        Assert.Equal(1000m, collision.Deductible);
        Assert.Equal(2000m, pol1002.Single(c => c.CoverageType == CoverageType.RoadsideMobility).Limit);
    }

    [Fact]
    public async Task Seed_EveryClaimsVehicle_IsOnItsPolicy_AndOwnedByItsCustomer()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        foreach (var claim in context.Claims.Include(c => c.Auto!.Vehicle).ToList().Where(c => c.Auto is not null))   // car claims
        {
            Assert.Equal(claim.CustomerId, claim.Auto!.Vehicle.CustomerId);
            Assert.Contains(context.PolicyVehicles, pv => pv.PolicyId == claim.PolicyId && pv.VehicleId == claim.Auto!.VehicleId);
        }
    }

    // ---------- Benchmark ----------

    [Fact]
    public async Task Benchmarks_AllFifteenExist_AndLookupUsesTheVehicleClass()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());
        var service = new RepairBenchmarkService(context);

        Assert.Equal(15, context.RepairBenchmarks.Count());
        foreach (var vehicleClass in Enum.GetValues<VehicleClass>())
        {
            foreach (var category in Enum.GetValues<RepairCategory>())
            {
                Assert.NotNull(await service.GetAsync(vehicleClass, category));
            }
        }

        Assert.Equal(1500m, await service.GetAsync(VehicleClass.Standard, RepairCategory.Glass));
        Assert.Equal(5000m, await service.GetAsync(VehicleClass.Luxury, RepairCategory.Glass));
        Assert.Equal(4000m, await service.GetAsync(VehicleClass.EV, RepairCategory.CalibrationElectronics));
    }

    [Fact]
    public async Task Benchmarks_MissingRow_ReturnsNull()
    {
        using var context = TestDb.Create();

        Assert.Null(await new RepairBenchmarkService(context).GetAsync(VehicleClass.Luxury, RepairCategory.Glass));
    }
}
