using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// C1 and C2: a customer who signed up adds their policy with its number; cars are added or taken
// off by requests ClaimSphere checks and applies, or hands to a senior adjuster; a claim's car
// must be covered on the incident date.
public class PolicyAccountTests
{
    private const string RavVin = "2T3RWRFV3PW000321";   // a 2023 Toyota RAV4 Hybrid, check digit right
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private sealed class FakeDecoder : IVinDecoder
    {
        public Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default) =>
            Task.FromResult<DecodedVin?>(new DecodedVin(2023, "Toyota", "RAV4", "Sport Utility Vehicle", "Strong HEV", VehicleClass.Standard));
    }

    private static PolicyAccountService Service(ApplicationDbContext context) =>
        new(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }), new FakeDecoder());

    private static Policy CurrentPolicy(ApplicationDbContext context, Customer customer, string number)
    {
        var policy = new Policy { PolicyNumber = number, Customer = customer, EffectiveDate = Today.AddMonths(-1), ExpirationDate = Today.AddMonths(11), IsActive = true };
        context.Policies.Add(policy);
        context.SaveChanges();
        return policy;
    }

    [Theory]
    [InlineData("2T3RWRFV3PW000321", true)]
    [InlineData("1HGCV1F34MA000123", true)]
    [InlineData("1FMCU9J93NU000456", true)]
    [InlineData("2T3RWRFV5PW000321", false)]   // one digit off
    public void The_check_digit_catches_typos(string vin, bool right)
    {
        Assert.True(VinRules.IsWellFormed(vin));
        Assert.Equal(right, VinRules.CheckDigitIsRight(vin));
        Assert.False(VinRules.IsWellFormed("2T3RWRFV3PW00032O"));   // O isn't allowed
    }

    [Fact]
    public async Task A_new_account_adds_its_policy_with_the_number_and_date_of_birth()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var holder = new Customer { FirstName = "Alicia", LastName = "Moreno", Email = "alicia.moreno@policy.test", DateOfBirth = new DateOnly(1990, 4, 12), AwaitingSignUp = true };
        var car = new Vehicle { Customer = holder, Year = 2021, Make = "Honda", Model = "Accord", VIN = "1HGCV1F34MA000123", LicensePlate = "NJ-HA2101" };
        var policy = CurrentPolicy(context, holder, "POL-2006");
        context.PolicyVehicles.Add(new PolicyVehicle { Policy = policy, Vehicle = car });
        var account = new Customer { FirstName = "Alicia", LastName = "moreno", Email = "alicia@test.com" };
        var stranger = new Customer { FirstName = "Eve", LastName = "Other", Email = "eve@test.com" };
        context.Customers.AddRange(account, stranger);
        context.SaveChanges();
        var service = Service(context);

        const string noMatch = "We couldn't match that policy number and date of birth to your name. Check them against your policy documents.";
        Assert.Equal(noMatch, await service.LinkPolicyAsync(account.Id, "POL-2006", new DateOnly(1990, 4, 13)));
        Assert.Equal(noMatch, await service.LinkPolicyAsync(stranger.Id, "POL-2006", new DateOnly(1990, 4, 12)));   // not her name
        Assert.Equal(noMatch, await service.LinkPolicyAsync(account.Id, "POL-9999", new DateOnly(1990, 4, 12)));
        Assert.Null(await service.LinkPolicyAsync(account.Id, " POL-2006 ", new DateOnly(1990, 4, 12)));

        Assert.Equal(account.Id, context.Policies.Single(p => p.Id == policy.Id).CustomerId);
        Assert.Equal(account.Id, context.Vehicles.Single(v => v.Id == car.Id).CustomerId);
        Assert.Equal(new DateOnly(1990, 4, 12), context.Customers.Single(c => c.Id == account.Id).DateOfBirth);
        Assert.False(context.Customers.Single(c => c.Id == holder.Id).AwaitingSignUp);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.PolicyLinked);
        Assert.Equal("This policy is already on your account.", await service.LinkPolicyAsync(account.Id, "POL-2006", new DateOnly(1990, 4, 12)));

        // A policy whose holder already has an account (CustomerB) can't be taken over, even with
        // the right name and date of birth.
        seed.CustomerB.DateOfBirth = new DateOnly(1985, 1, 1);
        var lookalike = new Customer { FirstName = "Bo", LastName = seed.CustomerB.LastName, Email = "bo2@test.com" };
        context.Customers.Add(lookalike);
        context.SaveChanges();
        Assert.StartsWith("This policy is already linked to another account",
            await service.LinkPolicyAsync(lookalike.Id, seed.PolicyB.PolicyNumber, new DateOnly(1985, 1, 1)));
    }

    [Fact]
    public async Task A_car_that_passes_every_check_is_added_with_its_start_date()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = CurrentPolicy(context, seed.CustomerA, "POL-2007");
        var service = Service(context);

        var (request, error) = await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, RavVin, "nj-rv2309", Today.AddDays(3), 34000m));

        Assert.Null(error);
        Assert.Equal(VehicleRequestStatus.Applied, request!.Status);
        var link = context.PolicyVehicles.Single(pv => pv.PolicyId == policy.Id);
        Assert.Equal(Today.AddDays(3), link.CoveredFrom);
        var car = context.Vehicles.Single(v => v.Id == link.VehicleId);
        Assert.Equal(("Toyota", "RAV4", 2023, "NJ-RV2309", seed.CustomerA.Id), (car.Make, car.Model, car.Year, car.LicensePlate, car.CustomerId));
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.VehicleAdded);

        Assert.Equal("This car is already on your policy.", (await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, RavVin, "X", Today, 1m))).Error);
        Assert.StartsWith("Cover can start today", (await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, "1HGCV1F34MA000123", "X", Today.AddDays(-1), 20000m))).Error);
        Assert.StartsWith("A VIN has 17", (await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, "SHORT", "X", Today, 20000m))).Error);
    }

    [Fact]
    public async Task A_car_insured_by_someone_else_goes_to_a_senior_adjuster()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var junior = new Employee { FirstName = "Jo", LastName = "Junior", Email = "jo@test.com", Role = EmployeeRole.Adjuster, AdjusterLevel = AdjusterLevel.Junior, Department = seed.Department, IsActive = true };
        context.Employees.Add(junior);
        var policy = CurrentPolicy(context, seed.CustomerA, "POL-2008");
        seed.VehicleB.VIN = "1FMCU9J93NU000456";   // a real VIN (the test seed's has an I)
        context.SaveChanges();
        var service = Service(context);

        // CustomerB's car, still on CustomerB's policy.
        var (request, _) = await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, seed.VehicleB.VIN, "NJ-1", Today, 50000m));

        Assert.Equal(VehicleRequestStatus.NeedsReview, request!.Status);
        Assert.False(context.PolicyVehicles.Any(pv => pv.PolicyId == policy.Id));
        var pending = Assert.Single(await service.NeedingReviewAsync());
        Assert.Contains(pending.Checks, c => c.Name == PolicyAccountService.CheckElsewhere && !c.Passed && c.Detail.Contains(seed.PolicyB.PolicyNumber));

        Assert.Equal("Only a senior adjuster can decide vehicle requests.", await service.DecideAsync(request.Id, true, "Bill of sale received.", junior.Id));
        Assert.StartsWith("Write the reason", await service.DecideAsync(request.Id, true, "ok", seed.Adjuster.Id));
        Assert.Null(await service.DecideAsync(request.Id, true, "Bill of sale received from the seller.", seed.Adjuster.Id));
        Assert.True(context.PolicyVehicles.Any(pv => pv.PolicyId == policy.Id));
        Assert.Equal("Bill of sale received from the seller.", (await service.ForCustomerAsync(seed.CustomerA.Id)).Single().DecisionReason);
    }

    [Fact]
    public async Task Taking_a_car_off_sets_its_last_covered_day_and_claims_after_it_are_refused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var link = context.PolicyVehicles.Single(pv => pv.PolicyId == seed.PolicyA.Id);
        var service = Service(context);

        // PolicyA runs through 2026; take the car off at the end of the policy's first half.
        link.CoveredUntil = null;
        context.SaveChanges();
        var (request, error) = await service.RequestRemoveAsync(seed.CustomerA.Id, link.Id, Today);
        Assert.Null(error);
        Assert.Equal(VehicleRequestStatus.Applied, request!.Status);
        Assert.Equal(Today, context.PolicyVehicles.Single(pv => pv.Id == link.Id).CoveredUntil);

        // A claim dated before the car was added is refused (covered on the incident date).
        link.CoveredUntil = null;
        link.CoveredFrom = new DateOnly(2026, 9, 15);
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        var refused = await controller.CreateClaim(new CreateClaimRequest(seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", 2000m, PoliceReportStatus.Available, true, false, false, false));
        Assert.Contains("is covered on this policy from Sep 15, 2026", (string)Assert.IsType<BadRequestObjectResult>(refused).Value!);
    }

    [Fact]
    public void A_car_added_just_before_the_incident_is_a_risk_signal()
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = new Vehicle { Year = 2023, Make = "Toyota", Model = "RAV4", VIN = "2T3RWRFV3PW000321" } },
            Id = 1, ClaimNumber = "CLM-1", CustomerId = 1, IncidentDate = new DateOnly(2026, 10, 20), CreatedAt = new DateTime(2026, 10, 21),
            Policy = new Policy { PolicyNumber = "POL-1", EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31) },
        };
        var signals = RiskSignals.Run(new RiskInputs(claim, new(), new(), new(), new(), new(), new DateTime(2026, 10, 21)) { VehicleCoveredFrom = new DateOnly(2026, 10, 14) });

        var signal = Assert.Single(signals);
        Assert.Equal(("vehicle-added", RiskStrength.Medium), (signal.Key, signal.Strength));
        Assert.Equal("The car was added to the policy 6 days before the incident", signal.Title);
    }
}
