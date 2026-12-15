using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.ClaimRules;

// Evaluating an Auto-family claim: repair benchmarks by the car's class, payable within the coverage's
// deductible and limit (Collision/Comprehensive only), and the potential-total-loss block at a share of
// the car's value. Moved unchanged from ClaimEvaluationService in LOB Phase 2.
public sealed class AutoClaimEvaluation : IClaimEvaluation
{
    private readonly ApplicationDbContext _context;
    private readonly RepairBenchmarkService _benchmarks;
    private readonly EvaluationOptions _options;

    public AutoClaimEvaluation(ApplicationDbContext context, RepairBenchmarkService benchmarks, EvaluationOptions options)
    {
        _context = context;
        _benchmarks = benchmarks;
        _options = options;
    }

    public ProductFamily Family => ProductFamily.Auto;

    public async Task<EvaluationSubject> LoadSubjectAsync(Claim claim)
    {
        var vehicle = await _context.Vehicles.AsNoTracking().FirstAsync(v => v.Id == claim.Auto!.VehicleId);
        // The company benchmarks for this vehicle's class, shown to the adjuster while entering a line.
        var benchmarks = await _context.RepairBenchmarks.AsNoTracking()
            .Where(b => b.VehicleClass == vehicle.VehicleClass)
            .OrderBy(b => b.RepairCategory)
            .Select(b => new BenchmarkDto(b.RepairCategory, b.Amount))
            .ToListAsync();
        return new EvaluationSubject(vehicle.VehicleClass, vehicle.VehicleValue, benchmarks);
    }

    public Task<decimal> InsuredValueAsync(Claim claim) =>
        _context.Vehicles.Where(v => v.Id == claim.Auto!.VehicleId).Select(v => v.VehicleValue).FirstAsync();

    // Evaluable in V1: a supported coverage type with its deductible and limit on file.
    public bool IsEvaluable(PolicyCoverage coverage) =>
        PayableCalculator.IsSupported(coverage.CoverageType)
        && coverage.Deductible is not null
        && coverage.Limit is not null;

    public async Task<decimal?> BenchmarkAsync(Claim claim, RepairCategory? category)
    {
        var vehicleClass = await _context.Vehicles
            .Where(v => v.Id == claim.Auto!.VehicleId)
            .Select(v => v.VehicleClass)
            .FirstAsync();
        return category is null ? null : await _benchmarks.GetAsync(vehicleClass, category.Value);
    }

    public PayableCalculation Payable(decimal supportedLoss, PolicyCoverage coverage) =>
        PayableCalculator.Calculate(supportedLoss, coverage.Deductible!.Value, coverage.Limit!.Value);

    public bool IsPotentialTotalLoss(decimal supportedLoss, decimal insuredValue) =>
        insuredValue > 0m && supportedLoss >= insuredValue * _options.TotalLossThresholdPercent / 100m;

    public string TotalLossBlocker(decimal insuredValue) =>
        "Potential Total Loss — Additional Evaluation Required: supported repair reaches "
        + $"{_options.TotalLossThresholdPercent:0.##}% of the vehicle value ({insuredValue:0.00}). "
        + "This evaluation cannot be finalized.";

    public string NothingEvaluableReason => "None of this claim's coverages can be evaluated in V1 (Collision/Comprehensive only).";
}
