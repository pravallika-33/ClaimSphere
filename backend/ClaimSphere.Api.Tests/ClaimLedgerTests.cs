using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 3: the claim's money record. Reserves are set at fixed moments (filed, estimate in,
// evaluation finalized, denied, settled, closed) and the position can be worked out for any date.
public class ClaimLedgerTests
{
    private static Claim SeedClaim(Data.ApplicationDbContext context, TestSeed seed)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CL-LEDGER", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
            IncidentDescription = "Test", IncidentDate = new DateOnly(2026, 9, 1), IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St", EstimatedLossAmount = 1500m, PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview, Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });   // $500 deductible
        context.SaveChanges();
        return claim;
    }

    private static List<ClaimTransaction> Rows(Data.ApplicationDbContext context, Claim claim) =>
        context.ClaimTransactions.Where(t => t.ClaimId == claim.Id).OrderBy(t => t.Id).ToList();

    private static ClaimsController Adjuster(Data.ApplicationDbContext context, TestSeed seed) =>
        TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    [Fact]
    public async Task The_position_can_be_worked_out_for_any_date()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var (d1, d2, d3, d4) = (new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 10), new DateOnly(2026, 9, 20), new DateOnly(2026, 9, 25));

        await ClaimLedger.SetReserveToAsync(context, claim, 1850m, d1, null, "Filed");
        await ClaimLedger.SetReserveToAsync(context, claim, 1350m, d2, seed.Adjuster.Id, "Evaluated");
        await ClaimLedger.SetReserveToAsync(context, claim, 1350m, d2, null, "Same again: nothing added");
        await ClaimLedger.AddPaymentAsync(context, claim, 1300m, d3, seed.Adjuster.Id, "Paid");
        await ClaimLedger.ReleaseReserveAsync(context, claim, d4, null, "Closed");
        await context.SaveChangesAsync();

        var rows = Rows(context, claim);
        Assert.Equal(new[] { TransactionType.ReserveSet, TransactionType.ReserveChange, TransactionType.Payment, TransactionType.ReserveChange },
            rows.Select(r => r.TransactionType));
        Assert.Equal(new[] { 1850m, -500m, 1300m, -50m }, rows.Select(r => r.Amount));
        Assert.All(rows, r => Assert.Equal(ReserveBucket.Loss, r.ReserveBucket));
        Assert.Equal(new LedgerTotals(1850m, 0m, 1850m), ClaimLedger.Totals(rows, d1));
        Assert.Equal(new LedgerTotals(1350m, 0m, 1350m), ClaimLedger.Totals(rows, d2));
        Assert.Equal(new LedgerTotals(50m, 1300m, 1350m), ClaimLedger.Totals(rows, d3));
        Assert.Equal(new LedgerTotals(0m, 1300m, 1300m), ClaimLedger.Totals(rows, d4));
    }

    [Fact]
    public async Task Filing_with_a_known_cost_sets_the_first_reserve_and_keeps_the_reported_cost()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(new CreateClaimRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.", new DateOnly(2026, 9, 1),
            new TimeOnly(10, 0), "123 Test St", 1850m, PoliceReportStatus.Available, true, false, false, false)));

        var row = Assert.Single(Rows(context, claim));
        Assert.Equal((TransactionType.ReserveSet, 1850m, "Cost reported when filed"), (row.TransactionType, row.Amount, row.Reason));
        Assert.Null(row.CreatedByEmployeeId);
        Assert.Equal(1850m, claim.ReportedLossAmount);
    }

    [Fact]
    public async Task Filing_with_the_cost_not_known_yet_sets_no_reserve()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        var service = new ClaimCreationService(context, new AssignmentService(context), logger, new TestNumberGenerator());

        var result = await service.CreateClaimAsync(new CreateClaimRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.", new DateOnly(2026, 9, 1),
            new TimeOnly(10, 0), "123 Test St", null, PoliceReportStatus.Available, true, false, false, false)
            with { RepairEstimatePending = true, CostRange = IntakeCostRanges.Under3000 }, seed.CustomerA.Id);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Empty(Rows(context, result.Claim!));
        Assert.Null(result.Claim!.ReportedLossAmount);
    }

    [Fact]
    public async Task Finalized_approved_settled_for_less_and_closed()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        await ClaimLedger.SetReserveToAsync(context, claim, 1500m, ClaimLedger.Today, null, "Cost reported when filed");
        await context.SaveChangesAsync();
        var controller = Adjuster(context, seed);

        Assert.IsType<OkObjectResult>(await controller.CompleteVerification(claim.Id));
        await TestEvaluation.FinalizeSingleLineAsync(context, controller, claim, 1450m, 1450m);   // payable $950
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id,
            new ApproveClaimRequest(DecisionType.Full, "Approved.", "All consistent.")));
        Assert.IsType<OkObjectResult>(await controller.StartSettlement(claim.Id));
        Assert.IsType<OkObjectResult>(await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(900m, SettlementMethod.Check, null, "Customer agreed to $900.")));
        Assert.IsType<OkObjectResult>(await controller.CloseClaim(claim.Id));

        var rows = Rows(context, claim);
        Assert.Equal(new[] { 1500m, -550m, 900m, -50m }, rows.Select(r => r.Amount));
        Assert.Equal(new[] { "Cost reported when filed", "Evaluation finalized", "Settlement recorded", "Claim closed" }, rows.Select(r => r.Reason));
        Assert.Equal(new LedgerTotals(0m, 900m, 900m), ClaimLedger.Totals(rows, ClaimLedger.Today));
        Assert.Equal(seed.Adjuster.Id, rows[1].CreatedByEmployeeId);
    }

    [Fact]
    public async Task A_denial_releases_the_reserve()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        await ClaimLedger.SetReserveToAsync(context, claim, 1500m, ClaimLedger.Today, null, "Cost reported when filed");
        await context.SaveChangesAsync();

        Assert.IsType<OkObjectResult>(await Adjuster(context, seed).Deny(claim.Id, new DenyClaimRequest("Not covered.", "Coverage excluded.")));

        var rows = Rows(context, claim);
        Assert.Equal((TransactionType.ReserveChange, -1500m, "Claim denied"), (rows[^1].TransactionType, rows[^1].Amount, rows[^1].Reason));
        Assert.Equal(new LedgerTotals(0m, 0m, 0m), ClaimLedger.Totals(rows, ClaimLedger.Today));
    }
}
