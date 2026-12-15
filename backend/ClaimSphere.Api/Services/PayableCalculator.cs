using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

// V1 policy-terms application for physical-damage coverages:
//   payable = min(max(supported covered loss − deductible, 0), coverage limit)
// Only Collision/Comprehensive are supported. Liability, Rental and Towing formulas are
// not defined in ClaimSphere yet and are deliberately not invented here.
public static class PayableCalculator
{
    public static bool IsSupported(CoverageType coverageType) =>
        coverageType is CoverageType.Collision or CoverageType.Comprehensive;

    public static PayableCalculation Calculate(decimal supportedLoss, decimal deductible, decimal limit)
    {
        var afterDeductible = Math.Max(supportedLoss - deductible, 0m);
        var payable = Math.Min(afterDeductible, limit);

        return new PayableCalculation(
            Round(afterDeductible),
            afterDeductible > limit,
            Round(payable));
    }

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

public record PayableCalculation(decimal AfterDeductible, bool LimitApplied, decimal Payable);
