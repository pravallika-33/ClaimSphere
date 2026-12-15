using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Messages;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 6b: one record per person, car and home. A policy for someone ClaimSphere already knows (same email and
// date of birth) goes on their record; adding a policy merges the waiting record into the account; a car seen
// before is reused by its VIN; a home already on an active policy can't be insured twice.
public class OneRecordPerPersonTests
{
    private static readonly DateOnly Today = BusinessClock.Today;
    private const string RavVin = "2T3RWRFV3PW000321";   // check digit right
    private const string AccordVin = "1HGCV1F34MA000123";

    private static ActivityLogger Logger(ApplicationDbContext context) =>
        new(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    private static PolicyIssueService Issuer(ApplicationDbContext context, CustomerNotifier? notifier = null) =>
        new(context, Logger(context), new TestNumberGenerator(), new PolicyIssueTests.FakeDecoder(), notifier);

    private static IssuePolicyInput Car(string first, string last, DateOnly born, string email, string vin) =>
        new(first, last, born, Gender.Male, Today, Today.AddYears(1).AddDays(-1),
            new List<IssueCoverageInput> { new(CoverageType.Collision, true, 500m, 50000m) },
            new List<IssueCarInput> { new(vin, "NJ-1", 30000m) }, email, State: "NJ");

    private static IssuePolicyInput Home(string first, string email, string street) =>
        new(first, "Moreno", new DateOnly(1990, 4, 12), Gender.Female, Today, Today.AddYears(1).AddDays(-1),
            new List<IssueCoverageInput> { new(CoverageType.Dwelling, true, Deductible: 1000m, Limit: 340000m) },
            new List<IssueCarInput>(), email, ProductLine.Homeowners,
            new IssueHomeInput(street, "Metuchen", "NJ", "08840", 2004, ConstructionType.Frame, 1850, 340000m, 2016,
                RoofMaterial.AsphaltShingle, Occupancy.OwnerOccupied));

    [Fact]
    public async Task A_policy_for_an_existing_customer_goes_straight_onto_their_account()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var jordan = new Customer { FirstName = "Jordan", LastName = "Rivera", Email = "jordan.r@test.com", DateOfBirth = new DateOnly(1991, 6, 18) };
        context.Customers.Add(jordan);
        context.SaveChanges();
        var queue = new EmailQueue();
        var issuer = Issuer(context, new CustomerNotifier(context, queue, Options.Create(new EmailOptions { AppBaseUrl = "http://app.test" })));
        var people = context.Customers.Count();

        var lookup = await issuer.LookupHolderAsync("Jordan.R@test.com", new DateOnly(1991, 6, 18));
        Assert.Equal(("existing", "Jordan Rivera", true), (lookup.Status, lookup.Name, lookup.HasAccount));

        var (policy, errors) = await issuer.IssueAsync(Car("Jordan", "Rivera", new DateOnly(1991, 6, 18), "Jordan.R@test.com", RavVin));
        Assert.Empty(errors);
        Assert.Equal(jordan.Id, policy!.CustomerId);
        Assert.Equal(people, context.Customers.Count());
        var message = Assert.Single(context.CustomerMessages);
        Assert.Equal(jordan.Id, message.CustomerId);
        Assert.Equal($"/customer/policies/{policy.Id}", CustomerNotifier.Read(message.ContentJson)!.ButtonPath);

        // The same email with another date of birth is someone else: refused, with what to check.
        var (none, clash) = await issuer.IssueAsync(Car("Jordan", "Rivera", new DateOnly(1993, 6, 18), "jordan.r@test.com", AccordVin));
        Assert.Null(none);
        Assert.StartsWith("This email belongs to Jordan Rivera, born Jun 18, 1991.", clash["email"]);
        Assert.Equal("clash", (await issuer.LookupHolderAsync("jordan.r@test.com", new DateOnly(1993, 6, 18))).Status);
    }

    [Fact]
    public async Task Two_policies_for_a_new_person_share_one_record_and_both_move_when_one_is_added()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var issuer = Issuer(context);
        var born = new DateOnly(1998, 7, 12);

        var (first, _) = await issuer.IssueAsync(Car("Akanksh", "Reddy", born, "akanksh@test.com", RavVin));
        var (second, _) = await issuer.IssueAsync(Car("Akanksh", "Reddy", born, "akanksh@test.com", AccordVin));
        Assert.Equal(first!.CustomerId, second!.CustomerId);
        var waiting = context.Customers.Single(c => c.Id == first.CustomerId);
        Assert.True(waiting.AwaitingSignUp);
        var lookup = await issuer.LookupHolderAsync("akanksh@test.com", born);
        Assert.Equal(("existing", false), (lookup.Status, lookup.HasAccount));
        Assert.Equal(new[] { first.PolicyNumber, second.PolicyNumber }, lookup.Policies);

        // Akanksh signs up with another email and adds one policy: both policies and both cars move.
        var account = new Customer { FirstName = "Akanksh", LastName = "Reddy", Email = "akanksh.r@mail.test" };
        context.Customers.Add(account);
        context.SaveChanges();
        var linking = new PolicyAccountService(context, Logger(context), new PolicyIssueTests.FakeDecoder());
        Assert.Null(await linking.LinkPolicyAsync(account.Id, first.PolicyNumber, born));

        Assert.All(context.Policies.Where(p => p.Id == first.Id || p.Id == second.Id), p => Assert.Equal(account.Id, p.CustomerId));
        Assert.All(context.Vehicles.Where(v => v.VIN == RavVin || v.VIN == AccordVin), v => Assert.Equal(account.Id, v.CustomerId));
        Assert.Equal((false, account.Id), (waiting.AwaitingSignUp, waiting.MergedIntoCustomerId));
        Assert.Equal(born, account.DateOfBirth);
    }

    [Fact]
    public async Task A_car_seen_before_is_reused_by_its_vin()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        // The RAV4 was on Priya's policy that ended last month.
        var old = new Policy
        {
            PolicyNumber = "PA-OLD", Customer = seed.CustomerB, State = "NJ", EffectiveDate = Today.AddYears(-1).AddMonths(-1),
            ExpirationDate = Today.AddMonths(-1), Status = PolicyStatus.Expired, IsActive = false,
        };
        var rav = new Vehicle { Customer = seed.CustomerB, VIN = RavVin, LicensePlate = "OLD-1", Year = 2023, Make = "Toyota", Model = "RAV4", VehicleValue = 31000m };
        context.Policies.Add(old);
        context.PolicyVehicles.Add(new PolicyVehicle { Policy = old, Vehicle = rav });
        context.SaveChanges();
        var issuer = Issuer(context);
        Assert.StartsWith("2023 Toyota RAV4, on PA-OLD until", await issuer.KnownVehicleAsync(RavVin));

        var (policy, errors) = await issuer.IssueAsync(Car("Akanksh", "Reddy", new DateOnly(1998, 7, 12), "akanksh@test.com", RavVin));

        Assert.Empty(errors);
        Assert.Equal(rav.Id, Assert.Single(policy!.PolicyVehicles).VehicleId);
        Assert.Single(context.Vehicles.Where(v => v.VIN == RavVin));
        Assert.Equal((policy.CustomerId, "NJ-1", 30000m), (rav.CustomerId, rav.LicensePlate, rav.VehicleValue));
    }

    [Fact]
    public async Task A_customer_adding_a_car_seen_before_reuses_it_but_cannot_put_it_back_on_the_same_policy()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = new Policy
        {
            PolicyNumber = "PA-NOW", Customer = seed.CustomerA, State = "NJ", EffectiveDate = Today.AddMonths(-2),
            ExpirationDate = Today.AddMonths(10), IsActive = true,
        };
        var old = new Policy
        {
            PolicyNumber = "PA-ENDED", Customer = seed.CustomerB, State = "NJ", EffectiveDate = Today.AddYears(-1),
            ExpirationDate = Today.AddDays(-10), Status = PolicyStatus.Expired, IsActive = false,
        };
        var rav = new Vehicle { Customer = seed.CustomerB, VIN = RavVin, LicensePlate = "OLD-1", Year = 2023, Make = "Toyota", Model = "RAV4", VehicleValue = 31000m };
        context.Policies.AddRange(policy, old);
        context.PolicyVehicles.Add(new PolicyVehicle { Policy = old, Vehicle = rav });
        context.SaveChanges();
        var service = new PolicyAccountService(context, Logger(context), new PolicyIssueTests.FakeDecoder());

        var (request, error) = await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, RavVin, "nj-rv2309", Today, 34000m));

        Assert.Null(error);
        Assert.Equal(VehicleRequestStatus.Applied, request!.Status);   // the old policy has ended: no review needed
        Assert.Single(context.Vehicles.Where(v => v.VIN == RavVin));
        Assert.Equal((seed.CustomerA.Id, "NJ-RV2309"), (rav.CustomerId, rav.LicensePlate));

        // Taken off this policy, it can't be added back to it.
        context.PolicyVehicles.Single(pv => pv.PolicyId == policy.Id).CoveredUntil = Today.AddDays(-1);
        context.SaveChanges();
        var (_, again) = await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(policy.Id, RavVin, "NJ-RV2309", Today, 34000m));
        Assert.StartsWith("This car was on this policy until", again);
    }

    [Fact]
    public async Task A_home_already_on_an_active_policy_cannot_be_insured_again()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var issuer = Issuer(context);

        var (first, errors) = await issuer.IssueAsync(Home("Alicia", "alicia@test.com", "17 Willow Court"));
        Assert.Empty(errors);
        Assert.Equal("NJ", first!.State);

        var (second, refused) = await issuer.IssueAsync(Home("Maria", "maria@test.com", "17 willow ct."));
        Assert.Null(second);
        Assert.StartsWith($"This home is already insured on {first.PolicyNumber} (Alicia Moreno", refused["homeStreet"]);

        Assert.Empty((await issuer.IssueAsync(Home("Maria", "maria@test.com", "19 Willow Court"))).Errors);
    }
}
