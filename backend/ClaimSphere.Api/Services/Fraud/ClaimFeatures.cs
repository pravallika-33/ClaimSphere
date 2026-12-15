using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services.Fraud;

// The numbers ClaimSphere's models look at for every claim. Each is something an experienced
// adjuster would also ask about; a missing value (e.g. no estimate yet) is filled with the typical
// value of all claims so it neither raises nor lowers suspicion.
public static class ClaimFeatures
{
    public const int AmountToValue = 0, AboveRepairPrices = 1, DaysAfterPolicyStart = 2, DaysToReport = 3,
        ClaimsInYear = 4, DaysAfterCarAdded = 5, PromisedNotSent = 6, Photos = 7, PoliceReport = 8;

    public static readonly string[] Names =
    {
        "Amount ÷ car value", "Amount above repair prices", "Days after the policy started", "Days to report",
        "Claims in 12 months", "Days after the car was added", "Promised documents not sent", "Photos", "Police report",
    };

    public record Row(int ClaimId, double[] Values);

    public static async Task<List<Row>> LoadAsync(ApplicationDbContext context, CancellationToken cancellationToken = default)
    {
        var claims = await context.Claims.AsNoTracking()
            .Where(c => CarOnlyFeatures.AutoProducts.Contains(c.Policy.ProductLine))
            .Select(c => new
            {
                c.Id, c.CustomerId, c.PolicyId, c.Auto!.VehicleId, c.IncidentDate, c.CreatedAt, c.EstimatedLossAmount, c.PoliceReportStatus,
                PolicyStart = c.Policy.EffectiveDate, CarValue = c.Auto!.Vehicle.VehicleValue,
                NotSent = c.PendingDocuments.Count(p => p.ReceivedAt == null && p.WaivedAt == null),
                Photos = context.ClaimDocuments.Count(d => d.ClaimId == c.Id && d.DocumentType == ClaimDocumentType.DamagePhoto),
            })
            .ToListAsync(cancellationToken);
        var coveredFrom = await context.PolicyVehicles.AsNoTracking()
            .Select(pv => new { pv.PolicyId, pv.VehicleId, pv.CoveredFrom })
            .ToListAsync(cancellationToken);
        var overages = await BenchmarkOveragesAsync(context, cancellationToken);

        return claims.Select(c =>
        {
            var reported = DateOnly.FromDateTime(c.CreatedAt);
            var added = coveredFrom.FirstOrDefault(pv => pv.PolicyId == c.PolicyId && pv.VehicleId == c.VehicleId)?.CoveredFrom ?? c.PolicyStart;
            var values = new double[Names.Length];
            values[AmountToValue] = c.EstimatedLossAmount is { } loss && c.CarValue > 0 ? (double)(loss / c.CarValue) : double.NaN;
            values[AboveRepairPrices] = overages.TryGetValue(c.Id, out var o) ? (double)o : double.NaN;
            values[DaysAfterPolicyStart] = c.IncidentDate.DayNumber - c.PolicyStart.DayNumber;
            values[DaysToReport] = Math.Max(0, reported.DayNumber - c.IncidentDate.DayNumber);
            values[ClaimsInYear] = claims.Count(x => x.CustomerId == c.CustomerId && x.Id != c.Id
                && Math.Abs(x.IncidentDate.DayNumber - c.IncidentDate.DayNumber) <= 365);
            values[DaysAfterCarAdded] = c.IncidentDate.DayNumber - added.DayNumber;
            values[PromisedNotSent] = c.NotSent;
            values[Photos] = c.Photos;
            values[PoliceReport] = c.PoliceReportStatus == PoliceReportStatus.Available ? 1 : 0;
            return new Row(c.Id, values);
        }).ToList();
    }

    // Missing values become that feature's median across all claims.
    public static List<Row> FillMissing(List<Row> rows)
    {
        var medians = Enumerable.Range(0, Names.Length).Select(f =>
        {
            var known = rows.Select(r => r.Values[f]).Where(v => !double.IsNaN(v)).OrderBy(v => v).ToList();
            return known.Count == 0 ? 0 : known[known.Count / 2];
        }).ToArray();
        return rows.Select(r => r with { Values = r.Values.Select((v, f) => double.IsNaN(v) ? medians[f] : v).ToArray() }).ToList();
    }

    // For each evaluated claim: how far its estimate lines were above the benchmarks, overall.
    public static async Task<Dictionary<int, decimal>> BenchmarkOveragesAsync(ApplicationDbContext context, CancellationToken cancellationToken)
    {
        var lines = await context.EvaluationLineItems.AsNoTracking()
            .Where(l => l.BenchmarkAmount != null && l.BenchmarkAmount > 0)
            .Select(l => new { l.ClaimEvaluation.ClaimId, l.ClaimEvaluationId, l.EstimatedAmount, Benchmark = l.BenchmarkAmount!.Value })
            .ToListAsync(cancellationToken);
        return lines.GroupBy(l => l.ClaimId).ToDictionary(g => g.Key, g =>
        {
            var latest = g.Max(l => l.ClaimEvaluationId);
            var current = g.Where(l => l.ClaimEvaluationId == latest).ToList();
            return current.Sum(l => Math.Max(l.EstimatedAmount - l.Benchmark, 0)) / current.Sum(l => l.Benchmark);
        });
    }
}
