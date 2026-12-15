using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Data;

public static class DbSeeder
{
    // Dev-only known password for seeded accounts (not a real secret). Short, for easy
    // manual testing, while still satisfying Identity's default password policy
    // (length, upper/lower/digit/symbol).
    private const string DevPassword = "Test@123";

    // Seeded documents live under this storage prefix; the rest of the path is the file's
    // location inside the repo's sample-documents folder (see SeedDocumentFilesAsync).
    public const string SeedStoragePrefix = "uploads/seed/";

    // Promised documents fall due this many days after the demo data is built, so a fresh demo always
    // shows them as still to come (they only turn Overdue if the data is kept that long).
    public const int PoliceReportDueInDays = 5;    // CL15
    public const int EstimateDueInDays = 10;       // CL16
    public const int FireReportDueInDays = 14;     // CL17 (home)

    // Numbers come from the same counters as live policies and claims, in the order below:
    // pol1001…pol1007 become PA01…PA07 and claim1…claim16 become CL01…CL16 (before Phase 1 they were
    // POL-1001… and CLM-1001…, which is what a renumbered database keeps as their legacy numbers).
    public static async Task SeedAsync(ApplicationDbContext context, INumberGenerator numbers)
    {
        if (await context.Departments.AnyAsync())
        {
            return;
        }

        var autoClaims = new Department { Name = "Auto Claims" };
        var propertyClaims = new Department { Name = Services.ClaimRules.PropertyClaimIntake.DepartmentNameValue };
        context.Departments.AddRange(autoClaims, propertyClaims);

        // Customers, vehicles, policies, coverages and benchmarks: values match
        // Refer_Doc/ClaimSphere_01_Policy_Vehicle_Coverage_Rules.md §3-§8 and §12 exactly.
        // All fictional training data (VINs and plates are synthetic).
        var jordan = new Customer { FirstName = "Jordan", LastName = "Rivera", Email = "jordan@test.com" };
        var priya = new Customer { FirstName = "Priya", LastName = "Nair", Email = "priya@test.com" };
        var marcus = new Customer { FirstName = "Marcus", LastName = "Bell", Email = "marcus@test.com" };
        var elena = new Customer { FirstName = "Elena", LastName = "Garcia", Email = "elena@test.com" };
        var daniel = new Customer { FirstName = "Daniel", LastName = "Kim", Email = "daniel@test.com" };
        context.Customers.AddRange(jordan, priya, marcus, elena, daniel);

        var camry = new Vehicle { Customer = jordan, Year = 2024, Make = "Toyota", Model = "Camry", VIN = "4T1CS24C5RU000001", LicensePlate = "NJ-CM2401", VehicleClass = VehicleClass.Standard, VehicleValue = 30000m };
        var altima = new Vehicle { Customer = priya, Year = 2023, Make = "Nissan", Model = "Altima", VIN = "1N4CS23B7PC000002", LicensePlate = "NJ-AL2302", VehicleClass = VehicleClass.Standard, VehicleValue = 24000m };
        var bmwX5 = new Vehicle { Customer = priya, Year = 2025, Make = "BMW", Model = "X5", VIN = "5UXCS25X9S0000003", LicensePlate = "NJ-BX2503", VehicleClass = VehicleClass.Luxury, VehicleValue = 75000m };
        var modelY = new Vehicle { Customer = marcus, Year = 2024, Make = "Tesla", Model = "Model Y", VIN = "7SACS24Y2RF000004", LicensePlate = "NJ-TY2404", VehicleClass = VehicleClass.EV, VehicleValue = 45000m };
        var civic = new Vehicle { Customer = elena, Year = 2023, Make = "Honda", Model = "Civic", VIN = "2HGCS23C4PH000005", LicensePlate = "NJ-CV2305", VehicleClass = VehicleClass.Standard, VehicleValue = 25000m };
        var gle = new Vehicle { Customer = elena, Year = 2025, Make = "Mercedes-Benz", Model = "GLE", VIN = "4JGCS25E6SB000006", LicensePlate = "NJ-MG2506", VehicleClass = VehicleClass.Luxury, VehicleValue = 80000m };
        var ioniq5 = new Vehicle { Customer = daniel, Year = 2024, Make = "Hyundai", Model = "Ioniq 5", VIN = "KM8CS24K8RU000007", LicensePlate = "NJ-HI2407", VehicleClass = VehicleClass.EV, VehicleValue = 40000m };
        context.Vehicles.AddRange(camry, altima, bmwX5, modelY, civic, gle, ioniq5);

        // Legacy Policy.CoverageLimit/Deductible (see Policy.cs) mirror each policy's Collision terms.
        var pol1001 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), jordan, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 50000m, 500m);
        var pol1002 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), priya, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 100000m, 1000m);
        var pol1003 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), marcus, new DateOnly(2026, 3, 1), new DateOnly(2027, 2, 28), 75000m, 1000m);
        var pol1004 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), elena, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 100000m, 1000m);
        var pol1005 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), daniel, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), 75000m, 1000m);
        context.Policies.AddRange(pol1001, pol1002, pol1003, pol1004, pol1005);

        // Policyholders from the insurer's policy system who haven't signed up to ClaimSphere yet
        // (C1): no login. They create an account and add their policy with its number. Real
        // VINs (valid check digit) so the VIN decoder works for them.
        var alicia = new Customer { FirstName = "Alicia", LastName = "Moreno", Email = "alicia.moreno@policy.test", DateOfBirth = new DateOnly(1990, 4, 12), Gender = Gender.Female, AwaitingSignUp = true };
        var noah = new Customer { FirstName = "Noah", LastName = "Patel", Email = "noah.patel@policy.test", DateOfBirth = new DateOnly(1988, 11, 2), Gender = Gender.Male, AwaitingSignUp = true };
        context.Customers.AddRange(alicia, noah);
        var accord = new Vehicle { Customer = alicia, Year = 2021, Make = "Honda", Model = "Accord", VIN = "1HGCV1F34MA000123", LicensePlate = "NJ-HA2101", VehicleClass = VehicleClass.Standard, VehicleValue = 24000m };
        var escape = new Vehicle { Customer = noah, Year = 2022, Make = "Ford", Model = "Escape", VIN = "1FMCU9J93NU000456", LicensePlate = "NJ-FE2202", VehicleClass = VehicleClass.Standard, VehicleValue = 26000m };
        context.Vehicles.AddRange(accord, escape);
        var pol1006 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), alicia, new DateOnly(2026, 10, 1), new DateOnly(2027, 9, 30), 50000m, 500m);
        var pol1007 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Auto), noah, new DateOnly(2026, 10, 1), new DateOnly(2027, 9, 30), 50000m, 500m);
        context.Policies.AddRange(pol1006, pol1007);
        context.PolicyVehicles.AddRange(new PolicyVehicle { Policy = pol1006, Vehicle = accord }, new PolicyVehicle { Policy = pol1007, Vehicle = escape });
        context.PolicyCoverages.AddRange(
            PhysicalDamage(pol1006, CoverageType.Collision, 50000m, 500m), PhysicalDamage(pol1006, CoverageType.Comprehensive, 50000m, 500m),
            PropertyDamage(pol1006, 50000m), BodilyInjury(pol1006, 50000m, 100000m), Roadside(pol1006, 500m),
            PhysicalDamage(pol1007, CoverageType.Collision, 50000m, 500m), PhysicalDamage(pol1007, CoverageType.Comprehensive, 50000m, 500m),
            PropertyDamage(pol1007, 50000m), BodilyInjury(pol1007, 50000m, 100000m), Roadside(pol1007, 500m));

        // LOB Phase 4a: Jordan also insures his home (PH01), with the six homeowners coverages.
        var ph01 = NewPolicy(await numbers.NextPolicyNumberAsync(ProductLine.Homeowners), jordan, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 385000m, 1000m);
        ph01.ProductLine = ProductLine.Homeowners;
        ph01.InsuredProperty = new InsuredProperty
        {
            Street = "48 Maple Avenue", City = "Edison", State = "NJ", Zip = "08817", YearBuilt = 1998,
            ConstructionType = ConstructionType.Frame, SquareFeet = 2150, ReplacementCost = 385000m,
            RoofYear = 2015, RoofMaterial = RoofMaterial.AsphaltShingle, Occupancy = Occupancy.OwnerOccupied,
            MortgageCompany = "Garden State Home Loans", MortgageLoanNumber = "GS-3381745",
        };
        context.Policies.Add(ph01);
        var ph01Dwelling = new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.Dwelling, IsIncluded = true, Limit = 385000m, Deductible = 1000m, ExtendedReplacementPercent = 25 };
        var ph01Belongings = new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.PersonalProperty, IsIncluded = true, Limit = 192500m, SettlementBasis = SettlementBasis.ReplacementCost };
        var ph01LossOfUse = new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.LossOfUse, IsIncluded = true, Limit = 77000m, LimitMonths = 24 };
        context.PolicyCoverages.AddRange(
            ph01Dwelling,
            new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.OtherStructures, IsIncluded = true, Limit = 38500m },
            ph01Belongings,
            ph01LossOfUse,
            new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.PersonalLiability, IsIncluded = true, PerAccidentLimit = 300000m },
            new PolicyCoverage { Policy = ph01, CoverageType = CoverageType.MedicalPayments, IsIncluded = true, PerPersonLimit = 5000m });

        context.PolicyVehicles.AddRange(
            new PolicyVehicle { Policy = pol1001, Vehicle = camry },
            new PolicyVehicle { Policy = pol1002, Vehicle = altima },
            new PolicyVehicle { Policy = pol1002, Vehicle = bmwX5 },
            new PolicyVehicle { Policy = pol1003, Vehicle = modelY },
            new PolicyVehicle { Policy = pol1004, Vehicle = civic },
            new PolicyVehicle { Policy = pol1004, Vehicle = gle },
            new PolicyVehicle { Policy = pol1005, Vehicle = ioniq5 });

        // Named (not anonymous) so claims below can link to specific rows via
        // ClaimCoverage — EF resolves the FK from the navigation property on SaveChanges.
        // Every policy has all 5 rows, IsIncluded = false where the design says "Not Included".
        var pol1001Collision = PhysicalDamage(pol1001, CoverageType.Collision, 50000m, 500m);
        var pol1001Comprehensive = PhysicalDamage(pol1001, CoverageType.Comprehensive, 50000m, 500m);
        var pol1001Pd = PropertyDamage(pol1001, 50000m);
        var pol1001Bi = BodilyInjury(pol1001, 50000m, 100000m);
        var pol1001Roadside = Roadside(pol1001, null);

        var pol1002Collision = PhysicalDamage(pol1002, CoverageType.Collision, 100000m, 1000m);
        var pol1002Comprehensive = PhysicalDamage(pol1002, CoverageType.Comprehensive, 100000m, 1000m);
        var pol1002Pd = PropertyDamage(pol1002, 100000m);
        var pol1002Bi = BodilyInjury(pol1002, 100000m, 300000m);
        var pol1002Roadside = Roadside(pol1002, 2000m);

        var pol1003Collision = PhysicalDamage(pol1003, CoverageType.Collision, 75000m, 1000m);
        var pol1003Comprehensive = PhysicalDamage(pol1003, CoverageType.Comprehensive, 75000m, 1000m);
        var pol1003Pd = PropertyDamage(pol1003, 50000m);
        var pol1003Bi = new PolicyCoverage { Policy = pol1003, CoverageType = CoverageType.BodilyInjuryLiability, IsIncluded = false };
        var pol1003Roadside = Roadside(pol1003, 1500m);

        var pol1004Collision = PhysicalDamage(pol1004, CoverageType.Collision, 100000m, 1000m);
        var pol1004Comprehensive = PhysicalDamage(pol1004, CoverageType.Comprehensive, 100000m, 1000m);
        var pol1004Pd = PropertyDamage(pol1004, 100000m);
        var pol1004Bi = BodilyInjury(pol1004, 100000m, 300000m);
        var pol1004Roadside = Roadside(pol1004, 2500m);

        var pol1005Collision = PhysicalDamage(pol1005, CoverageType.Collision, 75000m, 1000m);
        var pol1005Comprehensive = new PolicyCoverage { Policy = pol1005, CoverageType = CoverageType.Comprehensive, IsIncluded = false };
        var pol1005Pd = PropertyDamage(pol1005, 75000m);
        var pol1005Bi = BodilyInjury(pol1005, 50000m, 100000m);
        var pol1005Roadside = Roadside(pol1005, null);

        context.PolicyCoverages.AddRange(
            pol1001Collision, pol1001Comprehensive, pol1001Pd, pol1001Bi, pol1001Roadside,
            pol1002Collision, pol1002Comprehensive, pol1002Pd, pol1002Bi, pol1002Roadside,
            pol1003Collision, pol1003Comprehensive, pol1003Pd, pol1003Bi, pol1003Roadside,
            pol1004Collision, pol1004Comprehensive, pol1004Pd, pol1004Bi, pol1004Roadside,
            pol1005Collision, pol1005Comprehensive, pol1005Pd, pol1005Bi, pol1005Roadside
        );

        // Company Repair Benchmarks: 5 categories x 3 vehicle classes (§12).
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

        // Employees
        var alex = new Employee
        {
            FirstName = "Alex",
            LastName = "Chen",
            Email = "alex@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Senior,
            Department = autoClaims,
            DailyCapacity = 15,
            IsActive = true
        };
        var dana = new Employee
        {
            FirstName = "Dana",
            LastName = "Osei",
            Email = "dana@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Junior,
            Department = autoClaims,
            DailyCapacity = 15,
            IsActive = true
        };
        var sam = new Employee
        {
            FirstName = "Sam",
            LastName = "Whitfield",
            Email = "sam@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Senior,
            Department = autoClaims,
            DailyCapacity = 15,
            IsActive = true
        };
        var taylor = new Employee
        {
            FirstName = "Taylor",
            LastName = "Brooks",
            Email = "taylor@test.com",
            Role = EmployeeRole.Admin,
            AdjusterLevel = null,
            Department = autoClaims,
            DailyCapacity = 0,
            IsActive = true
        };
        context.Employees.AddRange(alex, dana, sam, taylor);
        // Who handles which kind of claim (LOB Phase 4b), so each line has a senior and a junior:
        // Alex (Senior) cars, Sam (Senior) homes, Dana (Junior) both.
        context.EmployeeSpecialties.AddRange(
            new EmployeeSpecialty { Employee = alex, Family = ProductFamily.Auto },
            new EmployeeSpecialty { Employee = sam, Family = ProductFamily.Property },
            new EmployeeSpecialty { Employee = dana, Family = ProductFamily.Auto },
            new EmployeeSpecialty { Employee = dana, Family = ProductFamily.Property });

        // Claims
        var claim1 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = camry, OwnVehicleDamaged = true },
            Policy = pol1001,
            Customer = jordan,
            Department = autoClaims,
            AssignedEmployee = alex,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Rear-ended at a stoplight; moderate bumper and trunk damage.",
            IncidentDate = new DateOnly(2026, 9, 8),
            IncidentTime = new TimeOnly(8, 30),
            IncidentLocation = "Main St & 5th Ave, Springfield",
            EstimatedLossAmount = 4200m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Medium
        };

        var claim2 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = civic, OwnVehicleDamaged = true },
            Policy = pol1004,
            Customer = elena,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.WeatherOrNaturalEvent,
            IncidentTypeLabel = "Windshield Damage",
            IncidentDescription = "Cracked windshield from road debris kicked up by a passing truck on the highway.",
            IncidentDate = new DateOnly(2026, 9, 9),
            IncidentTime = new TimeOnly(14, 15),
            IncidentLocation = "I-90 near Exit 12",
            EstimatedLossAmount = 850m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low
        };

        var claim3 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = bmwX5, OwnVehicleDamaged = true, NeededTowingOrRental = true },
            Policy = pol1002,
            Customer = priya,
            Department = autoClaims,
            AssignedEmployee = sam,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Multi-Vehicle Collision",
            IncidentDescription = "Three-car pileup on the freeway during heavy rain; significant front-end damage.",
            IncidentDate = new DateOnly(2026, 9, 5),
            IncidentTime = new TimeOnly(17, 45),
            IncidentLocation = "Route 9 Freeway, Northbound",
            EstimatedLossAmount = 18500m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.High
        };

        var claim4 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = altima, OwnVehicleDamaged = true },
            Policy = pol1002,
            Customer = priya,
            Department = autoClaims,
            AssignedEmployee = alex,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Hit-and-Run Collision",
            IncidentDescription = "Vehicle struck by an unknown driver while parked overnight; side mirror and door damage consistent with a hit-and-run.",
            IncidentDate = new DateOnly(2026, 9, 10),
            IncidentTime = new TimeOnly(6, 0),
            IncidentLocation = "Parking garage, 2nd Ave",
            EstimatedLossAmount = 3600m,
            PoliceReportStatus = PoliceReportStatus.Pending,
            Status = ClaimStatus.MoreInfoRequired,
            Severity = ClaimSeverity.Medium
        };

        var claim5 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = modelY, OwnVehicleDamaged = true },
            Policy = pol1003,
            Customer = marcus,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.Vandalism,
            IncidentTypeLabel = "Vandalism",
            IncidentDescription = "Door keyed while parked in a grocery store lot; noticeable scratch across the door panel.",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(11, 20),
            IncidentLocation = "Grocery store lot, Elm St",
            // $1,850 loss less the $1,000 Comprehensive deductible: $850 approved, ready to settle.
            EstimatedLossAmount = 1850m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.Approved,
            DecisionType = DecisionType.Full,
            PayableAmount = 850m,
            Severity = ClaimSeverity.Low,
            DecisionReason = "Vandalism confirmed via submitted photos; repair estimate is consistent with the reported damage. Approved under Comprehensive coverage."
        };

        var claim6 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = modelY, OwnVehicleDamaged = true },
            Policy = pol1003,
            Customer = marcus,
            Department = autoClaims,
            AssignedEmployee = sam,
            IncidentType = IncidentType.WeatherOrNaturalEvent,
            IncidentTypeLabel = "Storm-Related Rollover",
            IncidentDescription = "Vehicle swerved to avoid a fallen tree during a storm and rolled into a roadside ditch; total loss suspected.",
            IncidentDate = new DateOnly(2026, 8, 28),
            IncidentTime = new TimeOnly(22, 10),
            IncidentLocation = "Rural Route 4",
            EstimatedLossAmount = 21000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.Denied,
            Severity = ClaimSeverity.High,
            DecisionReason = "Post-incident inspection found the rollover was caused by a pre-existing mechanical steering failure rather than the reported storm event; mechanical failure is not a covered peril under Comprehensive coverage."
        };

        var claim7 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = camry, OwnVehicleDamaged = true },
            Policy = pol1001,
            Customer = jordan,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.WeatherOrNaturalEvent,
            IncidentTypeLabel = "Hail Damage",
            IncidentDescription = "Hail storm caused dents across the hood and roof.",
            IncidentDate = new DateOnly(2026, 9, 11),
            IncidentTime = new TimeOnly(16, 0),
            IncidentLocation = "Home driveway, Oak Ln",
            EstimatedLossAmount = 4800m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Medium
        };

        var claim8 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = altima, OwnVehicleDamaged = true },
            Policy = pol1002,
            Customer = priya,
            Department = autoClaims,
            AssignedEmployee = alex,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Fender Bender",
            IncidentDescription = "Light contact while backing out of a driveway; minor scuff on the rear bumper.",
            IncidentDate = new DateOnly(2026, 9, 12),
            IncidentTime = new TimeOnly(9, 5),
            IncidentLocation = "Residential driveway, Birch Ct",
            EstimatedLossAmount = 650m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low
        };

        // Scenario claims for manual testing and presentations (sample-documents/README.md).
        // Their documents arrive as customer uploads waiting for the adjuster's review.
        var claim9 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = ioniq5, OwnVehicleDamaged = true },
            Policy = pol1005,
            Customer = daniel,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Front-End Collision",
            IncidentDescription = "Struck at a four-way stop by a driver who failed to yield; front bumper, headlamp and front sensors damaged.",
            IncidentDate = new DateOnly(2026, 9, 18),
            IncidentTime = new TimeOnly(8, 40),
            IncidentLocation = "Maple Ave & 3rd St, Edison",
            EstimatedLossAmount = 11000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Medium
        };

        var claim10 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = gle, OwnVehicleDamaged = true },
            Policy = pol1004,
            Customer = elena,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.Vandalism,
            IncidentTypeLabel = "Vandalism - Keyed Doors",
            IncidentDescription = "Both driver-side doors keyed and the driver mirror glass broken overnight in a parking garage.",
            IncidentDate = new DateOnly(2026, 9, 20),
            IncidentTime = new TimeOnly(23, 0),
            IncidentLocation = "City Center Garage, Level 3",
            EstimatedLossAmount = 6000m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Medium
        };

        var claim11 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = modelY, OwnVehicleDamaged = true },
            Policy = pol1003,
            Customer = marcus,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Rear-End Collision",
            IncidentDescription = "Rear-ended while stopped in traffic; rear bumper and tail lamp damaged, backup camera not working.",
            IncidentDate = new DateOnly(2026, 9, 22),
            IncidentTime = new TimeOnly(17, 15),
            IncidentLocation = "Route 27 Southbound",
            EstimatedLossAmount = 4400m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Medium
        };

        var claim12 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = altima, OwnVehicleDamaged = true },
            Policy = pol1002,
            Customer = priya,
            Department = autoClaims,
            AssignedEmployee = sam,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Parking Lot Collision",
            IncidentDescription = "A delivery van backed into the front of the parked vehicle; front bumper and headlamp damaged.",
            IncidentDate = new DateOnly(2026, 9, 15),
            IncidentTime = new TimeOnly(12, 30),
            IncidentLocation = "Oak Plaza parking lot",
            EstimatedLossAmount = 3200m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Low
        };

        var claim13 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = civic, OwnVehicleDamaged = true },
            Policy = pol1004,
            Customer = elena,
            Department = autoClaims,
            AssignedEmployee = alex,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Highway Collision",
            IncidentDescription = "Hit the guardrail after being cut off on the highway; heavy front-end and structural damage, airbags deployed.",
            IncidentDate = new DateOnly(2026, 9, 16),
            IncidentTime = new TimeOnly(21, 5),
            IncidentLocation = "I-287 near Exit 10",
            EstimatedLossAmount = 24000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.High
        };

        // Weather damage on PA05 (Daniel), which has no Comprehensive: nothing is payable, so the
        // claim reaches the adjuster with no linked coverage (the denial scenario).
        var claim14 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = ioniq5, OwnVehicleDamaged = true },
            Policy = pol1005,
            Customer = daniel,
            Department = autoClaims,
            AssignedEmployee = alex,
            IncidentType = IncidentType.WeatherOrNaturalEvent,
            IncidentTypeLabel = "Hail Damage",
            IncidentDescription = "Hail storm dented the hood, roof and trunk while parked outdoors.",
            IncidentDate = new DateOnly(2026, 9, 19),
            IncidentTime = new TimeOnly(15, 30),
            IncidentLocation = "Home driveway, Pine St",
            EstimatedLossAmount = 3800m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Low
        };

        // Reported from documents (smart intake): the estimate and photo came with the claim, the
        // police report was promised for later. Approval waits for it (or a logged waiver).
        var claim15 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = modelY, OwnVehicleDamaged = true, DamagedArea = "Right side" },
            Policy = pol1003,
            Customer = marcus,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision with Vehicle or Object",
            IncidentDescription = "Marcus's 2024 Tesla Model Y was damaged on the right side in a collision on 1 Oct 2026 at US-9 Southbound near Exit 135, Woodbridge. Northgate Collision Center estimates $3,220 for 3 repairs.",
            IncidentDate = new DateOnly(2026, 10, 1),
            IncidentTime = new TimeOnly(8, 15),
            IncidentLocation = "US-9 Southbound near Exit 135, Woodbridge, NJ 07095",
            EstimatedLossAmount = 3220m,
            PoliceReportStatus = PoliceReportStatus.Pending,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Medium
        };
        claim15.PendingDocuments.Add(new ClaimPendingDocument
        {
            DocumentType = ClaimDocumentType.PoliceReport,
            PromisedAt = new DateTime(2026, 10, 2, 8, 0, 0, DateTimeKind.Utc),
            DueAt = DateTime.UtcNow.Date.AddDays(PoliceReportDueInDays).AddHours(8),
        });

        // Reported from photos only: the repair estimate is promised and the cost is not known yet
        // (severity from the customer's rough range). The estimate, once uploaded, fills both in.
        var claim16 = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = altima, OwnVehicleDamaged = true, DamagedArea = "Rear" },
            Policy = pol1002,
            Customer = priya,
            Department = autoClaims,
            AssignedEmployee = dana,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision with Vehicle or Object",
            IncidentDescription = "Priya's 2023 Nissan Altima was damaged at the rear in a collision on 5 Oct 2026 at Oak Plaza parking lot, Edison. A repair estimate will follow.",
            IncidentDate = new DateOnly(2026, 10, 5),
            IncidentTime = new TimeOnly(18, 10),
            IncidentLocation = "Oak Plaza parking lot, Edison, NJ 08820",
            EstimatedLossAmount = null,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Medium
        };
        claim16.PendingDocuments.Add(new ClaimPendingDocument
        {
            DocumentType = ClaimDocumentType.RepairEstimate,
            PromisedAt = new DateTime(2026, 10, 8, 8, 0, 0, DateTimeKind.Utc),
            DueAt = DateTime.UtcNow.Date.AddDays(EstimateDueInDays).AddHours(8),
        });

        // LOB Phase 4b: Jordan's kitchen fire at his home (PH01), waiting for review. The fire report is promised;
        // the photos are attached. High severity, so it went to the senior who handles Property (Sam).
        var claim17 = new Claim
        {
            Property = new PropertyClaimDetails
            {
                InsuredProperty = ph01.InsuredProperty!, HouseDamaged = true, BelongingsDamaged = true, StayedElsewhere = true,
                StayedElsewhereSince = new DateOnly(2026, 10, 18), SafeToLiveIn = false, FireDepartmentCalled = true, FireReportNumber = "EFD-2026-1184",
            },
            Policy = ph01,
            Customer = jordan,
            Department = propertyClaims,
            AssignedEmployee = sam,
            IncidentType = IncidentType.Fire,
            IncidentTypeLabel = "Fire or smoke",
            IncidentDescription = "A pan caught fire on the stove while cooking. The fire spread to the kitchen cabinets before we put it out. Smoke went through the ground floor.",
            IncidentDate = new DateOnly(2026, 10, 18),
            IncidentTime = new TimeOnly(19, 40),
            IncidentLocation = ph01.InsuredProperty!.DisplayAddress,
            EstimatedLossAmount = 18500m,
            PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.High
        };
        claim17.PendingDocuments.Add(new ClaimPendingDocument
        {
            DocumentType = ClaimDocumentType.FireReport,
            PromisedAt = new DateTime(2026, 10, 19, 9, 0, 0, DateTimeKind.Utc),
            DueAt = DateTime.UtcNow.Date.AddDays(FireReportDueInDays).AddHours(8),
        });

        var claims = new[] { claim1, claim2, claim3, claim4, claim5, claim6, claim7, claim8,
            claim9, claim10, claim11, claim12, claim13, claim14, claim15, claim16, claim17 };
        foreach (var claim in claims)
        {
            claim.ClaimNumber = await numbers.NextClaimNumberAsync();
        }
        context.Claims.AddRange(claims);

        // Each claim's links must equal the included components derived from its facts
        // (CoverageComponents.Derive — the same rule real submissions use).
        context.ClaimCoverages.AddRange(
            new ClaimCoverage { Claim = claim17, PolicyCoverage = ph01Dwelling },
            new ClaimCoverage { Claim = claim17, PolicyCoverage = ph01Belongings },
            new ClaimCoverage { Claim = claim17, PolicyCoverage = ph01LossOfUse },
            new ClaimCoverage { Claim = claim1, PolicyCoverage = pol1001Collision },
            new ClaimCoverage { Claim = claim2, PolicyCoverage = pol1004Comprehensive },
            new ClaimCoverage { Claim = claim3, PolicyCoverage = pol1002Collision },
            new ClaimCoverage { Claim = claim3, PolicyCoverage = pol1002Roadside },
            new ClaimCoverage { Claim = claim4, PolicyCoverage = pol1002Collision },
            new ClaimCoverage { Claim = claim5, PolicyCoverage = pol1003Comprehensive, PayableAmount = 850m },
            new ClaimCoverage { Claim = claim6, PolicyCoverage = pol1003Comprehensive },
            new ClaimCoverage { Claim = claim7, PolicyCoverage = pol1001Comprehensive },
            new ClaimCoverage { Claim = claim8, PolicyCoverage = pol1002Collision },
            new ClaimCoverage { Claim = claim9, PolicyCoverage = pol1005Collision },
            new ClaimCoverage { Claim = claim10, PolicyCoverage = pol1004Comprehensive },
            new ClaimCoverage { Claim = claim11, PolicyCoverage = pol1003Collision },
            new ClaimCoverage { Claim = claim12, PolicyCoverage = pol1002Collision },
            new ClaimCoverage { Claim = claim13, PolicyCoverage = pol1004Collision },
            new ClaimCoverage { Claim = claim15, PolicyCoverage = pol1003Collision },
            new ClaimCoverage { Claim = claim16, PolicyCoverage = pol1002Collision }
        );

        // Customer uploads with real files from sample-documents (copied into storage at startup).
        context.ClaimDocuments.AddRange(
            SeedDocument(claim1, ClaimDocumentType.DamagePhoto, "CL01/attached/damage-photo-1.jpg", new DateTime(2026, 9, 8, 14, 0, 0)),
            SeedDocument(claim9, ClaimDocumentType.RepairEstimate, "CL09/attached/ioniq5-repair-estimate.pdf", new DateTime(2026, 9, 19, 10, 5, 0)),
            SeedDocument(claim9, ClaimDocumentType.PoliceReport, "CL09/attached/ioniq5-police-report.pdf", new DateTime(2026, 9, 19, 10, 6, 0)),
            SeedDocument(claim9, ClaimDocumentType.DamagePhoto, "CL09/attached/ioniq5-front.jpg", new DateTime(2026, 9, 19, 10, 7, 0)),
            SeedDocument(claim9, ClaimDocumentType.DamagePhoto, "CL09/attached/ioniq5-sensor.jpg", new DateTime(2026, 9, 19, 10, 7, 30)),
            SeedDocument(claim10, ClaimDocumentType.RepairEstimate, "CL10/attached/gle-repair-estimate.pdf", new DateTime(2026, 9, 22, 9, 30, 0)),
            SeedDocument(claim10, ClaimDocumentType.DamagePhoto, "CL10/attached/gle-doors.jpg", new DateTime(2026, 9, 22, 9, 31, 0)),
            SeedDocument(claim10, ClaimDocumentType.DamagePhoto, "CL10/attached/gle-mirror.jpg", new DateTime(2026, 9, 22, 9, 31, 30)),
            SeedDocument(claim11, ClaimDocumentType.RepairEstimate, "CL11/attached/model-y-repair-estimate.pdf", new DateTime(2026, 9, 23, 16, 0, 0)),
            SeedDocument(claim11, ClaimDocumentType.DamagePhoto, "CL11/attached/model-y-rear.jpg", new DateTime(2026, 9, 23, 16, 1, 0)),
            SeedDocument(claim12, ClaimDocumentType.RepairEstimate, "CL12/attached/altima-repair-estimate.pdf", new DateTime(2026, 9, 16, 11, 0, 0)),
            SeedDocument(claim12, ClaimDocumentType.PoliceReport, "CL12/attached/altima-police-report.pdf", new DateTime(2026, 9, 16, 11, 1, 0)),
            SeedDocument(claim12, ClaimDocumentType.DamagePhoto, "CL12/attached/altima-front.jpg", new DateTime(2026, 9, 16, 11, 2, 0)),
            SeedDocument(claim13, ClaimDocumentType.RepairEstimate, "CL13/attached/civic-repair-estimate.pdf", new DateTime(2026, 9, 17, 15, 0, 0)),
            SeedDocument(claim13, ClaimDocumentType.PoliceReport, "CL13/attached/civic-police-report.pdf", new DateTime(2026, 9, 17, 15, 1, 0)),
            SeedDocument(claim13, ClaimDocumentType.DamagePhoto, "CL13/attached/civic-front.jpg", new DateTime(2026, 9, 17, 15, 2, 0)),
            SeedDocument(claim13, ClaimDocumentType.DamagePhoto, "CL13/attached/civic-airbags.jpg", new DateTime(2026, 9, 17, 15, 2, 30)),
            SeedDocument(claim14, ClaimDocumentType.DamagePhoto, "CL14/attached/ioniq5-hail.jpg", new DateTime(2026, 9, 19, 18, 0, 0)),
            SeedDocument(claim15, ClaimDocumentType.RepairEstimate, "intake/3-marcus-sideswipe-report-later/model-y-repair-estimate.pdf", new DateTime(2026, 10, 2, 8, 0, 0)),
            SeedDocument(claim15, ClaimDocumentType.DamagePhoto, "intake/3-marcus-sideswipe-report-later/model-y-side.jpg", new DateTime(2026, 10, 2, 8, 0, 30)),
            SeedDocument(claim16, ClaimDocumentType.DamagePhoto, "intake/5-priya-photos-only/IMG_4821.jpg", new DateTime(2026, 10, 8, 8, 0, 0)),
            SeedDocument(claim16, ClaimDocumentType.DamagePhoto, "intake/5-priya-photos-only/IMG_4822.jpg", new DateTime(2026, 10, 8, 8, 0, 30)),
            SeedDocument(claim17, ClaimDocumentType.DamagePhoto, "home/1-jordan-kitchen-fire/kitchen-fire-stove.jpg", new DateTime(2026, 10, 19, 8, 30, 0)),
            SeedDocument(claim17, ClaimDocumentType.DamagePhoto, "home/1-jordan-kitchen-fire/kitchen-smoke-ceiling.jpg", new DateTime(2026, 10, 19, 8, 30, 30)));

        context.ClaimNotes.Add(new ClaimNote
        {
            Claim = claim1,
            Employee = alex,
            Text = "Reviewed damage photos; awaiting repair estimate confirmation."
        });

        context.InformationRequests.Add(new InformationRequest
        {
            Claim = claim1,
            RequestedByEmployee = alex,
            Message = "Please provide a repair estimate from a certified shop.",
            RequestedDocumentTypes = RequestedDocumentTypesHelper.Format(new[] { ClaimDocumentType.RepairEstimate }),
            Status = InformationRequestStatus.Open
        });

        context.InformationRequests.Add(new InformationRequest
        {
            Claim = claim4,
            RequestedByEmployee = alex,
            Message = "Please provide the remaining documents needed for review.",
            RequestedDocumentTypes = RequestedDocumentTypesHelper.Format(new[]
            {
                ClaimDocumentType.PoliceReport,
                ClaimDocumentType.DamagePhoto
            }),
            Status = InformationRequestStatus.Open
        });

        // Realistic "submitted" dates so ages and the Dashboard's charts mean something: the
        // morning after the incident, or an hour before the claim's first seeded document if
        // that came sooner (a customer can't upload to a claim that doesn't exist yet).
        var seededDocuments = context.ChangeTracker.Entries<ClaimDocument>().Select(e => e.Entity).ToList();
        foreach (var claim in claims)
        {
            var submitted = claim.IncidentDate.AddDays(1).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
            var firstUpload = seededDocuments.Where(d => d.Claim == claim).Select(d => (DateTime?)d.UploadedAt).Min();
            claim.CreatedAt = firstUpload is { } upload && upload <= submitted ? upload.AddHours(-1) : submitted;
        }

        // Coverage rows and claims belong to their policy's (only) term.
        foreach (var coverage in context.ChangeTracker.Entries<PolicyCoverage>().Select(e => e.Entity))
        {
            coverage.PolicyTerm = coverage.Policy.Terms.Single();
        }
        foreach (var claim in claims)
        {
            claim.PolicyTerm = claim.Policy.Terms.Single();
        }

        await context.SaveChangesAsync();
        await SeedCommercialExamplesAsync(context, numbers, daniel, elena, alex);
    }

    // Stage 5: one General Liability and one Workers' Comp policy over several terms, each with a closed claim
    // and its exact money record and status history, as the data generator will make them (GL01, WC01, then
    // CL18 and CL19 on a fresh database).
    private static async Task SeedCommercialExamplesAsync(ApplicationDbContext context, INumberGenerator numbers,
        Customer daniel, Customer elena, Employee alex)
    {
        var commercial = new Department { Name = "Commercial Claims" };
        context.Departments.Add(commercial);

        static PolicyTerm Term(int number, DateOnly from, DateOnly to, decimal premium) =>
            new() { TermNumber = number, TermType = number == 1 ? TermType.New : TermType.Renewal, EffectiveDate = from, ExpirationDate = to,
                WrittenPremium = premium };

        // Daniel's restaurant: General Liability, renewed twice.
        var gl = new Policy
        {
            PolicyNumber = await numbers.NextPolicyNumberAsync(ProductLine.GeneralLiability), ProductLine = ProductLine.GeneralLiability,
            Customer = daniel, EffectiveDate = new DateOnly(2024, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31),
            CoverageLimit = 1000000m, Deductible = 1000m, IsActive = true, State = "NJ",
            InsuredBusiness = new InsuredBusiness { LegalName = "Harbor Point Bistro LLC", Industry = "Restaurant", Employees = 22, AnnualRevenue = 1800000m, State = "NJ" },
        };
        var glTerms = new[]
        {
            Term(1, new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 31), 4200m),
            Term(2, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), 4450m),
            Term(3, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 4700m),
        };
        PolicyCoverage glBodily = null!;
        foreach (var term in glTerms)
        {
            gl.Terms.Add(term);
            var bodily = new PolicyCoverage { Policy = gl, PolicyTerm = term, CoverageType = CoverageType.BodilyInjuryAndPropertyDamage, IsIncluded = true,
                Limit = 1000000m, AggregateLimit = 2000000m, Deductible = 1000m };
            context.PolicyCoverages.AddRange(bodily,
                new PolicyCoverage { Policy = gl, PolicyTerm = term, CoverageType = CoverageType.PersonalAndAdvertisingInjury, IsIncluded = true, Limit = 1000000m, Deductible = 1000m },
                new PolicyCoverage { Policy = gl, PolicyTerm = term, CoverageType = CoverageType.PremisesMedicalPayments, IsIncluded = true, PerPersonLimit = 5000m },
                new PolicyCoverage { Policy = gl, PolicyTerm = term, CoverageType = CoverageType.DamageToRentedPremises, IsIncluded = true, Limit = 100000m, Deductible = 1000m });
            if (term.TermNumber == 2) glBodily = bodily;
        }

        // Elena's landscaping business: Workers' Comp, renewed once.
        var wc = new Policy
        {
            PolicyNumber = await numbers.NextPolicyNumberAsync(ProductLine.WorkersComp), ProductLine = ProductLine.WorkersComp,
            Customer = elena, EffectiveDate = new DateOnly(2025, 4, 1), ExpirationDate = new DateOnly(2027, 3, 31),
            CoverageLimit = 1000000m, Deductible = 0m, IsActive = true, State = "NJ",
            InsuredBusiness = new InsuredBusiness { LegalName = "Garcia Landscaping LLC", Industry = "Landscaping", Employees = 18, AnnualRevenue = 1400000m,
                AnnualPayroll = 720000m, State = "NJ" },
        };
        var wcTerms = new[]
        {
            Term(1, new DateOnly(2025, 4, 1), new DateOnly(2026, 3, 31), 18200m),
            Term(2, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), 18900m),
        };
        PolicyCoverage wcStatutory = null!;
        foreach (var term in wcTerms)
        {
            wc.Terms.Add(term);
            var statutory = new PolicyCoverage { Policy = wc, PolicyTerm = term, CoverageType = CoverageType.WorkersCompensation, IsIncluded = true };
            context.PolicyCoverages.AddRange(statutory,
                new PolicyCoverage { Policy = wc, PolicyTerm = term, CoverageType = CoverageType.EmployersLiability, IsIncluded = true,
                    Limit = 1000000m, AggregateLimit = 1000000m, PerPersonLimit = 1000000m });
            if (term.TermNumber == 1) wcStatutory = statutory;
        }
        context.Policies.AddRange(gl, wc);

        static DateTime At(int y, int m, int d, int h = 9) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);
        static ClaimTransaction Money(Claim claim, TransactionType type, ReserveBucket pot, decimal amount, DateOnly date, string reason) =>
            new() { Claim = claim, TransactionType = type, ReserveBucket = pot, Amount = amount, EffectiveDate = date, Reason = reason, CreatedAt = date.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc) };
        static ClaimStatusChange Status(Claim claim, ClaimStatus? from, ClaimStatus to, DateTime at) =>
            new() { Claim = claim, FromStatus = from, ToStatus = to, ChangedAt = at };

        // A guest slipped in the restaurant: a lawsuit, settled, closed (term 2).
        var slip = new Claim
        {
            ClaimNumber = await numbers.NextClaimNumberAsync(), Policy = gl, PolicyTerm = glTerms[1], Customer = daniel, Department = commercial, AssignedEmployee = alex,
            ClaimantType = ClaimantType.ThirdParty,
            ThirdPartyClaimant = new ThirdPartyClaimant { Name = "Maria Lopez", RepresentedByAttorney = true, AttorneyName = "Dana Whitaker, Esq.", DemandAmount = 60000m },
            Liability = new LiabilityClaimDetails { Allegation = LiabilityAllegation.BodilyInjury, LawsuitFiled = true, LawsuitFiledOn = new DateOnly(2025, 6, 10), DefenseCounsel = "Reyes & Kim LLP" },
            IncidentType = IncidentType.PremisesInjury, IncidentTypeLabel = "Customer slipped in the dining room",
            IncidentDescription = "A guest slipped on a wet floor near the kitchen door and broke her wrist. Settled with the claimant on Feb 5, 2026.",
            IncidentDate = new DateOnly(2025, 3, 14), IncidentTime = new TimeOnly(20, 10), IncidentLocation = "Harbor Point Bistro, 210 River Street, Hoboken, NJ 07030",
            EstimatedLossAmount = 25000m, ReportedLossAmount = 25000m, PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.Closed, Severity = ClaimSeverity.High, DecisionType = DecisionType.Full, PayableAmount = 30000m,
            DecisionReason = "Settled with the claimant for $30,000.", CreatedAt = At(2025, 3, 16), ClosedAt = At(2026, 2, 6, 15),
        };
        context.Claims.Add(slip);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = slip, PolicyCoverage = glBodily });
        context.ClaimTransactions.AddRange(
            Money(slip, TransactionType.ReserveSet, ReserveBucket.Loss, 25000m, new DateOnly(2025, 3, 16), "Claim reported"),
            Money(slip, TransactionType.ReserveChange, ReserveBucket.ALAE, 5000m, new DateOnly(2025, 3, 16), "Claim reported"),
            Money(slip, TransactionType.ReserveChange, ReserveBucket.Loss, 10000m, new DateOnly(2025, 6, 12), "Lawsuit filed"),
            Money(slip, TransactionType.ReserveChange, ReserveBucket.ALAE, 5000m, new DateOnly(2025, 6, 12), "Lawsuit filed"),
            Money(slip, TransactionType.Payment, ReserveBucket.ALAE, 4100m, new DateOnly(2025, 9, 30), "Defence invoice"),
            Money(slip, TransactionType.Payment, ReserveBucket.ALAE, 4500m, new DateOnly(2026, 1, 20), "Defence invoice"),
            Money(slip, TransactionType.Payment, ReserveBucket.Loss, 30000m, new DateOnly(2026, 2, 5), "Settlement with the claimant"),
            Money(slip, TransactionType.ReserveChange, ReserveBucket.Loss, -5000m, new DateOnly(2026, 2, 6), "Claim closed"),
            Money(slip, TransactionType.ReserveChange, ReserveBucket.ALAE, -1400m, new DateOnly(2026, 2, 6), "Claim closed"));
        context.ClaimStatusHistory.AddRange(
            Status(slip, null, ClaimStatus.New, At(2025, 3, 16)),
            Status(slip, ClaimStatus.New, ClaimStatus.UnderReview, At(2025, 3, 17)),
            Status(slip, ClaimStatus.UnderReview, ClaimStatus.Approved, At(2026, 1, 30)),
            Status(slip, ClaimStatus.Approved, ClaimStatus.SettlementInProgress, At(2026, 2, 1)),
            Status(slip, ClaimStatus.SettlementInProgress, ClaimStatus.Closed, At(2026, 2, 6, 15)));

        // A crew member strained his back lifting pavers: lost time, back to work, closed (term 1).
        var strain = new Claim
        {
            ClaimNumber = await numbers.NextClaimNumberAsync(), Policy = wc, PolicyTerm = wcTerms[0], Customer = elena, Department = commercial, AssignedEmployee = alex,
            WorkersComp = new WorkersCompClaimDetails { InjuredEmployeeName = "Luis Ortiz", JobTitle = "Crew member", Injury = WorkInjuryType.StrainOrSprain,
                BodyPart = "Lower back", LostTime = true, LostTimeDays = 18, BackToWorkOn = new DateOnly(2026, 4, 2) },
            IncidentType = IncidentType.WorkplaceInjury, IncidentTypeLabel = "Back strain lifting pavers",
            IncidentDescription = "Strained his lower back lifting pavers on a job site. Physical therapy; back to work on Apr 2, 2026.",
            IncidentDate = new DateOnly(2026, 3, 11), IncidentTime = new TimeOnly(14, 30), IncidentLocation = "Job site, 85 Elm Road, Princeton, NJ 08540",
            EstimatedLossAmount = 9000m, ReportedLossAmount = 9000m, PoliceReportStatus = PoliceReportStatus.NotAvailable,
            Status = ClaimStatus.Closed, Severity = ClaimSeverity.Medium, DecisionType = DecisionType.Full, PayableAmount = 9980m,
            DecisionReason = "Medical bills and wage benefits paid while off work.", CreatedAt = At(2026, 3, 12), ClosedAt = At(2026, 4, 20, 15),
        };
        context.Claims.Add(strain);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = strain, PolicyCoverage = wcStatutory });
        context.ClaimTransactions.AddRange(
            Money(strain, TransactionType.ReserveSet, ReserveBucket.Medical, 5000m, new DateOnly(2026, 3, 12), "Claim reported"),
            Money(strain, TransactionType.ReserveChange, ReserveBucket.Indemnity, 4000m, new DateOnly(2026, 3, 12), "Claim reported: lost time"),
            Money(strain, TransactionType.Payment, ReserveBucket.Medical, 2100m, new DateOnly(2026, 3, 20), "Clinic and imaging"),
            Money(strain, TransactionType.Payment, ReserveBucket.Indemnity, 1260m, new DateOnly(2026, 3, 26), "Wage benefits, 2 weeks"),
            Money(strain, TransactionType.ReserveChange, ReserveBucket.Medical, 1200m, new DateOnly(2026, 4, 1), "More physical therapy"),
            Money(strain, TransactionType.Payment, ReserveBucket.Indemnity, 1260m, new DateOnly(2026, 4, 9), "Wage benefits, 2 weeks"),
            Money(strain, TransactionType.Payment, ReserveBucket.Medical, 4100m, new DateOnly(2026, 4, 15), "Physical therapy"),
            Money(strain, TransactionType.Payment, ReserveBucket.Indemnity, 1260m, new DateOnly(2026, 4, 16), "Wage benefits, last"),
            Money(strain, TransactionType.ReserveChange, ReserveBucket.Indemnity, -220m, new DateOnly(2026, 4, 20), "Claim closed"));
        context.ClaimStatusHistory.AddRange(
            Status(strain, null, ClaimStatus.New, At(2026, 3, 12)),
            Status(strain, ClaimStatus.New, ClaimStatus.UnderReview, At(2026, 3, 12, 11)),
            Status(strain, ClaimStatus.UnderReview, ClaimStatus.Approved, At(2026, 3, 14)),
            Status(strain, ClaimStatus.Approved, ClaimStatus.SettlementInProgress, At(2026, 3, 14, 10)),
            Status(strain, ClaimStatus.SettlementInProgress, ClaimStatus.Closed, At(2026, 4, 20, 15)));

        await context.SaveChangesAsync();
    }

    private static ClaimDocument SeedDocument(Claim claim, ClaimDocumentType type, string samplePath, DateTime uploadedAt) => new()
    {
        Claim = claim,
        DocumentType = type,
        FileName = Path.GetFileName(samplePath),
        StoragePath = SeedStoragePrefix + samplePath,
        UploadedAt = uploadedAt,
        IsVisibleToCustomer = true
    };

    // Copies each seeded document's file from the repo's sample-documents folder into file
    // storage when it isn't there yet. Safe on every startup; files already stored (or real
    // uploads) are never touched. A missing sample file is logged, not fatal.
    public static async Task SeedDocumentFilesAsync(
        ApplicationDbContext context, IFileStorage storage, string sampleDocumentsRoot, ILogger logger)
    {
        var paths = await context.ClaimDocuments
            .Where(d => d.StoragePath.StartsWith(SeedStoragePrefix))
            .Select(d => d.StoragePath)
            .ToListAsync();

        foreach (var storagePath in paths)
        {
            if (await storage.ExistsAsync(storagePath))
            {
                continue;
            }

            var source = Path.Combine(sampleDocumentsRoot, storagePath[SeedStoragePrefix.Length..]);
            if (!File.Exists(source))
            {
                logger.LogWarning("Sample document {Source} not found; seeded document stays without a file.", source);
                continue;
            }

            await using var stream = File.OpenRead(source);
            await storage.SaveAsync(stream, storagePath);
        }
    }

    // Every seeded policy is in its first term, written in New Jersey (stage 6), where every demo address is.
    private static Policy NewPolicy(string number, Customer customer, DateOnly effective, DateOnly expires,
        decimal legacyLimit, decimal legacyDeductible) => new()
    {
        PolicyNumber = number,
        Customer = customer,
        EffectiveDate = effective,
        ExpirationDate = expires,
        CoverageLimit = legacyLimit,
        Deductible = legacyDeductible,
        IsActive = true,
        State = "NJ",
        Terms = { new PolicyTerm { TermNumber = 1, EffectiveDate = effective, ExpirationDate = expires } },
    };

    // Collision / Comprehensive: flat limit + deductible.
    private static PolicyCoverage PhysicalDamage(Policy policy, CoverageType type, decimal limit, decimal deductible) =>
        new() { Policy = policy, CoverageType = type, IsIncluded = true, Limit = limit, Deductible = deductible };

    // Property Damage Liability: per-accident limit, no deductible.
    private static PolicyCoverage PropertyDamage(Policy policy, decimal perAccident) =>
        new() { Policy = policy, CoverageType = CoverageType.PropertyDamageLiability, IsIncluded = true, PerAccidentLimit = perAccident };

    // Bodily Injury Liability: per-person + per-accident limits, no deductible.
    private static PolicyCoverage BodilyInjury(Policy policy, decimal perPerson, decimal perAccident) =>
        new() { Policy = policy, CoverageType = CoverageType.BodilyInjuryLiability, IsIncluded = true, PerPersonLimit = perPerson, PerAccidentLimit = perAccident };

    // Roadside & Mobility: one benefit cap; null cap means not included.
    private static PolicyCoverage Roadside(Policy policy, decimal? benefitCap) =>
        new() { Policy = policy, CoverageType = CoverageType.RoadsideMobility, IsIncluded = benefitCap is not null, Limit = benefitCap };

    // Seeds Identity roles and one AppUser login per existing Customer/Employee.
    // Independent of Seed()'s "empty database" guard above, and safe to call on
    // every startup: role/user creation is each individually checked first, so
    // re-running never creates duplicates or re-hashes an existing password.
    public static async Task SeedIdentityAsync(
        ApplicationDbContext context,
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole<int>> roleManager)
    {
        foreach (var roleName in new[] { "Customer", "Adjuster", "Admin" })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole<int>(roleName));
            }
        }

        foreach (var customer in await context.Customers.Where(c => !c.AwaitingSignUp && c.MergedIntoCustomerId == null).ToListAsync())
        {
            if (await userManager.FindByEmailAsync(customer.Email) is not null)
            {
                continue;
            }

            var user = new AppUser
            {
                UserName = customer.Email,
                Email = customer.Email,
                EmailConfirmed = true,
                CustomerId = customer.Id
            };

            var result = await userManager.CreateAsync(user, DevPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(user, "Customer");
            }
        }

        foreach (var employee in await context.Employees.Where(e => !e.IsSystem).ToListAsync())
        {
            if (await userManager.FindByEmailAsync(employee.Email) is not null)
            {
                continue;
            }

            var user = new AppUser
            {
                UserName = employee.Email,
                Email = employee.Email,
                EmailConfirmed = true,
                EmployeeId = employee.Id
            };

            var result = await userManager.CreateAsync(user, DevPassword);
            if (result.Succeeded)
            {
                var roleName = employee.Role == EmployeeRole.Admin ? "Admin" : "Adjuster";
                await userManager.AddToRoleAsync(user, roleName);
            }
        }
    }
}
