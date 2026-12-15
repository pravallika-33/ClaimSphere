using System.Globalization;

namespace ClaimSphere.Api.Services.Fraud;

// Runs the Isolation Forest over all claims and explains one claim's result: how unusual it is
// compared with the others, and which of its numbers are most out of line.
public static class AnomalyCheck
{
    public const int MinimumClaims = 15;
    public const double WorthKnowing = 0.95;   // more unusual than 95% of claims
    public const double NeedsALook = 0.99;     // more unusual than 99% (only with 100+ claims)
    public const int NeedsALookMinimumClaims = 100;
    // The forest's own score must also show a real anomaly (about 0.5 is ordinary), so the most
    // unusual of a few ordinary claims isn't flagged just for being first.
    public const double MinimumScore = 0.6;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public record Factor(string Name, string Text, double Extremeness);

    // Percentile: the share of the other claims that are less unusual than this one.
    public record Result(int ClaimsCompared, double Score, double Percentile, List<Factor> Factors);

    public static Result? Run(int claimId, List<ClaimFeatures.Row> rawRows)
    {
        if (rawRows.Count < MinimumClaims || rawRows.All(r => r.ClaimId != claimId)) return null;
        var rows = ClaimFeatures.FillMissing(rawRows);
        var forest = IsolationForest.Fit(rows.Select(r => r.Values).ToList());
        var scores = rows.ToDictionary(r => r.ClaimId, r => forest.Score(r.Values));
        var mine = scores[claimId];
        var percentile = (double)scores.Count(s => s.Key != claimId && s.Value < mine) / (rows.Count - 1);

        var me = rawRows.First(r => r.ClaimId == claimId).Values;
        var factors = new List<Factor>();
        for (var f = 0; f < ClaimFeatures.Names.Length; f++)
        {
            if (f == ClaimFeatures.PoliceReport || double.IsNaN(me[f])) continue;
            var others = rawRows.Where(r => r.ClaimId != claimId && !double.IsNaN(r.Values[f])).Select(r => r.Values[f]).ToList();
            if (others.Count == 0) continue;
            var below = others.Count(v => v < me[f]) / (double)others.Count;
            var above = others.Count(v => v > me[f]) / (double)others.Count;
            var (extreme, high) = below >= above ? (below, true) : (above, false);
            if (Text(f, me[f], extreme, high) is { } text) factors.Add(new Factor(ClaimFeatures.Names[f], text, extreme));
        }
        return new Result(rows.Count, mine, percentile, factors.OrderByDescending(x => x.Extremeness).ToList());
    }

    // Only the directions that matter for fraud are worth saying: a big amount, a claim soon after
    // the policy started, a late report and so on. Null when this direction isn't suspicious.
    private static string? Text(int feature, double value, double extreme, bool high)
    {
        var share = extreme.ToString("P0", Us);
        return (feature, high) switch
        {
            (ClaimFeatures.AmountToValue, true) => $"the amount is {value.ToString("P0", Us)} of the car's value, higher than {share} of claims",
            (ClaimFeatures.AboveRepairPrices, true) => $"the estimate is {value.ToString("P0", Us)} above repair prices, more than {share} of claims",
            (ClaimFeatures.DaysAfterPolicyStart, false) => $"it happened {value:0} days after the policy started, sooner than {share} of claims",
            (ClaimFeatures.DaysToReport, true) => $"it was reported {value:0} days after it happened, later than {share} of claims",
            (ClaimFeatures.ClaimsInYear, true) => $"the customer has {value:0} other claims within 12 months, more than {share} of claims",
            (ClaimFeatures.DaysAfterCarAdded, false) => $"the car was added {value:0} days before, sooner than {share} of claims",
            (ClaimFeatures.PromisedNotSent, true) => $"{value:0} promised documents haven't arrived, more than {share} of claims",
            (ClaimFeatures.Photos, false) => $"it has {value:0} photos, fewer than {share} of claims",
            _ => null,
        };
    }
}
