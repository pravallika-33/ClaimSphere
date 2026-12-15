using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 6a: every policy has a state, a status (Active, Cancelled, Expired, Not renewed) and terms marked
// New or Renewal. A cancelled policy covers nothing from its cancellation date on, and a policy that ended
// more than a year ago takes no new claims.
public class PolicyBasicsTests
{
    private static readonly DateOnly Today = BusinessClock.Today;

    private static Policy AddPolicy(Data.ApplicationDbContext context, TestSeed seed, DateOnly start, DateOnly end, string number)
    {
        var policy = new Policy
        {
            PolicyNumber = number, Customer = seed.CustomerA, EffectiveDate = start, ExpirationDate = end,
            CoverageLimit = 20000m, Deductible = 500m, IsActive = true, State = "NJ",
            Terms = { new PolicyTerm { TermNumber = 1, EffectiveDate = start, ExpirationDate = end } },
        };
        context.Policies.Add(policy);
        context.PolicyVehicles.Add(new PolicyVehicle { Policy = policy, Vehicle = seed.VehicleA });
        context.SaveChanges();
        return policy;
    }

    private static CreateClaimRequest Request(int policyId, DateOnly incidentDate) => new(
        PolicyId: policyId,
        IncidentType: IncidentType.CollisionWithVehicleOrObject,
        IncidentTypeLabel: "Collision",
        IncidentDescription: "Test incident.",
        IncidentDate: incidentDate,
        IncidentTime: new TimeOnly(10, 0),
        IncidentLocation: "123 Test St",
        EstimatedLossAmount: 2000m,
        PoliceReportStatus: PoliceReportStatus.Available,
        OwnVehicleDamaged: true);

    private static string Error(IActionResult result) => Assert.IsType<BadRequestObjectResult>(result).Value!.ToString()!;

