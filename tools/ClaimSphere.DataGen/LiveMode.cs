using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimMoney;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.DataGen;

// Stage 10: `datagen live`. Keeps a database busy like an insurer's working day, so the Live dashboard moves during a
// demo. Every few seconds one thing happens: a new claim is reported on an active generated policy, or one claim made
// by `live` takes its next step (under review → approved or denied → settlement → paid → closed) with the matching
// money rows. Each step is one save through the app's own save hook, so the status history, dates and (with the outbox
// interceptor) the live events are written just as the app writes them.
//
// Only claims made by `live` move: the demo claims and the generated history are never touched. A live session is a
// generation run with 0 customers, so `datagen remove --run N` takes out everything it made. New claims go to the
// generated adjusters of their family, so the demo adjusters' queues stay as they are.
public sealed class LiveMode
{
    public sealed record Settings(int Seed, TimeSpan MinStepGap);

    private const double NewClaimShare = 0.4;   // about 4 new claims for every 6 steps forward
    private const double DenyShare = 0.08;      // with claims for coverage not on the policy, about 1 in 10 is denied

    private static readonly ProductLine[] CarProducts = { ProductLine.Auto, ProductLine.CommercialAuto };
    private static readonly ProductLine[] HomeProducts =
        { ProductLine.Homeowners, ProductLine.Condo, ProductLine.Renters, ProductLine.DwellingFire };

    private readonly ApplicationDbContext _db;
    private readonly INumberGenerator _numbers;
    private readonly Settings _settings;
    private readonly Dice _dice;
    private ClaimMaker _claims = null!;
    private List<int> _liveRuns = new();
    private Dictionary<ProductFamily, List<int>> _adjusters = new();

    public LiveMode(ApplicationDbContext db, INumberGenerator numbers, Settings settings)
    {
        _db = db;
        _numbers = numbers;
        _settings = settings;
        _dice = new Dice(settings.Seed);
    }

    public int RunId { get; private set; }

    // A run with 0 customers is a live session (`generate` always asks for customers).
    public static bool IsLiveRun(DataGenerationRun run) => run.Customers == 0;

