using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Activity rows are written by the same SaveChangesAsync as the change they describe,
// carry the authenticated actor, and are readable only by the assigned adjuster/admin.
public class ClaimActivityTests
{
    private static Claim SeedClaim(Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-ACT",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    [Fact]
    public async Task WorkflowActions_WriteActivityRows_WithActorAndStateChange()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.New);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        await controller.StartReview(claim.Id);
        await controller.RequestMoreInfo(claim.Id, new RequestMoreInfoRequest("Please send a repair estimate.", null));
        await controller.ResumeReview(claim.Id);
        // Stands in for the customer's upload resolving the request — decisions are blocked while it's open.
        context.InformationRequests.Single(r => r.ClaimId == claim.Id).Status = InformationRequestStatus.Resolved;
        await context.SaveChangesAsync();
        await controller.Deny(claim.Id, new DenyClaimRequest("Not covered.", "Coverage excluded."));

        var rows = context.ActivityLogs.Where(a => a.ClaimId == claim.Id).OrderBy(a => a.Id).ToList();
        Assert.Collection(rows,
            r => { Assert.Equal(ActivityAction.ClaimStatusChanged, r.Action); Assert.Equal("New", r.PreviousState); Assert.Equal("UnderReview", r.NewState); },
            r => { Assert.Equal(ActivityAction.InformationRequested, r.Action); Assert.Equal("MoreInfoRequired", r.NewState); },
            r => { Assert.Equal(ActivityAction.ClaimStatusChanged, r.Action); Assert.Equal("MoreInfoRequired", r.PreviousState); },
            r => { Assert.Equal(ActivityAction.ClaimDecisionMade, r.Action); Assert.Equal("Denied", r.NewState); Assert.Equal("Denied", r.Reason); });

        Assert.All(rows, r =>
        {
            Assert.Equal("Adjuster", r.ActorRole);
            Assert.Equal("Ada Adjuster", r.ActorDisplayName);
        });
    }

    [Fact]
    public async Task RejectedAction_WritesNoActivityRow()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.New);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        // Invalid transition (New -> Approved) is rejected, so nothing is logged.
        Assert.IsType<BadRequestObjectResult>(await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Internal.")));
        Assert.Empty(context.ActivityLogs);
    }

    [Fact]
    public async Task CreateClaim_LogsSubmittedAndAssigned()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(new CreateClaimRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", 2000m,
            PoliceReportStatus.Available, OwnVehicleDamaged: true));

        var created = TestResults.CreatedClaim(context, result);
        // Both rows are saved in one batch, so insert (Id) order isn't guaranteed — compare as a set.
        var actions = context.ActivityLogs.Where(a => a.ClaimId == created.Id).Select(a => a.Action).ToHashSet();
        Assert.Equal(new HashSet<ActivityAction> { ActivityAction.ClaimSubmitted, ActivityAction.ClaimAssigned }, actions);
    }

    [Fact]
    public async Task GetClaimActivity_IsScopedToAssignedAdjusterAndAdmin()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.New);
        await TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).StartReview(claim.Id);

        var ok = Assert.IsType<OkObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).GetClaimActivity(claim.Id));
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<ActivityLog>>(ok.Value));

        Assert.IsType<OkObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Admin")).GetClaimActivity(claim.Id));

        var otherAdjuster = await TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster")).GetClaimActivity(claim.Id);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(otherAdjuster).StatusCode);

        var customer = await TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetClaimActivity(claim.Id);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(customer).StatusCode);

        Assert.IsType<NotFoundResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).GetClaimActivity(9999));
    }
}
