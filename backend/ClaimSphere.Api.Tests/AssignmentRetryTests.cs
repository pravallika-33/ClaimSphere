using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Claims that arrive while every eligible adjuster is full are retried automatically
// (03 Remaining Work #5), with the same rules as first assignment.
public class AssignmentRetryTests
{
    private static Claim NewClaim(TestSeed seed, string number, ClaimStatus status, ClaimSeverity severity, Employee? assigned,
        DateTime createdAt) => new()
    {
        Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
        ClaimNumber = number,
        Policy = seed.PolicyA,
        Customer = seed.CustomerA,
        Department = seed.Department,
        AssignedEmployee = assigned,
        IncidentType = IncidentType.CollisionWithVehicleOrObject,
        IncidentTypeLabel = "Collision",
        IncidentDescription = "Test",
        IncidentDate = new DateOnly(2026, 9, 1),
        IncidentTime = new TimeOnly(9, 0),
        IncidentLocation = "123 Test St",
        EstimatedLossAmount = 2000m,
        PoliceReportStatus = PoliceReportStatus.Available,
        Status = status,
        Severity = severity,
        CreatedAt = createdAt,
    };

    private static IActivityLogger Logger(Data.ApplicationDbContext context) =>
        new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    // Ada (Senior, capacity 1 here) is already busy with one open claim.
    private static Claim FillAdjuster(Data.ApplicationDbContext context, TestSeed seed)
    {
        seed.Adjuster.DailyCapacity = 1;
        var busy = NewClaim(seed, "CLM-BUSY", ClaimStatus.UnderReview, ClaimSeverity.Low, seed.Adjuster, new DateTime(2026, 9, 2));
        context.Claims.Add(busy);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = busy, PolicyCoverage = seed.PolicyACollision });
        context.SaveChanges();
        return busy;
    }

    [Fact]
    public async Task WaitingClaim_StaysUnassigned_WhileEveryoneIsFull()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        FillAdjuster(context, seed);
        var waiting = NewClaim(seed, "CLM-WAIT", ClaimStatus.New, ClaimSeverity.Low, null, new DateTime(2026, 9, 3));
        context.Claims.Add(waiting);
        context.SaveChanges();

        Assert.Equal(0, await new AssignmentService(context).RetryUnassignedAsync(Logger(context)));
        Assert.Null((await context.Claims.FindAsync(waiting.Id))!.AssignedEmployeeId);
    }

    [Fact]
    public async Task DecidingAClaim_FreesCapacity_AndTheWaitingClaimIsAssigned()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var busy = FillAdjuster(context, seed);
        var waiting = NewClaim(seed, "CLM-WAIT", ClaimStatus.New, ClaimSeverity.Low, null, new DateTime(2026, 9, 3));
        context.Claims.Add(waiting);
        context.SaveChanges();

        var adjuster = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));
        Assert.IsType<OkObjectResult>(await adjuster.Deny(busy.Id, new DenyClaimRequest("Not covered.", "Internal.")));

        Assert.Equal(seed.Adjuster.Id, (await context.Claims.FindAsync(waiting.Id))!.AssignedEmployeeId);
        var log = await context.ActivityLogs.SingleAsync(a => a.ClaimId == waiting.Id && a.Action == ActivityAction.ClaimAssigned);
        Assert.Equal("Assigned on retry", log.Reason);
    }

    [Fact]
    public async Task Retry_AssignsOldestFirst_UpToCapacity()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.Adjuster.DailyCapacity = 1;
        var newer = NewClaim(seed, "CLM-NEWER", ClaimStatus.New, ClaimSeverity.Low, null, new DateTime(2026, 9, 10));
        var older = NewClaim(seed, "CLM-OLDER", ClaimStatus.New, ClaimSeverity.Low, null, new DateTime(2026, 9, 5));
        context.Claims.AddRange(newer, older);
        context.SaveChanges();

        Assert.Equal(1, await new AssignmentService(context).RetryUnassignedAsync(Logger(context)));
        Assert.Equal(seed.Adjuster.Id, (await context.Claims.FindAsync(older.Id))!.AssignedEmployeeId);
        Assert.Null((await context.Claims.FindAsync(newer.Id))!.AssignedEmployeeId);
    }

    [Fact]
    public async Task HighSeverity_WaitsForASenior()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.Adjuster.AdjusterLevel = AdjusterLevel.Junior;
        var high = NewClaim(seed, "CLM-HIGH", ClaimStatus.New, ClaimSeverity.High, null, new DateTime(2026, 9, 5));
        context.Claims.Add(high);
        context.SaveChanges();

        Assert.Equal(0, await new AssignmentService(context).RetryUnassignedAsync(Logger(context)));
        Assert.Null((await context.Claims.FindAsync(high.Id))!.AssignedEmployeeId);
    }

    [Theory]
    [InlineData(ClaimStatus.WaitingForDocuments)]
    [InlineData(ClaimStatus.Approved)]
    [InlineData(ClaimStatus.Denied)]
    [InlineData(ClaimStatus.Closed)]
    public async Task Retry_LeavesClaimsThatArentOpenForReview(ClaimStatus status)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = NewClaim(seed, "CLM-SKIP", status, ClaimSeverity.Low, null, new DateTime(2026, 9, 5));
        context.Claims.Add(claim);
        context.SaveChanges();

        Assert.Equal(0, await new AssignmentService(context).RetryUnassignedAsync(Logger(context)));
        Assert.Null((await context.Claims.FindAsync(claim.Id))!.AssignedEmployeeId);
    }
}
