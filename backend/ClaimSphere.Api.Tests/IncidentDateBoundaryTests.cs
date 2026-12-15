using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Incident date vs. policy period (03 Remaining Work §5): the first and last day of the
// period are covered, the day before and the day after are not, and a future date is never
// accepted — checked both by the wizard's live check and again on submission.
public class IncidentDateBoundaryTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // A period that has already ended, so both of its edges are in the past.
    private static readonly DateOnly PastStart = Today.AddDays(-400);
    private static readonly DateOnly PastEnd = Today.AddDays(-35);

    private static Policy AddPastPolicy(Data.ApplicationDbContext context, TestSeed seed)
    {
        var policy = new Policy
        {
            PolicyNumber = "POL-TEST-PAST",
            Customer = seed.CustomerA,
            EffectiveDate = PastStart,
            ExpirationDate = PastEnd,
            CoverageLimit = 20000m,
            Deductible = 500m,
            IsActive = true,
            Terms = { new PolicyTerm { TermNumber = 1, EffectiveDate = PastStart, ExpirationDate = PastEnd } },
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

    public static TheoryData<int, bool> PeriodEdges => new()
    {
        { -1, false }, // the day before the period starts
        { 0, true },   // the first day
        { 1, true },   // the last day (offset from the end)
        { 2, false },  // the day after it ends
    };

    // Offsets: -1/0 are relative to the start, 1/2 map to the end and the day after.
    private static DateOnly EdgeDate(int edge) => edge switch
    {
        -1 => PastStart.AddDays(-1),
        0 => PastStart,
        1 => PastEnd,
        _ => PastEnd.AddDays(1),
    };

    [Theory]
    [MemberData(nameof(PeriodEdges))]
    public async Task LiveCheck_AcceptsOnlyDatesInsideThePeriod(int edge, bool eligible)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = AddPastPolicy(context, seed);

        var result = await new ClaimEligibilityService(context).CheckIncidentDateAsync(policy.Id, EdgeDate(edge));

        Assert.Equal(eligible, result.Eligible);
    }

    [Theory]
    [MemberData(nameof(PeriodEdges))]
    public async Task Submission_AcceptsOnlyDatesInsideThePeriod(int edge, bool accepted)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = AddPastPolicy(context, seed);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(Request(policy.Id, EdgeDate(edge)));

        if (accepted)
        {
            Assert.IsNotType<BadRequestObjectResult>(result);
            Assert.Single(await context.Claims.ToListAsync());
        }
        else
        {
            Assert.Contains("outside policy", Assert.IsType<BadRequestObjectResult>(result).Value!.ToString());
            Assert.Empty(await context.Claims.ToListAsync());
        }
    }

    [Fact]
    public async Task FutureIncidentDate_IsRejected_ByTheLiveCheckAndOnSubmission()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        // A current policy that runs well past tomorrow, so only the "future" rule applies.
        seed.PolicyA.EffectiveDate = Today.AddDays(-30);
        seed.PolicyA.ExpirationDate = Today.AddDays(300);
        await context.SaveChangesAsync();
        var tomorrow = Today.AddDays(1);

        var check = await new ClaimEligibilityService(context).CheckIncidentDateAsync(seed.PolicyA.Id, tomorrow);
        Assert.False(check.Eligible);

        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        var result = await controller.CreateClaim(Request(seed.PolicyA.Id, tomorrow));
        Assert.Contains("future", Assert.IsType<BadRequestObjectResult>(result).Value!.ToString());
        Assert.Empty(await context.Claims.ToListAsync());

        Assert.IsNotType<BadRequestObjectResult>(await controller.CreateClaim(Request(seed.PolicyA.Id, Today)));
    }
}
