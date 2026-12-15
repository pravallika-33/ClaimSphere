using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimRules;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.ClaimMoney;

// Claims from before LOB Phase 3 have no money record or status history. At start-up their history is
// rebuilt once from what is stored (marked IsReconstructed): only for claims that have none yet, so it
// never adds anything twice. New claims get exact rows as things happen.
public static class ClaimHistoryBackfill
{
    // Status rows for a claim with no history: its first status at CreatedAt; a claim already past New
    // gets New at CreatedAt, then its current status at the best date known (closed date, else last
    // activity, else CreatedAt). A claim still New is exact; anything else is rebuilt.
    public static List<ClaimStatusChange> StatusRows(Claim claim, DateTime? lastActivityAt, bool reconstructed = false)
    {
        if (claim.Status is ClaimStatus.New or ClaimStatus.WaitingForDocuments)
        {
            return new()
            {
                new() { Claim = claim, FromStatus = null, ToStatus = claim.Status, ChangedAt = claim.CreatedAt, IsReconstructed = reconstructed },
            };
        }

        var changedAt = claim.ClosedAt ?? lastActivityAt ?? claim.CreatedAt;
        if (changedAt < claim.CreatedAt) changedAt = claim.CreatedAt;
        return new()
        {
            new() { Claim = claim, FromStatus = null, ToStatus = ClaimStatus.New, ChangedAt = claim.CreatedAt, IsReconstructed = true },
            new() { Claim = claim, FromStatus = ClaimStatus.New, ToStatus = claim.Status, ChangedAt = changedAt, IsReconstructed = true },
        };
    }

    // Money rows for a claim with none: the cost at filing, the payable once known (at the evaluation,
    // else at the decision), the settlement payment, and the release to $0 when it was denied or closed.
    public static List<ClaimTransaction> MoneyRows(Claim claim, ClaimSettlement? settlement, DateTime? decidedAt,
        DateTime? lastActivityAt, ReserveBucket bucket)
    {
        var rows = new List<ClaimTransaction>();
        void Reserve(decimal target, DateTime at, string reason)
        {
            var outstanding = ClaimLedger.Totals(rows, DateOnly.MaxValue).Outstanding;
            if (target == outstanding) return;
            rows.Add(Row(rows.Any() ? TransactionType.ReserveChange : TransactionType.ReserveSet, target - outstanding, at, reason));
        }
        ClaimTransaction Row(TransactionType type, decimal amount, DateTime at, string reason) => new()
        {
            Claim = claim, TransactionType = type, ReserveBucket = bucket, Amount = amount,
            EffectiveDate = DateOnly.FromDateTime(at), Reason = reason, IsReconstructed = true,
        };

        if (claim.EstimatedLossAmount is { } cost)
            Reserve(cost, claim.CreatedAt, "Cost when filed (rebuilt)");
        if (claim.PayableAmount is { } payable)
            Reserve(payable, claim.EvaluationCompletedAt ?? decidedAt ?? lastActivityAt ?? claim.CreatedAt,
                claim.EvaluationCompletedAt is null ? "Payable when decided (rebuilt)" : "Evaluation finalized (rebuilt)");
        if (settlement is { Status: SettlementStatus.Settled, SettlementAmount: { } paid, RecordedAt: { } paidAt })
            rows.Add(Row(TransactionType.Payment, paid, paidAt, "Settlement recorded (rebuilt)"));
        if (claim.Status is ClaimStatus.Denied or ClaimStatus.Closed)
        {
            var at = claim.Status == ClaimStatus.Closed
                ? claim.ClosedAt ?? decidedAt ?? lastActivityAt ?? claim.CreatedAt
                : decidedAt ?? lastActivityAt ?? claim.CreatedAt;
            Reserve(0m, at, claim.Status == ClaimStatus.Denied ? "Claim denied (rebuilt)" : "Claim closed (rebuilt)");
        }
        return rows;
    }

    // Rebuilds the history of every claim that has none yet. Returns how many claims got rows.
    public static async Task<int> RunAsync(ApplicationDbContext context, CancellationToken cancellationToken = default)
    {
        var withMoney = context.ClaimTransactions.Select(t => t.ClaimId);
        var withStatus = context.ClaimStatusHistory.Select(h => h.ClaimId);
        var claims = await context.Claims.Include(c => c.Policy)
            .Where(c => !withMoney.Contains(c.Id) || !withStatus.Contains(c.Id))
            .ToListAsync(cancellationToken);
        if (claims.Count == 0) return 0;

        var ids = claims.Select(c => c.Id).ToList();
        var moneyDone = (await context.ClaimTransactions.Where(t => ids.Contains(t.ClaimId)).Select(t => t.ClaimId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var statusDone = (await context.ClaimStatusHistory.Where(h => ids.Contains(h.ClaimId)).Select(h => h.ClaimId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var settlements = await context.ClaimSettlements.AsNoTracking().Where(s => ids.Contains(s.ClaimId)).ToDictionaryAsync(s => s.ClaimId, cancellationToken);
        var logs = await context.ActivityLogs.AsNoTracking().Where(a => a.ClaimId != null && ids.Contains(a.ClaimId.Value))
            .Select(a => new { ClaimId = a.ClaimId!.Value, a.OccurredAt, a.Action, a.NewState })
            .ToListAsync(cancellationToken);

        var touched = 0;
        foreach (var claim in claims)
        {
            var mine = logs.Where(l => l.ClaimId == claim.Id).ToList();
            DateTime? last = mine.Count == 0 ? null : mine.Max(l => l.OccurredAt);
            DateTime? decidedAt = mine.Where(l => l.Action == ActivityAction.ClaimDecisionMade)
                .Select(l => (DateTime?)l.OccurredAt).Max();
            var added = false;
            if (!statusDone.Contains(claim.Id))
            {
                context.ClaimStatusHistory.AddRange(StatusRows(claim, last, reconstructed: true));
                added = true;
            }
            if (!moneyDone.Contains(claim.Id) && ClaimRulesRegistry.ReservesFor(claim.Policy.ProductLine) is { } reserves)
            {
                var money = MoneyRows(claim, settlements.GetValueOrDefault(claim.Id), decidedAt, last, reserves.MainBucket);
                context.ClaimTransactions.AddRange(money);
                added |= money.Count > 0;
            }
            if (added) touched++;
        }
        await context.SaveChangesAsync(cancellationToken);
        return touched;
    }
}
