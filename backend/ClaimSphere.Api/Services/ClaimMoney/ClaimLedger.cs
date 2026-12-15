using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimRules;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.ClaimMoney;

// A claim's money record (LOB Phase 3): reserves, payments and recoveries as dated rows. The rules call
// it at fixed moments (filed, estimate in, evaluation finalized, denied, settled, closed); rows are added
// to the caller's change tracker and saved with the action itself. Nothing is ever changed or removed.
public static class ClaimLedger
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // Raises or lowers the reserve in one pot (the family's main pot unless given) so its outstanding
    // amount equals `target`. The claim's first reserve row is a ReserveSet, later ones ReserveChange.
    // Nothing is added when it already equals the target.
    public static async Task SetReserveToAsync(ApplicationDbContext context, Claim claim, decimal target,
        DateOnly effectiveDate, int? employeeId, string reason, ReserveBucket? bucket = null)
    {
        var rows = await RowsAsync(context, claim);
        var pot = bucket ?? await BucketAsync(context, claim);
        var outstanding = Totals(rows.Where(r => r.ReserveBucket == pot), DateOnly.MaxValue).Outstanding;
        var change = target - outstanding;
        if (change == 0m) return;

        var first = !rows.Any(r => r.TransactionType is TransactionType.ReserveSet or TransactionType.ReserveChange);
        context.ClaimTransactions.Add(new ClaimTransaction
        {
            Claim = claim,
            TransactionType = first ? TransactionType.ReserveSet : TransactionType.ReserveChange,
            ReserveBucket = pot,
            Amount = change,
            EffectiveDate = effectiveDate,
            CreatedByEmployeeId = employeeId,
            Reason = reason,
        });
    }

    // Brings the outstanding amount of every pot to $0 (denied, or closed with less paid than set aside).
    public static async Task ReleaseReserveAsync(ApplicationDbContext context, Claim claim, DateOnly effectiveDate, int? employeeId, string reason)
    {
        var rows = await RowsAsync(context, claim);
        var pots = rows.Select(r => r.ReserveBucket).Distinct().ToList();
        if (pots.Count == 0) pots.Add(await BucketAsync(context, claim));
        foreach (var pot in pots)
        {
            await SetReserveToAsync(context, claim, 0m, effectiveDate, employeeId, reason, pot);
        }
    }

    // A payment reduces the outstanding amount of its pot (the family's main pot unless given) by the same.
    public static async Task AddPaymentAsync(ApplicationDbContext context, Claim claim, decimal amount,
        DateOnly effectiveDate, int? employeeId, string reason, ReserveBucket? bucket = null)
    {
        context.ClaimTransactions.Add(new ClaimTransaction
        {
            Claim = claim,
            TransactionType = TransactionType.Payment,
            ReserveBucket = bucket ?? await BucketAsync(context, claim),
            Amount = amount,
            EffectiveDate = effectiveDate,
            CreatedByEmployeeId = employeeId,
            Reason = reason,
        });
    }

    // The money position on a date: outstanding = reserve rows − payments; paid = payments − recoveries;
    // incurred (total cost) = paid + outstanding.
    public static LedgerTotals Totals(IEnumerable<ClaimTransaction> rows, DateOnly asOf)
    {
        var upTo = rows.Where(r => r.EffectiveDate <= asOf).ToList();
        decimal Sum(params TransactionType[] types) => upTo.Where(r => types.Contains(r.TransactionType)).Sum(r => r.Amount);
        var reserved = Sum(TransactionType.ReserveSet, TransactionType.ReserveChange);
        var payments = Sum(TransactionType.Payment);
        var recoveries = Sum(TransactionType.Recovery);
        var outstanding = reserved - payments;
        var paid = payments - recoveries;
        return new LedgerTotals(outstanding, paid, paid + outstanding);
    }

    // The claim's rows: those already saved plus those added in this unit of work.
    public static async Task<List<ClaimTransaction>> RowsAsync(ApplicationDbContext context, Claim claim)
    {
        var saved = claim.Id == 0
            ? new List<ClaimTransaction>()
            : await context.ClaimTransactions.AsNoTracking().Where(t => t.ClaimId == claim.Id).ToListAsync();
        var added = context.ChangeTracker.Entries<ClaimTransaction>()
            .Where(e => e.State == EntityState.Added && (e.Entity.Claim == claim || (claim.Id != 0 && e.Entity.ClaimId == claim.Id)))
            .Select(e => e.Entity);
        return saved.Concat(added).ToList();
    }

    private static async Task<ReserveBucket> BucketAsync(ApplicationDbContext context, Claim claim)
    {
        var product = claim.Policy?.ProductLine
            ?? await context.Policies.Where(p => p.Id == claim.PolicyId).Select(p => p.ProductLine).FirstAsync();
        var reserves = ClaimRulesRegistry.ReservesFor(product)
            ?? throw new InvalidOperationException(ClaimRulesRegistry.NotAvailable);
        return reserves.MainBucket;
    }
}

public record LedgerTotals(decimal Outstanding, decimal Paid, decimal Incurred);
