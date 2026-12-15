using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.ClaimRules;

// Evaluating a Property-family claim (LOB Phase 4c). Each item has a replacement cost; its wear
// (age ÷ typical lifespan, at most 80%) gives its worth today (actual cash value). The claim's one
// deductible comes off what is paid now; the wear on replacement-cost coverages is held back and paid
// after the repair. Loss of Use expenses are paid from receipts, with no wear and no deductible.
public sealed class PropertyClaimEvaluation : IClaimEvaluation
{
    private readonly ApplicationDbContext _context;

    public PropertyClaimEvaluation(ApplicationDbContext context)
    {
        _context = context;
    }

    public static readonly CoverageType[] EvaluableTypes =
        { CoverageType.Dwelling, CoverageType.OtherStructures, CoverageType.PersonalProperty, CoverageType.LossOfUse };

    public ProductFamily Family => ProductFamily.Property;

    public async Task<EvaluationSubject> LoadSubjectAsync(Claim claim) =>
        new(VehicleClass.Standard, await InsuredValueAsync(claim), new List<BenchmarkDto>());

    // The home's cost to rebuild, shown with the evaluation.
    public async Task<decimal> InsuredValueAsync(Claim claim) =>
        await _context.InsuredProperties.Where(p => p.PolicyId == claim.PolicyId).Select(p => p.ReplacementCost).FirstOrDefaultAsync();

    public bool IsEvaluable(PolicyCoverage coverage) =>
        EvaluableTypes.Contains(coverage.CoverageType) && coverage.IsIncluded && coverage.Limit is not null;

    public Task<decimal?> BenchmarkAsync(Claim claim, RepairCategory? category) => Task.FromResult<decimal?>(null);

    // Per coverage without the claim's deductible; the real split is HomeValuation.Allocate.
    public PayableCalculation Payable(decimal supportedLoss, PolicyCoverage coverage)
    {
        var cap = HomeValuation.Cap(coverage);
        return new PayableCalculation(supportedLoss, supportedLoss > cap, Math.Min(supportedLoss, cap));
    }

    public bool IsPotentialTotalLoss(decimal supportedLoss, decimal insuredValue) => false;

    public string TotalLossBlocker(decimal insuredValue) => string.Empty;

    public string NothingEvaluableReason =>
        "None of this claim's coverages can be evaluated (Dwelling, Other Structures, Personal Property, Loss of Use).";
}

// The money rules for a home claim, pure so they can be tested on their own.
public static class HomeValuation
{
    public const decimal MaxWearPercent = 80m;

    // Wear % for an item: the adjuster's own % when given, otherwise age ÷ lifespan capped at 80%.
    // No lifespan (cleaning, labor, food) or a Loss of Use expense: no wear.
    public static decimal WearPercent(int? lifespanYears, decimal? ageYears, decimal? overridePercent)
    {
        if (overridePercent is { } chosen) return Math.Clamp(chosen, 0m, 100m);
        if (lifespanYears is not > 0 || ageYears is null) return 0m;
        return Math.Round(Math.Min(ageYears.Value / lifespanYears.Value * 100m, MaxWearPercent), 2);
    }

    public static bool WearCapped(int? lifespanYears, decimal? ageYears) =>
        lifespanYears is > 0 && ageYears is not null && ageYears.Value / lifespanYears.Value * 100m > MaxWearPercent;

    public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    // The most a coverage pays: its limit, plus Dwelling's extended replacement % (e.g. +25%).
    public static decimal Cap(PolicyCoverage coverage)
    {
        var limit = coverage.Limit ?? 0m;
        return coverage.CoverageType == CoverageType.Dwelling && coverage.ExtendedReplacementPercent is { } extra
            ? Money(limit * (1m + extra / 100m))
            : limit;
    }

    // Whether the wear on this coverage is paid later (replacement cost) or never (actual cash value).
    public static bool PaysWearLater(PolicyCoverage coverage) => coverage.CoverageType switch
    {
        CoverageType.Dwelling or CoverageType.OtherStructures => true,
        CoverageType.PersonalProperty => coverage.SettlementBasis != SettlementBasis.ActualCashValue,
        _ => false,
    };

    public static bool IsExpenseCoverage(CoverageType type) => type == CoverageType.LossOfUse;

    // Coverages in the order the one deductible is taken from them.
    private static int DeductibleOrder(CoverageType type) => type switch
    {
        CoverageType.Dwelling => 0,
        CoverageType.OtherStructures => 1,
        CoverageType.PersonalProperty => 2,
        _ => 3,
    };

    public record CoverageMoney(CoverageType Type, decimal ReplacementCost, decimal Wear, decimal WorthToday,
        decimal Deductible, decimal PayNow, decimal HeldBack, bool LimitApplied);

    // Splits the claim's one deductible over the coverages (Dwelling first; Loss of Use never) and
    // works out what is paid now and held back for each.
    public static List<CoverageMoney> Allocate(IEnumerable<(PolicyCoverage Coverage, decimal ReplacementCost, decimal Wear)> coverages, decimal deductible)
    {
        var left = deductible;
        var result = new List<CoverageMoney>();
        foreach (var (coverage, rc, wear) in coverages.OrderBy(c => DeductibleOrder(c.Coverage.CoverageType)))
        {
            var worth = rc - wear;
            var taken = IsExpenseCoverage(coverage.CoverageType) ? 0m : Math.Min(left, Math.Max(worth, 0m));
            left -= taken;
            var cap = Cap(coverage);
            var now = Math.Max(0m, Math.Min(worth - taken, cap));
            var later = PaysWearLater(coverage) ? Math.Max(0m, Math.Min(rc - taken, cap) - now) : 0m;
            result.Add(new CoverageMoney(coverage.CoverageType, rc, wear, worth, taken, now, later,
                worth - taken > cap || (PaysWearLater(coverage) && rc - taken > cap)));
        }
        return result;
    }

    // The payment after the repair: for buildings, the final invoice above what was already counted as
    // worth today; for belongings, the receipts likewise; each up to its held-back amount.
    public static decimal SecondPayment(IEnumerable<CoverageMoney> coverages, decimal? invoiceTotal, decimal? receiptsTotal)
    {
        var list = coverages.ToList();
        var buildings = list.Where(c => c.Type is CoverageType.Dwelling or CoverageType.OtherStructures).ToList();
        var belongings = list.Where(c => c.Type == CoverageType.PersonalProperty).ToList();
        decimal Part(List<CoverageMoney> group, decimal? spent) => spent is null || group.Count == 0 ? 0m
            : Math.Max(0m, Math.Min(group.Sum(c => c.HeldBack), spent.Value - group.Sum(c => c.WorthToday)));
        return Money(Part(buildings, invoiceTotal) + Part(belongings, receiptsTotal));
    }
}

public sealed class PropertyClaimReserves : IClaimReserves
{
    public static readonly PropertyClaimReserves Instance = new();

    public ProductFamily Family => ProductFamily.Property;

    // What will be paid now (actual cash value); the held-back wear has its own pot.
    public ReserveBucket MainBucket => ReserveBucket.ACV;
}
