using System.Security.Claims;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// Withdrawing an information request (03 Remaining Work §3).
public class InformationRequestWithdrawTests
{
    private static InformationRequestsController BuildController(Data.ApplicationDbContext context, ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        return new InformationRequestsController(context, activityLogger)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static InformationRequestsController AdjusterController(Data.ApplicationDbContext context, TestSeed seed) =>
        BuildController(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    private static async Task<(Claim Claim, List<InformationRequest> Requests)> SeedWaitingClaimAsync(
        Data.ApplicationDbContext context, TestSeed seed, int openRequests = 1)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-IR",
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
            Status = ClaimStatus.MoreInfoRequired,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        var requests = Enumerable.Range(1, openRequests).Select(i => new InformationRequest
        {
            Claim = claim,
            RequestedByEmployee = seed.Adjuster,
            Message = $"Please send document {i}.",
            Status = InformationRequestStatus.Open,
        }).ToList();
        context.InformationRequests.AddRange(requests);
        await context.SaveChangesAsync();
        return (claim, requests);
    }

    private static string Error(IActionResult result) => Assert.IsType<BadRequestObjectResult>(result).Value!.ToString()!;

    [Fact]
    public async Task WithdrawingTheLastOpenRequest_ReturnsTheClaimToUnderReview()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, requests) = await SeedWaitingClaimAsync(context, seed);

        Assert.IsType<OkObjectResult>(await AdjusterController(context, seed).Withdraw(requests[0].Id,
            new WithdrawInformationRequestRequest(" Asked for the wrong document. ")));

        var request = await context.InformationRequests.SingleAsync();
        Assert.Equal(InformationRequestStatus.Withdrawn, request.Status);
        Assert.Equal("Asked for the wrong document.", request.WithdrawalReason);
        Assert.Equal(seed.Adjuster.Id, request.WithdrawnByEmployeeId);
        Assert.NotNull(request.WithdrawnAt);
        Assert.Null(request.ResolvedAt);

        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);
        var actions = await context.ActivityLogs.Select(a => a.Action).ToListAsync();
        Assert.Contains(ActivityAction.InformationRequestWithdrawn, actions);
        Assert.Contains(ActivityAction.ClaimStatusChanged, actions);
    }

    [Fact]
    public async Task WithdrawingOneOfTwoOpenRequests_KeepsTheClaimWaiting()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, requests) = await SeedWaitingClaimAsync(context, seed, openRequests: 2);

        Assert.IsType<OkObjectResult>(await AdjusterController(context, seed).Withdraw(requests[0].Id,
            new WithdrawInformationRequestRequest("Already have it.")));

        Assert.Equal(ClaimStatus.MoreInfoRequired, (await context.Claims.FindAsync(claim.Id))!.Status);
        Assert.Equal(InformationRequestStatus.Open, (await context.InformationRequests.FindAsync(requests[1].Id))!.Status);
    }

    [Fact]
    public async Task Withdraw_RequiresAReason()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, requests) = await SeedWaitingClaimAsync(context, seed);

        Assert.Contains("reason is required", Error(await AdjusterController(context, seed).Withdraw(requests[0].Id,
            new WithdrawInformationRequestRequest("   "))));
        Assert.Equal(InformationRequestStatus.Open, (await context.InformationRequests.SingleAsync()).Status);
        Assert.Equal(ClaimStatus.MoreInfoRequired, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Theory]
    [InlineData(InformationRequestStatus.Resolved)]
    [InlineData(InformationRequestStatus.Withdrawn)]
    public async Task Withdraw_OnlyWorksOnAnOpenRequest(InformationRequestStatus status)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (_, requests) = await SeedWaitingClaimAsync(context, seed);
        requests[0].Status = status;
        await context.SaveChangesAsync();

        Assert.Contains("Only an open request", Error(await AdjusterController(context, seed).Withdraw(requests[0].Id,
            new WithdrawInformationRequestRequest("No longer needed."))));
    }

    [Fact]
    public async Task Withdraw_ByAnAdjusterNotAssignedToTheClaim_IsForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (_, requests) = await SeedWaitingClaimAsync(context, seed);
        var other = new Employee
        {
            FirstName = "Otto",
            LastName = "Other",
            Email = "otto@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Junior,
            Department = seed.Department,
            DailyCapacity = 5,
            IsActive = true,
        };
        context.Employees.Add(other);
        await context.SaveChangesAsync();

        var result = await BuildController(context, TestPrincipal.ForEmployee(other.Id, "Adjuster")).Withdraw(requests[0].Id,
            new WithdrawInformationRequestRequest("No longer needed."));

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Equal(InformationRequestStatus.Open, (await context.InformationRequests.SingleAsync()).Status);
    }

    [Fact]
    public async Task CustomerSeesTheRequestIsWithdrawn_ButNotTheReasonOrWhoWithdrewIt()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (_, requests) = await SeedWaitingClaimAsync(context, seed);
        await AdjusterController(context, seed).Withdraw(requests[0].Id, new WithdrawInformationRequestRequest("Created by mistake."));

        var customerView = Assert.IsType<List<InformationRequest>>(Assert.IsType<OkObjectResult>(
            await BuildController(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetInformationRequests()).Value);
        var seen = Assert.Single(customerView);
        Assert.Equal(InformationRequestStatus.Withdrawn, seen.Status);
        Assert.Null(seen.WithdrawalReason);
        Assert.Null(seen.WithdrawnByEmployeeId);

        var adjusterView = Assert.IsType<List<InformationRequest>>(Assert.IsType<OkObjectResult>(
            await AdjusterController(context, seed).GetInformationRequests()).Value);
        Assert.Equal("Created by mistake.", Assert.Single(adjusterView).WithdrawalReason);
    }

    [Fact]
    public async Task AWithdrawnRequest_NoLongerBlocksVerification()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, requests) = await SeedWaitingClaimAsync(context, seed);
        var claims = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        var before = Assert.IsType<ClaimVerificationResult>(Assert.IsType<OkObjectResult>(await claims.GetVerification(claim.Id)).Value);
        Assert.Equal(1, before.OpenInformationRequestCount);

        await AdjusterController(context, seed).Withdraw(requests[0].Id, new WithdrawInformationRequestRequest("Not needed."));

        var after = Assert.IsType<ClaimVerificationResult>(Assert.IsType<OkObjectResult>(await claims.GetVerification(claim.Id)).Value);
        Assert.Equal(0, after.OpenInformationRequestCount);
    }
}
