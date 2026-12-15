using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 3: every status change of a claim is recorded once, wherever it happens, and a claim
// from before the history existed gets it rebuilt once.
public class ClaimStatusHistoryTests
{
    private static Claim NewClaim(TestSeed seed, ClaimStatus status = ClaimStatus.New, string number = "CL-HIST") => new()
    {
        Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
        ClaimNumber = number, Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
        IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentDescription = "Test", IncidentLocation = "Edison",
        IncidentDate = new DateOnly(2026, 9, 1), EstimatedLossAmount = 1500m, Status = status,
        CreatedAt = new DateTime(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc),
    };

    private static List<(ClaimStatus? From, ClaimStatus To)> History(Data.ApplicationDbContext context, Claim claim) =>
        context.ClaimStatusHistory.Where(h => h.ClaimId == claim.Id).OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .AsEnumerable().Select(h => (h.FromStatus, h.ToStatus)).ToList();

    [Fact]
    public async Task Each_status_change_is_recorded_once_with_from_and_to()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = NewClaim(seed);
        context.Claims.Add(claim);
        await context.SaveChangesAsync();

        claim.Status = ClaimStatus.UnderReview;
        await context.SaveChangesAsync();
        claim.IncidentDescription = "Saved again without a status change";
        await context.SaveChangesAsync();
        claim.Status = ClaimStatus.MoreInfoRequired;
        await context.SaveChangesAsync();
        claim.Status = ClaimStatus.UnderReview;
        await context.SaveChangesAsync();

        Assert.Equal(new List<(ClaimStatus?, ClaimStatus)>
        {
            (null, ClaimStatus.New), (ClaimStatus.New, ClaimStatus.UnderReview),
            (ClaimStatus.UnderReview, ClaimStatus.MoreInfoRequired), (ClaimStatus.MoreInfoRequired, ClaimStatus.UnderReview),
        }, History(context, claim));
        var first = context.ClaimStatusHistory.Where(h => h.ClaimId == claim.Id).OrderBy(h => h.Id).First();
        Assert.Equal((claim.CreatedAt, false), (first.ChangedAt, first.IsReconstructed));
    }

    [Fact]
    public async Task The_history_of_older_claims_is_rebuilt_once()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var open = NewClaim(seed, ClaimStatus.New, "CL-OPEN");
        var evaluated = NewClaim(seed, ClaimStatus.UnderReview, "CL-EVAL");
        evaluated.PayableAmount = 950m;
        evaluated.EvaluationCompletedAt = new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc);
        var settled = NewClaim(seed, ClaimStatus.Closed, "CL-PAID");
        settled.PayableAmount = 950m;
        settled.EvaluationCompletedAt = new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc);
        settled.ClosedAt = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc);
        var denied = NewClaim(seed, ClaimStatus.Denied, "CL-DENY");
        var unknownCost = NewClaim(seed, ClaimStatus.New, "CL-UNKNOWN");
        unknownCost.EstimatedLossAmount = null;
        var approvedWithoutEvaluationDate = NewClaim(seed, ClaimStatus.Approved, "CL-APPR");   // like the demo's CL05
        approvedWithoutEvaluationDate.PayableAmount = 850m;
        context.Claims.AddRange(open, evaluated, settled, denied, unknownCost, approvedWithoutEvaluationDate);
        await context.SaveChangesAsync();
        context.ClaimSettlements.Add(new ClaimSettlement
        {
            ClaimId = settled.Id, ApprovedAmount = 950m, Status = SettlementStatus.Settled, SettlementAmount = 900m,
            RecordedAt = new DateTime(2026, 9, 18, 0, 0, 0, DateTimeKind.Utc), StartedByEmployeeId = seed.Adjuster.Id,
        });
        // As if they came from before LOB Phase 3: no status history yet.
        context.ClaimStatusHistory.RemoveRange(context.ClaimStatusHistory);
        await context.SaveChangesAsync();

        Assert.Equal(6, await ClaimHistoryBackfill.RunAsync(context));

        Money(open).Should(1500m, 0m, 1500m);
        Money(evaluated).Should(950m, 0m, 950m);
        Money(settled).Should(0m, 900m, 900m);
        Money(denied).Should(0m, 0m, 0m);
        Money(approvedWithoutEvaluationDate).Should(850m, 0m, 850m);
        Assert.Empty(context.ClaimTransactions.Where(t => t.ClaimId == unknownCost.Id));
        Assert.All(context.ClaimTransactions, t => Assert.True(t.IsReconstructed));
        Assert.Equal(new List<(ClaimStatus?, ClaimStatus)> { (null, ClaimStatus.New) }, History(context, open));
        Assert.Equal(new List<(ClaimStatus?, ClaimStatus)> { (null, ClaimStatus.New), (ClaimStatus.New, ClaimStatus.Closed) }, History(context, settled));
        Assert.Equal(settled.ClosedAt, context.ClaimStatusHistory.Where(h => h.ClaimId == settled.Id).Max(h => h.ChangedAt));

        // Run again: nothing is added twice.
        var (money, status) = (context.ClaimTransactions.Count(), context.ClaimStatusHistory.Count());
        await ClaimHistoryBackfill.RunAsync(context);
        Assert.Equal((money, status), (context.ClaimTransactions.Count(), context.ClaimStatusHistory.Count()));

        LedgerTotals Money(Claim c) => ClaimLedger.Totals(context.ClaimTransactions.Where(t => t.ClaimId == c.Id).ToList(), DateOnly.MaxValue);
    }
}

internal static class LedgerTotalsAssertions
{
    public static void Should(this LedgerTotals totals, decimal outstanding, decimal paid, decimal incurred) =>
        Assert.Equal(new LedgerTotals(outstanding, paid, incurred), totals);
}
