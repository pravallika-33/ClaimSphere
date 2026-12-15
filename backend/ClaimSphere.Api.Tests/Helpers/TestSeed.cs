using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Tests.Helpers;

// A minimal, controlled dataset for tests — deliberately not the full DbSeeder (which is
// tied to Identity/UserManager and seeds far more than any single test needs). Two
// customers, two policies (one per customer, so cross-customer/cross-policy checks have
// something real to fail against), one insured vehicle per policy, a small set of PolicyCoverages per policy, one
// adjuster so AssignmentService has a candidate to assign to, and the 15 repair benchmarks.
public class TestSeed
{
    public Customer CustomerA { get; private set; } = null!;
    public Customer CustomerB { get; private set; } = null!;
    public Department Department { get; private set; } = null!;
    public Employee Adjuster { get; private set; } = null!;

    public Vehicle VehicleA { get; private set; } = null!; // CustomerA's, insured by PolicyA
    public Vehicle VehicleB { get; private set; } = null!; // CustomerB's, insured by PolicyB

    public Policy PolicyA { get; private set; } = null!; // owned by CustomerA
    public Policy PolicyB { get; private set; } = null!; // owned by CustomerB

    public PolicyCoverage PolicyACollision { get; private set; } = null!;
    public PolicyCoverage PolicyAComprehensive { get; private set; } = null!; // not included
    public PolicyCoverage PolicyARoadside { get; private set; } = null!;

    public PolicyCoverage PolicyBCollision { get; private set; } = null!;

    public static TestSeed Build(ApplicationDbContext context)
    {
        var seed = new TestSeed();

        seed.Department = new Department { Name = "Auto Claims" };
        context.Departments.Add(seed.Department);

        seed.CustomerA = new Customer { FirstName = "Ann", LastName = "Test", Email = "ann@test.com" };
        seed.CustomerB = new Customer { FirstName = "Bo", LastName = "Test", Email = "bo@test.com" };
        context.Customers.AddRange(seed.CustomerA, seed.CustomerB);

        seed.Adjuster = new Employee
        {
            FirstName = "Ada",
            LastName = "Adjuster",
            Email = "ada@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Senior,
            Department = seed.Department,
            DailyCapacity = 5,
            IsActive = true,
        };
        context.Employees.Add(seed.Adjuster);

        seed.PolicyA = new Policy
        {
            PolicyNumber = "POL-TEST-A",
            Customer = seed.CustomerA,
            EffectiveDate = new DateOnly(2026, 1, 1),
            ExpirationDate = new DateOnly(2026, 12, 31),
            CoverageLimit = 20000m,
            Deductible = 500m,
            IsActive = true,
        };
        seed.PolicyB = new Policy
        {
            PolicyNumber = "POL-TEST-B",
            Customer = seed.CustomerB,
            EffectiveDate = new DateOnly(2026, 1, 1),
            ExpirationDate = new DateOnly(2026, 12, 31),
            CoverageLimit = 20000m,
            Deductible = 500m,
            IsActive = true,
        };
        // Each policy in its first term, as every issued policy is.
        foreach (var policy in new[] { seed.PolicyA, seed.PolicyB })
        {
            policy.Terms.Add(new PolicyTerm { TermNumber = 1, EffectiveDate = policy.EffectiveDate, ExpirationDate = policy.ExpirationDate });
        }
        context.Policies.AddRange(seed.PolicyA, seed.PolicyB);

        seed.VehicleA = new Vehicle
        {
            Customer = seed.CustomerA, Year = 2024, Make = "Toyota", Model = "Camry", VIN = "TESTVINA000000001",
            LicensePlate = "TS-A001", VehicleClass = VehicleClass.Standard, VehicleValue = 30000m,
        };
        seed.VehicleB = new Vehicle
        {
            Customer = seed.CustomerB, Year = 2025, Make = "BMW", Model = "X5", VIN = "TESTVINB000000002",
            LicensePlate = "TS-B002", VehicleClass = VehicleClass.Luxury, VehicleValue = 75000m,
        };
        context.Vehicles.AddRange(seed.VehicleA, seed.VehicleB);
        context.PolicyVehicles.AddRange(
            new PolicyVehicle { Policy = seed.PolicyA, Vehicle = seed.VehicleA },
            new PolicyVehicle { Policy = seed.PolicyB, Vehicle = seed.VehicleB });

        seed.PolicyACollision = new PolicyCoverage
        {
            Policy = seed.PolicyA,
            CoverageType = CoverageType.Collision,
            IsIncluded = true,
            Limit = 15000m,
            Deductible = 500m,
        };
        seed.PolicyAComprehensive = new PolicyCoverage
        {
            Policy = seed.PolicyA,
            CoverageType = CoverageType.Comprehensive,
            IsIncluded = false,
        };
        seed.PolicyARoadside = new PolicyCoverage
        {
            Policy = seed.PolicyA,
            CoverageType = CoverageType.RoadsideMobility,
            IsIncluded = true,
            Limit = 900m,
        };
        seed.PolicyBCollision = new PolicyCoverage
        {
            Policy = seed.PolicyB,
            CoverageType = CoverageType.Collision,
            IsIncluded = true,
            Limit = 12000m,
            Deductible = 750m,
        };
        foreach (var coverage in new[] { seed.PolicyACollision, seed.PolicyAComprehensive, seed.PolicyARoadside, seed.PolicyBCollision })
        {
            coverage.PolicyTerm = coverage.Policy.Terms.Single();
        }
        context.PolicyCoverages.AddRange(
            seed.PolicyACollision, seed.PolicyAComprehensive, seed.PolicyARoadside, seed.PolicyBCollision);

        // The 15 Company Repair Benchmarks (Policy/Vehicle rules §12), used by evaluation.
        var benchmarks = new (RepairCategory Category, decimal Standard, decimal Luxury, decimal Ev)[]
        {
            (RepairCategory.BodyExterior, 2500m, 5000m, 4000m),
            (RepairCategory.Glass, 1500m, 5000m, 3500m),
            (RepairCategory.Lighting, 1200m, 3500m, 2500m),
            (RepairCategory.PaintRefinish, 1500m, 3000m, 2500m),
            (RepairCategory.CalibrationElectronics, 1000m, 2500m, 4000m),
        };
        foreach (var (category, standard, luxury, ev) in benchmarks)
        {
            context.RepairBenchmarks.AddRange(
                new RepairBenchmark { VehicleClass = VehicleClass.Standard, RepairCategory = category, Amount = standard },
                new RepairBenchmark { VehicleClass = VehicleClass.Luxury, RepairCategory = category, Amount = luxury },
                new RepairBenchmark { VehicleClass = VehicleClass.EV, RepairCategory = category, Amount = ev });
        }

        context.SaveChanges();

        return seed;
    }
}