    public async Task<int> StartAsync(CancellationToken ct = default)
    {
        var today = BusinessClock.Today;
        var run = new DataGenerationRun { Seed = _settings.Seed, Customers = 0, UpToDate = today };
        _db.DataGenerationRuns.Add(run);
        await _db.SaveChangesAsync(ct);
        RunId = run.Id;

        var departments = await HistoryGenerator.DepartmentsAsync(_db, ct);
        _claims = new ClaimMaker(_db, _dice, today, run.Id, (entity, _) => entity, departments);
        _liveRuns = await _db.DataGenerationRuns.Where(r => r.Customers == 0).Select(r => r.Id).ToListAsync(ct);
        var adjusters = await _db.Employees
            .Where(e => e.GenerationRunId != null && e.IsActive && e.Role == EmployeeRole.Adjuster)
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, Families = e.Specialties.Select(s => s.Family).ToList() })
            .ToListAsync(ct);
        _adjusters = adjusters.SelectMany(a => a.Families.Select(f => (Family: f, a.Id)))
            .GroupBy(a => a.Family).ToDictionary(g => g.Key, g => g.Select(a => a.Id).ToList());
        _db.ChangeTracker.Clear();
        return run.Id;
    }

    // One thing happening; returns what happened, in a line.
    public async Task<string> StepAsync(CancellationToken ct = default)
    {
        try
        {
            if (!_dice.Chance(NewClaimShare) && await NextToMoveAsync(ct) is { } claimId) return await MoveAsync(claimId, ct);
            return await ReportAsync(ct) ?? "No active generated policy today, so no claim to report.";
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }

    public async Task<int> RunAsync(double perMinute, TimeSpan? duration, Action<string> log, CancellationToken ct = default)
    {
        var gap = TimeSpan.FromMinutes(1 / perMinute);
        var until = duration is { } d ? DateTime.UtcNow + d : DateTime.MaxValue;
        var steps = 0;
        while (!ct.IsCancellationRequested && DateTime.UtcNow < until)
        {
            var started = DateTime.UtcNow;
            try
            {
                log($"{DateTime.Now:HH:mm:ss}  {await StepAsync(ct)}");
                steps++;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error) when (error is DbUpdateException or InvalidOperationException)
            {
                // A demo keeps going: the failed step saved nothing (one save per step), and the next one starts clean.
                log($"{DateTime.Now:HH:mm:ss}  Step skipped: {error.GetBaseException().Message}");
            }

            var wait = gap - (DateTime.UtcNow - started);
            if (wait <= TimeSpan.Zero) continue;
            try
            {
                await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        return steps;
    }

    private async Task<string?> ReportAsync(CancellationToken ct)
    {
        var today = BusinessClock.Today;
        // Active generated policies in force today that have what their claims need (a car, a home).
        var policies = _db.Policies.Where(p => p.GenerationRunId != null && p.Status == PolicyStatus.Active
            && p.Terms.Any(t => t.EffectiveDate <= today && t.ExpirationDate >= today)
            && (!CarProducts.Contains(p.ProductLine) || p.PolicyVehicles.Any())
            && (!HomeProducts.Contains(p.ProductLine) || p.InsuredProperty != null));
        var count = await policies.CountAsync(ct);
        if (count == 0) return null;
        var policyId = await policies.OrderBy(p => p.Id).Skip(_dice.Between(0, count - 1)).Select(p => p.Id).FirstAsync(ct);

        var policy = await _db.Policies
            .Include(p => p.Customer)
            .Include(p => p.PolicyVehicles).ThenInclude(v => v.Vehicle)
            .Include(p => p.InsuredProperty)
            .Include(p => p.InsuredBusiness)
            .FirstAsync(p => p.Id == policyId, ct);
        var term = await _db.PolicyTerms.Include(t => t.Coverages)
            .Where(t => t.PolicyId == policyId && t.EffectiveDate <= today && t.ExpirationDate >= today)
            .OrderByDescending(t => t.EffectiveDate).FirstAsync(ct);

        var claim = _claims.ReportNow(policy, term, term.Coverages.ToList(), await _numbers.NextClaimNumberAsync(), DateTime.UtcNow);
        var family = BusinessNumbers.FamilyOf(policy.ProductLine);
        if (_adjusters.TryGetValue(family, out var team) && team.Count > 0) claim.AssignedEmployeeId = _dice.Pick(team);
        await _db.SaveChangesAsync(ct);

        var setAside = await _db.ClaimTransactions.Where(t => t.ClaimId == claim.Id).SumAsync(t => t.Amount, ct);
        return $"{claim.ClaimNumber} reported: {claim.IncidentTypeLabel}, {policy.PolicyNumber} ({policy.State}), {setAside:C0} set aside"
            + (claim.AssignedEmployeeId is null ? " (no generated adjuster for this family: unassigned)" : "");
    }

    // A random open claim made by `live` that hasn't changed in the last moment (so steps don't rush one claim).
    private async Task<int?> NextToMoveAsync(CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow - _settings.MinStepGap;
        var open = _db.Claims.Where(c => c.GenerationRunId != null && _liveRuns.Contains(c.GenerationRunId.Value)
            && c.Status != ClaimStatus.Closed && c.Status != ClaimStatus.Denied
            && EF.Property<DateTime>(c, ApplicationDbContext.LastChangedAtColumn) <= cutoff);
        var count = await open.CountAsync(ct);
        if (count == 0) return null;
        return await open.OrderBy(c => c.Id).Skip(_dice.Between(0, count - 1)).Select(c => (int?)c.Id).FirstAsync(ct);
    }

    private async Task<string> MoveAsync(int claimId, CancellationToken ct)
    {
        var claim = await _db.Claims.FirstAsync(c => c.Id == claimId, ct);
        var today = BusinessClock.Today;
        string what;
        switch (claim.Status)
        {
            case ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired:
                what = await DecideAsync(claim, today, ct);
                break;
            case ClaimStatus.Approved:
                claim.Status = ClaimStatus.SettlementInProgress;
                what = "settlement started";
                break;
            case ClaimStatus.SettlementInProgress:
                what = await PayOrCloseAsync(claim, today, ct);
                break;
            default:
                claim.Status = ClaimStatus.UnderReview;
                what = "under review";
                break;
        }
        await _db.SaveChangesAsync(ct);
        return $"{claim.ClaimNumber} {what}";
    }

    private async Task<string> DecideAsync(Claim claim, DateOnly today, CancellationToken ct)
    {
        var by = claim.AssignedEmployeeId;
        var included = await _db.ClaimCoverages.Where(c => c.ClaimId == claim.Id)
            .Select(c => (bool?)c.PolicyCoverage.IsIncluded).FirstOrDefaultAsync(ct);
        if (included == false || _dice.Chance(DenyShare))
        {
            claim.Status = ClaimStatus.Denied;
            claim.DecisionReason = included == false ? "This coverage isn't on the policy." : "The damage isn't covered by the policy.";
            await ClaimLedger.ReleaseReserveAsync(_db, claim, today, by, "Claim denied");
            return "denied";
        }

        // The reserve becomes what will be paid, pot by pot: often all of it, sometimes less (deductible, limits).
        var rows = await ClaimLedger.RowsAsync(_db, claim);
        var payable = 0m;
        var reduced = false;
        foreach (var pot in rows.Select(r => r.ReserveBucket).Distinct().ToList())
        {
            var outstanding = ClaimLedger.Totals(rows.Where(r => r.ReserveBucket == pot), DateOnly.MaxValue).Outstanding;
            var target = _dice.Chance(0.3) ? Dice.Round(outstanding * _dice.Between(0.7m, 0.95m), 10m) : outstanding;
            reduced |= target < outstanding;
            await ClaimLedger.SetReserveToAsync(_db, claim, target, today, by, "Evaluation finished", pot);
            if (pot != ReserveBucket.ALAE) payable += target;
        }
        claim.Status = ClaimStatus.Approved;
        claim.DecisionType = reduced ? DecisionType.Partial : DecisionType.Full;
        claim.DecisionReason = reduced ? "Paid less the deductible and what the policy doesn't cover." : "Covered; paid as evaluated.";
        claim.PayableAmount = payable;
        return $"approved, {payable:C0} to pay";
    }

    // Pays what is still set aside in each pot; once nothing is left, closes the claim.
    private async Task<string> PayOrCloseAsync(Claim claim, DateOnly today, CancellationToken ct)
    {
        var rows = await ClaimLedger.RowsAsync(_db, claim);
        var paid = 0m;
        foreach (var pot in rows.Select(r => r.ReserveBucket).Distinct().ToList())
        {
            var outstanding = ClaimLedger.Totals(rows.Where(r => r.ReserveBucket == pot), DateOnly.MaxValue).Outstanding;
            if (outstanding <= 0m) continue;
            await ClaimLedger.AddPaymentAsync(_db, claim, outstanding, today, claim.AssignedEmployeeId,
                pot == ReserveBucket.ALAE ? "Defence costs paid" : "Payment", pot);
            paid += outstanding;
        }
        if (paid > 0m) return $"paid {paid:C0}";

        claim.Status = ClaimStatus.Closed;
        claim.ClosedAt = DateTime.UtcNow;
        return "closed";
    }
}
