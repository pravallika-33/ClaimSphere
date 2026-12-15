using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Settlement record and closure (03 Remaining Work §4): Approved -> settlement Pending ->
// Settled (amount <= approved; lower needs an internal note) -> Closed, and Denied -> Closed.
public class ClaimSettlementTests
{
    private static ClaimsController AdjusterController(Data.ApplicationDbContext context, TestSeed seed) =>
        TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    private static async Task<Claim> SeedClaimAsync(Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status,
        decimal? payable = 850m)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-SET",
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
            EstimatedLossAmount = 1850m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
            DecisionType = status == ClaimStatus.Denied ? null : DecisionType.Full,
            PayableAmount = status == ClaimStatus.Denied ? null : payable,
            DecisionReason = status == ClaimStatus.Denied ? "Not a covered peril." : "Approved.",
        };
        context.Claims.Add(claim);
        await context.SaveChangesAsync();
        return claim;
    }

    private static async Task<Claim> StartedClaimAsync(Data.ApplicationDbContext context, TestSeed seed, ClaimsController controller)
    {
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.Approved);
        Assert.IsType<OkObjectResult>(await controller.StartSettlement(claim.Id));
        return claim;
    }

    private static string Error(IActionResult result) => Assert.IsType<BadRequestObjectResult>(result).Value!.ToString()!;

    [Fact]
    public async Task StartSettlement_CreatesPendingRecordWithApprovedAmount()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);

        var settlement = await context.ClaimSettlements.SingleAsync();
        Assert.Equal(claim.Id, settlement.ClaimId);
        Assert.Equal(850m, settlement.ApprovedAmount);
        Assert.Equal(DecisionType.Full, settlement.DecisionType);
        Assert.Equal(SettlementStatus.Pending, settlement.Status);
        Assert.Equal(seed.Adjuster.Id, settlement.StartedByEmployeeId);
        Assert.Equal(ClaimStatus.SettlementInProgress, (await context.Claims.FindAsync(claim.Id))!.Status);
        Assert.Contains(await context.ActivityLogs.ToListAsync(), a => a.Action == ActivityAction.SettlementStarted);
    }

    [Fact]
    public async Task StartSettlement_WithoutApprovedAmount_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.Approved, payable: null);

        Assert.Contains("no approved amount", Error(await controller.StartSettlement(claim.Id)));
        Assert.Empty(context.ClaimSettlements);
        Assert.Equal(ClaimStatus.Approved, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task RecordSettlement_MoreThanApproved_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);

        var result = await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(900m, SettlementMethod.Check, null, "Customer asked for more."));

        Assert.Contains("can't be more than the approved amount", Error(result));
        Assert.Equal(SettlementStatus.Pending, (await context.ClaimSettlements.SingleAsync()).Status);
    }

    [Fact]
    public async Task RecordSettlement_LowerThanApproved_NeedsAnInternalNote()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);

        Assert.Contains("internal note", Error(await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(800m, SettlementMethod.Check, null, "  "))));

        Assert.IsType<OkObjectResult>(await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(800m, SettlementMethod.Check, " CHK-77 ", "Customer accepted $800 after a shop discount.")));

        var settlement = await context.ClaimSettlements.SingleAsync();
        Assert.Equal(SettlementStatus.Settled, settlement.Status);
        Assert.Equal(800m, settlement.SettlementAmount);
        Assert.Equal(SettlementMethod.Check, settlement.Method);
        Assert.Equal("CHK-77", settlement.Reference);
        Assert.Equal(seed.Adjuster.Id, settlement.RecordedByEmployeeId);
        Assert.NotNull(settlement.RecordedAt);

        // The audit row records the amounts but not the internal note.
        var audit = await context.ActivityLogs.SingleAsync(a => a.Action == ActivityAction.SettlementCompleted);
        Assert.Contains("800.00 of 850.00", audit.Reason);
        Assert.DoesNotContain("discount", audit.Reason);
    }

    [Fact]
    public async Task RecordSettlement_FullAmount_NeedsNoNote_AndCannotBeRecordedTwice()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);
        var request = new RecordSettlementRequest(850m, SettlementMethod.BankTransfer, null, null);

        Assert.IsType<OkObjectResult>(await controller.RecordSettlement(claim.Id, request));
        Assert.Contains("already been recorded", Error(await controller.RecordSettlement(claim.Id, request)));
    }

    [Fact]
    public async Task RecordSettlement_ZeroAmount_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);

        Assert.Contains("more than $0", Error(await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(0m, SettlementMethod.Check, null, "Nothing paid."))));
    }

    [Fact]
    public async Task Close_BeforeSettlementIsRecorded_IsRejected_ThenAllowed()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, controller);

        Assert.Contains("Record the settlement", Error(await controller.CloseClaim(claim.Id)));

        await controller.RecordSettlement(claim.Id, new RecordSettlementRequest(850m, SettlementMethod.BankTransfer, "PAY-1", null));
        Assert.IsType<OkObjectResult>(await controller.CloseClaim(claim.Id));

        var closed = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Closed, closed!.Status);
        Assert.NotNull(closed.ClosedAt);
    }

    [Fact]
    public async Task DeniedClaim_CanBeClosed_KeepingItsDenialReason()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.Denied);

        Assert.IsType<OkObjectResult>(await controller.CloseClaim(claim.Id));

        var closed = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Closed, closed!.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal("Not a covered peril.", closed.DecisionReason);
        Assert.Null(closed.DecisionType);
        var audit = await context.ActivityLogs.SingleAsync(a => a.Action == ActivityAction.ClaimClosed);
        Assert.Equal("Denied", audit.PreviousState);
        Assert.Empty(context.ClaimSettlements);
    }

    [Theory]
    [InlineData(ClaimStatus.UnderReview)]
    [InlineData(ClaimStatus.Approved)]
    [InlineData(ClaimStatus.Closed)]
    public async Task Close_FromOtherStatuses_IsRejected(ClaimStatus status)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = AdjusterController(context, seed);
        var claim = await SeedClaimAsync(context, seed, status);

        Assert.Contains("Cannot close claim", Error(await controller.CloseClaim(claim.Id)));
        Assert.Equal(status, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task GetSettlement_CustomerSeesAmountDateAndReference_NotTheInternalNote()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var adjuster = AdjusterController(context, seed);
        var claim = await StartedClaimAsync(context, seed, adjuster);
        await adjuster.RecordSettlement(claim.Id,
            new RecordSettlementRequest(800m, SettlementMethod.Check, "CHK-77", "Shop discount applied."));

        var owner = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        var customerView = Assert.IsType<CustomerSettlementDto>(Assert.IsType<OkObjectResult>(await owner.GetSettlement(claim.Id)).Value);
        Assert.Equal(800m, customerView.SettlementAmount);
        Assert.Equal("CHK-77", customerView.Reference);
        Assert.NotNull(customerView.SettledAt);

        var adjusterView = Assert.IsType<SettlementDto>(Assert.IsType<OkObjectResult>(await adjuster.GetSettlement(claim.Id)).Value);
        Assert.Equal("Shop discount applied.", adjusterView.InternalNote);
        Assert.Equal(850m, adjusterView.ApprovedAmount);
        Assert.Equal("Ada Adjuster", adjusterView.RecordedByName);

        var otherCustomer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerB.Id));
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await otherCustomer.GetSettlement(claim.Id)).StatusCode);
    }

    [Fact]
    public async Task GetSettlement_WhilePending_ShowsTheCustomerNoAmountYet()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = await StartedClaimAsync(context, seed, AdjusterController(context, seed));

        var owner = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        var view = Assert.IsType<CustomerSettlementDto>(Assert.IsType<OkObjectResult>(await owner.GetSettlement(claim.Id)).Value);
        Assert.Equal(SettlementStatus.Pending, view.Status);
        Assert.Null(view.SettlementAmount);
    }
}
