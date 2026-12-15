using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.ClaimRules;

// The family part of evaluating a claim (LOB_EXPANSION_PLAN.md §3.4, §4). ClaimEvaluationService keeps
// what every product shares (versions, lines, statuses, overrides, finalize/stale/revise, audit) and asks
// the claim's family how to value it: which coverages can be evaluated, the benchmark for a line, the
// payout, and when a loss is too big to finalize (Auto: a potential total loss).
public interface IClaimEvaluation
{
    ProductFamily Family { get; }

    // What is being valued: its class, value and the benchmarks shown while entering lines.
    Task<EvaluationSubject> LoadSubjectAsync(Claim claim);

    // Just its value (for recalculating after a line changes).
    Task<decimal> InsuredValueAsync(Claim claim);

    bool IsEvaluable(PolicyCoverage coverage);

    // The company benchmark for a repair line, or null when there is none.
    Task<decimal?> BenchmarkAsync(Claim claim, RepairCategory? category);

    PayableCalculation Payable(decimal supportedLoss, PolicyCoverage coverage);

    // True when the supported loss is too big to finalize here (Auto: a potential total loss).
    bool IsPotentialTotalLoss(decimal supportedLoss, decimal insuredValue);

    // The finalize blocker shown for that case.
    string TotalLossBlocker(decimal insuredValue);

    // Shown when none of the claim's coverages can be evaluated.
    string NothingEvaluableReason { get; }
}

// Auto: the claimed car's class, value and its class's benchmarks.
public record EvaluationSubject(VehicleClass VehicleClass, decimal Value, List<BenchmarkDto> Benchmarks);
