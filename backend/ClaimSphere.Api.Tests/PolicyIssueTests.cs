using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// The admin enters a policy as the insurer issued it; its holder then signs up and adds it.
public class PolicyIssueTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    internal sealed class FakeDecoder : IVinDecoder
    {
        public Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default) =>
            Task.FromResult<DecodedVin?>(new DecodedVin(2023, "Toyota", "RAV4", "Sport Utility Vehicle", null, VehicleClass.Standard));
    }

    private static ActivityLogger Logger(Data.ApplicationDbContext context) =>
        new(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    private static readonly List<IssueCoverageInput> Standard = new()
    {
        new(CoverageType.Collision, true, Deductible: 500m, Limit: 50000m),
        new(CoverageType.Comprehensive, true, Deductible: 500m, Limit: 50000m),
        new(CoverageType.PropertyDamageLiability, true, PerAccidentLimit: 50000m),
        new(CoverageType.BodilyInjuryLiability, true, PerPersonLimit: 50000m, PerAccidentLimit: 100000m),
        new(CoverageType.RoadsideMobility, false),
    };

    private static IssuePolicyInput Akanksh(params IssueCarInput[] cars) =>
        new("Akanksh", "Reddy", new DateOnly(1998, 7, 12), Gender.Male, Today, Today.AddYears(1).AddDays(-1), Standard, cars.ToList(), "akanksh@test.com", State: "NJ");

    [Fact]
    public async Task An_issued_policy_waits_for_its_holder_who_then_adds_it()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "nj-ar2301", 34000m)));

        Assert.Empty(errors);
        Assert.Equal("PA01", policy!.PolicyNumber);
        Assert.True(policy.Customer.AwaitingSignUp);
        Assert.Equal(5, policy.Coverages.Count);
        Assert.False(policy.Coverages.Single(c => c.CoverageType == CoverageType.RoadsideMobility).IsIncluded);
        var link = Assert.Single(policy.PolicyVehicles);
        Assert.Equal(("2023 Toyota RAV4", "NJ-AR2301", Today), (link.Vehicle.DisplayName, link.Vehicle.LicensePlate, link.CoveredFrom));
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.PolicyIssued);
        var row = Assert.Single((await service.ListAsync()).Items, r => r.PolicyNumber == "PA01");
        Assert.Null(row.AccountEmail);

        // Akanksh already has an account (made before the policy existed) and adds it.
        var account = new Customer { FirstName = "Akanksh", LastName = "Reddy", Email = "akanksh@test.com", DateOfBirth = new DateOnly(1998, 7, 12) };
        context.Customers.Add(account);
        context.SaveChanges();
        var linking = new PolicyAccountService(context, Logger(context), new FakeDecoder());
        Assert.Null(await linking.LinkPolicyAsync(account.Id, "PA01", new DateOnly(1998, 7, 12)));
        Assert.Equal("akanksh@test.com", (await service.ListAsync()).Items.Single(r => r.PolicyNumber == "PA01").AccountEmail);

        // The next one gets the next number.
        var (second, _) = await service.IssueAsync(Akanksh(new IssueCarInput("1HGCV1F34MA000123", "NJ-2", 20000m)));
        Assert.Equal("PA02", second!.PolicyNumber);
    }

    [Fact]
    public async Task A_car_on_another_active_policy_and_bad_details_are_refused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.VehicleA.VIN = "4T1CS24C5RU000001";
        context.SaveChanges();
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(Akanksh(
            new IssueCarInput("4T1CS24C5RU000001", "NJ-1", 30000m),
            new IssueCarInput("2T3RWRFV5PW000321", "NJ-2", 30000m),
            new IssueCarInput("2T3RWRFV3PW000321", "NJ-3", 500m)));

        Assert.Null(policy);
        Assert.StartsWith($"This car is already insured on {seed.PolicyA.PolicyNumber}", errors["car0"]);
        Assert.StartsWith("The VIN's check digit doesn't match", errors["car1"]);
        Assert.StartsWith("Enter a value between", errors["car2"]);

        var young = Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "NJ-3", 30000m)) with { DateOfBirth = Today.AddYears(-15), StartDate = Today.AddDays(-90) };
        var (_, more) = await service.IssueAsync(young);
        Assert.Equal("The policyholder must be at least 16.", more["dateOfBirth"]);
        Assert.StartsWith("A policy can't start more than 60 days back", more["startDate"]);
    }

    // LOB Phase 0: a policy records its product and gets only that product's coverages.
    [Fact]
    public async Task An_auto_policy_records_its_product_and_gets_the_five_auto_coverages()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 34000m)));

        Assert.Empty(errors);
        Assert.Equal(ProductLine.Auto, policy!.ProductLine);
        Assert.Equal(new[] { CoverageType.Collision, CoverageType.Comprehensive, CoverageType.PropertyDamageLiability,
            CoverageType.BodilyInjuryLiability, CoverageType.RoadsideMobility }, policy.Coverages.Select(c => c.CoverageType).Order());
    }

    [Fact]
    public async Task Inactive_and_not_yet_effective_coverage_definitions_are_left_out()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        context.CoverageDefinitions.Single(d => d.ProductLine == ProductLine.Auto && d.CoverageType == CoverageType.RoadsideMobility).IsActive = false;
        context.CoverageDefinitions.Single(d => d.ProductLine == ProductLine.Auto && d.CoverageType == CoverageType.Comprehensive).EffectiveDate = Today.AddDays(1);
        context.SaveChanges();
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 34000m)));

        Assert.Empty(errors);
        Assert.Equal(new[] { CoverageType.Collision, CoverageType.PropertyDamageLiability, CoverageType.BodilyInjuryLiability },
            policy!.Coverages.Select(c => c.CoverageType).Order());
    }

    [Fact]
    public async Task The_form_issues_only_personal_auto_and_homeowners()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());
        var policiesBefore = context.Policies.Count();

        foreach (var product in Enum.GetValues<ProductLine>().Where(p => p is not (ProductLine.Auto or ProductLine.Homeowners)))
        {
            var input = Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 34000m)) with { ProductLine = product };
            var (policy, errors) = await service.IssueAsync(input);
            Assert.Null(policy);
            // Stage 5: the other products' policies come from the data generator.
            Assert.Equal("The New policy form issues Personal Auto and Homeowners policies.", errors["productLine"]);
        }
        Assert.Equal(11, Enum.GetValues<ProductLine>().Length - 2);
        Assert.Equal(policiesBefore, context.Policies.Count());
    }

    [Fact]
    public void Every_product_has_a_family_and_its_own_prefix_and_counter()
    {
        var products = Enum.GetValues<ProductLine>();
        Assert.Equal(13, products.Length);
        Assert.All(products, p => Assert.True(BusinessNumbers.Products.ContainsKey(p), $"{p} has no number settings"));
        var prefixes = products.Select(BusinessNumbers.PolicyPrefix).ToList();
        Assert.Equal(prefixes.Count, prefixes.Distinct().Count());
        Assert.DoesNotContain(BusinessNumbers.ClaimPrefix, prefixes);
        Assert.Equal(products.Length, products.Select(BusinessNumbers.PolicySequence).Distinct().Count());
        Assert.Equal(("PA", "PH"), (BusinessNumbers.PolicyPrefix(ProductLine.Auto), BusinessNumbers.PolicyPrefix(ProductLine.Homeowners)));
        Assert.Equal(ProductFamily.Liability, BusinessNumbers.FamilyOf(ProductLine.Cyber));
        Assert.Equal(ProductFamily.Property, BusinessNumbers.FamilyOf(ProductLine.Condo));
        Assert.Equal(ProductFamily.Auto, BusinessNumbers.FamilyOf(ProductLine.CommercialAuto));
    }

    // LOB Phase 4a: Homeowners policies.
    private static readonly IssueHomeInput Home = new("17 Willow Court", "Metuchen", "nj", "08840", 2004, ConstructionType.Frame, 1850,
        340000m, 2016, RoofMaterial.AsphaltShingle, Occupancy.OwnerOccupied, "Garden State Home Loans", "GS-4410298");

    private static readonly List<IssueCoverageInput> HomeCoverages = new()
    {
        new(CoverageType.Dwelling, true, Deductible: 1000m, Limit: 340000m, ExtendedReplacementPercent: 25),
        new(CoverageType.OtherStructures, true, Limit: 34000m),
        new(CoverageType.PersonalProperty, true, Limit: 170000m, SettlementBasis: SettlementBasis.ActualCashValue),
        new(CoverageType.LossOfUse, true, Limit: 68000m, LimitMonths: 24),
        new(CoverageType.PersonalLiability, true, PerAccidentLimit: 300000m),
        new(CoverageType.MedicalPayments, false),
    };

    private static IssuePolicyInput Alicia(IssueHomeInput? home = null, List<IssueCoverageInput>? coverages = null) =>
        new("Alicia", "Moreno", new DateOnly(1990, 4, 12), Gender.Female, Today, Today.AddYears(1).AddDays(-1),
            coverages ?? HomeCoverages, new List<IssueCarInput>(), "alicia@test.com", ProductLine.Homeowners, home ?? Home);

    [Fact]
    public async Task A_homeowners_policy_is_issued_with_its_home_and_six_coverages()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(Alicia());

        Assert.Empty(errors);
        Assert.Equal(("PH01", ProductLine.Homeowners), (policy!.PolicyNumber, policy.ProductLine));
        var home = Assert.IsType<InsuredProperty>(policy.InsuredProperty);
        Assert.Equal(("17 Willow Court, Metuchen, NJ 08840", 2016, Occupancy.OwnerOccupied, "GS-4410298"),
            (home.DisplayAddress, home.RoofYear, home.Occupancy, home.MortgageLoanNumber));
        Assert.Equal(6, policy.Coverages.Count);
        Assert.Empty(policy.PolicyVehicles);
        var dwelling = policy.Coverages.Single(c => c.CoverageType == CoverageType.Dwelling);
        Assert.Equal((340000m, 1000m, 25), (dwelling.Limit, dwelling.Deductible, dwelling.ExtendedReplacementPercent));
        Assert.Equal(SettlementBasis.ActualCashValue, policy.Coverages.Single(c => c.CoverageType == CoverageType.PersonalProperty).SettlementBasis);
        Assert.Equal(24, policy.Coverages.Single(c => c.CoverageType == CoverageType.LossOfUse).LimitMonths);
        Assert.False(policy.Coverages.Single(c => c.CoverageType == CoverageType.MedicalPayments).IsIncluded);
        Assert.Equal((340000m, 1000m), (policy.CoverageLimit, policy.Deductible));
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.PolicyIssued && a.NewState!.EndsWith("Metuchen, NJ 08840"));
        var row = Assert.Single((await service.ListAsync()).Items, r => r.PolicyNumber == "PH01");
        Assert.Equal((ProductLine.Homeowners, "17 Willow Court, Metuchen, NJ 08840"), (row.ProductLine, row.HomeAddress));
    }

    [Fact]
    public async Task Bad_home_details_a_rented_home_and_missing_dwelling_are_refused()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var (_, bad) = await service.IssueAsync(Alicia(Home with { State = "New Jersey", Zip = "0884", YearBuilt = 1700, RoofYear = 1990, ReplacementCost = 20000m }));
        Assert.Equal("Use the 2-letter state, e.g. NJ.", bad["homeState"]);
        Assert.Equal("A ZIP has 5 digits.", bad["homeZip"]);
        Assert.StartsWith("The year built is between 1800", bad["homeYearBuilt"]);
        Assert.Equal("The rebuild cost is between $50,000 and $5,000,000.", bad["homeReplacementCost"]);

        var (_, rented) = await service.IssueAsync(Alicia(Home with { Occupancy = Occupancy.Rented }));
        Assert.Equal(HomeDetails.RentedOut, rented["homeOccupancy"]);

        var (_, noLoan) = await service.IssueAsync(Alicia(Home with { MortgageLoanNumber = " " }));
        Assert.StartsWith("Enter the mortgage loan number", noLoan["homeMortgage"]);

        var withoutDwelling = HomeCoverages.Select(c => c.Type == CoverageType.Dwelling ? c with { Included = false } : c).ToList();
        var (_, dwelling) = await service.IssueAsync(Alicia(coverages: withoutDwelling));
        Assert.StartsWith("A homeowners policy must include Dwelling", dwelling["coverages"]);

        var (_, months) = await service.IssueAsync(Alicia(coverages: HomeCoverages.Select(c => c.Type == CoverageType.LossOfUse ? c with { LimitMonths = 0 } : c).ToList()));
        Assert.StartsWith("Enter the limit and how many months", months[$"cov{CoverageType.LossOfUse}"]);

        var (_, cars) = await service.IssueAsync(Alicia() with { Cars = new() { new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 30000m) } });
        Assert.Equal("A homeowners policy doesn't insure cars.", cars["cars"]);

        var (_, homeOnAuto) = await service.IssueAsync(Akanksh(new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 30000m)) with { Home = Home });
        Assert.Equal("An auto policy doesn't insure a home.", homeOnAuto["home"]);

        Assert.Empty(context.Policies.Where(p => p.ProductLine == ProductLine.Homeowners));
    }

    [Fact]
    public async Task The_coverage_form_lists_each_products_coverages_with_their_amounts()
    {
        using var context = TestDb.Create();
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());

        var home = await service.CoverageFormAsync(ProductLine.Homeowners, null);
        var auto = await service.CoverageFormAsync(ProductLine.Auto, null);

        Assert.Equal(new[] { "Dwelling", "Other Structures", "Personal Property", "Loss of Use", "Personal Liability", "Medical Payments" },
            home.Select(c => c.Name));
        Assert.Equal(new[] { "limit", "deductible", "extendedReplacementPercent" }, home[0].Fields.Select(f => f.Key));
        Assert.Equal(new int?[] { null, 10, 50, 20, null, null }, home.Select(c => c.Fields[0].SuggestPercentOfDwelling));
        Assert.Equal(new[] { "limit", "limitMonths" }, home[3].Fields.Select(f => f.Key));
        Assert.Equal(5, auto.Count);
        Assert.Equal(new[] { "deductible", "limit" }, auto[0].Fields.Select(f => f.Key));
        // Stage 5: the other products list their coverages too (not offered on the form).
        Assert.Equal(new[] { "Bodily Injury & Property Damage", "Personal & Advertising Injury", "Premises Medical Payments", "Damage to Rented Premises" },
            (await service.CoverageFormAsync(ProductLine.GeneralLiability, null)).Select(c => c.Name));
    }

    [Fact]
    public async Task The_holder_adds_a_homeowners_policy_like_any_other()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder());
        await service.IssueAsync(Alicia());
        var account = new Customer { FirstName = "Alicia", LastName = "Moreno", Email = "alicia@test.com", DateOfBirth = new DateOnly(1990, 4, 12) };
        context.Customers.Add(account);
        context.SaveChanges();

        var linking = new PolicyAccountService(context, Logger(context), new FakeDecoder());
        Assert.Null(await linking.LinkPolicyAsync(account.Id, "PH01", new DateOnly(1990, 4, 12)));

        var policy = context.Policies.Include(p => p.InsuredProperty).Single(p => p.PolicyNumber == "PH01");
        Assert.Equal(account.Id, policy.CustomerId);
        Assert.Equal("Metuchen", policy.InsuredProperty!.City);
    }
}