    [Fact]
    public async Task An_issued_policy_records_its_state_is_active_and_its_first_term_is_new()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }),
            new TestNumberGenerator(), new PolicyIssueTests.FakeDecoder());
        var input = new IssuePolicyInput("Akanksh", "Rao", new DateOnly(1995, 5, 5), Gender.Male, Today, Today.AddMonths(6).AddDays(-1),
            new List<IssueCoverageInput> { new(CoverageType.Collision, true, 500m, 50000m) },
            new List<IssueCarInput> { new("2T3RWRFV3PW000321", "NJ-1", 34000m) }, "akanksh@test.com", Premium: 640m, State: "ny");

        var (_, missing) = await service.IssueAsync(input with { State = null });
        Assert.Equal("Choose the state the policy is written in.", missing["state"]);
        var (_, unknown) = await service.IssueAsync(input with { State = "ZZ" });
        Assert.True(unknown.ContainsKey("state"));

        var (policy, errors) = await service.IssueAsync(input);
        Assert.Empty(errors);
        Assert.Equal(("NY", PolicyStatus.Active, true), (policy!.State, policy.Status, policy.IsActive));
        Assert.Equal(TermType.New, Assert.Single(policy.Terms).TermType);
        var row = Assert.Single((await service.ListAsync()).Items, r => r.PolicyNumber == policy.PolicyNumber);
        Assert.Equal(("NY", PolicyStatus.Active), (row.State, row.Status));
    }

    [Fact]
    public async Task A_cancelled_policy_covers_only_what_happened_before_its_cancellation_date()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = AddPolicy(context, seed, Today.AddDays(-100), Today.AddDays(265), "PA-CANCEL");
        PolicyStatusRules.Cancel(policy, Today.AddDays(-10), PolicyEndReason.CustomerRequest);
        context.SaveChanges();
        Assert.False(policy.IsActive);

        var eligibility = new ClaimEligibilityService(context);
        Assert.True((await eligibility.CheckIncidentDateAsync(policy.Id, Today.AddDays(-11))).Eligible);
        var onTheDay = await eligibility.CheckIncidentDateAsync(policy.Id, Today.AddDays(-10));
        Assert.False(onTheDay.Eligible);
        Assert.Contains("was cancelled on", onTheDay.Message);

        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Contains("was cancelled on", Error(await controller.CreateClaim(Request(policy.Id, Today.AddDays(-5)))));
        Assert.IsNotType<BadRequestObjectResult>(await controller.CreateClaim(Request(policy.Id, Today.AddDays(-20))));
        Assert.Single(await context.Claims.ToListAsync());

        // The customer still sees it in "Report a claim".
        var mine = new PoliciesController(context)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) } },
        };
        var list = Assert.IsAssignableFrom<IEnumerable<Policy>>(Assert.IsType<OkObjectResult>(await mine.GetPolicies()).Value);
        Assert.True(list.Single(p => p.Id == policy.Id).CanReportClaims);
    }

    [Fact]
    public async Task A_policy_that_ended_over_a_year_ago_takes_no_new_claims()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var old = AddPolicy(context, seed, Today.AddDays(-765), Today.AddDays(-400), "PA-OLD");
        var recent = AddPolicy(context, seed, Today.AddDays(-425), Today.AddDays(-60), "PA-RECENT");
        await PolicyStatusRules.ExpireEndedAsync(context, Today);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        Assert.Contains("Claims can be reported up to 12 months", Error(await controller.CreateClaim(Request(old.Id, Today.AddDays(-500)))));
        Assert.False((await new ClaimEligibilityService(context).CheckPolicySelectionAsync(seed.CustomerA.Id, old.Id)).Eligible);
        Assert.IsNotType<BadRequestObjectResult>(await controller.CreateClaim(Request(recent.Id, Today.AddDays(-100))));
    }

    [Fact]
    public async Task Ended_policies_are_marked_expired_and_the_rest_are_left_alone()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var ended = AddPolicy(context, seed, Today.AddYears(-1), Today.AddDays(-1), "PA-ENDED");
        var current = AddPolicy(context, seed, Today.AddDays(-30), Today, "PA-CURRENT");
        var cancelled = AddPolicy(context, seed, Today.AddYears(-1), Today.AddDays(-5), "PA-CANCELLED");
        PolicyStatusRules.Cancel(cancelled, Today.AddDays(-40), PolicyEndReason.NonPayment);
        context.SaveChanges();

        Assert.Equal(1, await PolicyStatusRules.ExpireEndedAsync(context, Today));
        Assert.Equal((PolicyStatus.Expired, false), (ended.Status, ended.IsActive));
        Assert.Equal((PolicyStatus.Active, true), (current.Status, current.IsActive));   // its last day is today
        Assert.Equal(PolicyStatus.Cancelled, cancelled.Status);
        Assert.Equal(0, await PolicyStatusRules.ExpireEndedAsync(context, Today));
    }

    [Fact]
    public async Task The_admin_policy_page_shows_the_status_state_and_new_or_renewal_terms()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = AddPolicy(context, seed, Today.AddYears(-1), Today.AddYears(1), "PA-RENEWED");
        var first = policy.Terms.Single();
        first.ExpirationDate = Today.AddDays(-1);
        policy.Terms.Add(new PolicyTerm { TermNumber = 2, TermType = TermType.Renewal, EffectiveDate = Today, ExpirationDate = Today.AddYears(1) });
        PolicyStatusRules.Cancel(policy, Today.AddDays(10), PolicyEndReason.InsurerDecision);
        context.SaveChanges();

        var page = await new ClaimRecordService(context).GetPolicyAsync(policy.Id);

        Assert.Equal(("NJ", PolicyStatus.Cancelled, Today.AddDays(10), PolicyEndReason.InsurerDecision, false),
            (page!.State, page.Status, page.CancelledOn, page.EndReason, page.IsActive));
        Assert.Equal(new[] { (2, TermType.Renewal), (1, TermType.New) }, page.Terms.Select(t => (t.TermNumber, t.TermType)));
    }
}
