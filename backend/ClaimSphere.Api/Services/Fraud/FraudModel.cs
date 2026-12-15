using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace ClaimSphere.Api.Services.Fraud;

// Learning from outcomes: every investigation an adjuster closes is a labelled example
// (Fraud confirmed = 1, Cleared = 0). Once there are enough of both, ML.NET trains a logistic
// regression on the claim features, so ClaimSphere learns which patterns really meant fraud here.
// It is retrained when an investigation closes. Its score is one more risk signal, never a decision.
public class FraudModel
{
    public const int MinimumLabels = 20;
    public const int MinimumOfEach = 5;
    public const double WorthKnowing = 0.7;
    public const double NeedsALook = 0.9;
    private const string ModelPath = "uploads/models/fraud-model.zip";
    private const string InfoPath = "uploads/models/fraud-model.json";

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public FraudModel(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    // What was learned. Features are standardised ((x - mean) / spread) before training, so each
    // weight says how much a typical difference in that feature moves the odds of fraud.
    public record ModelInfo(DateTime TrainedAt, int Labels, int FraudConfirmed, int Cleared, double Accuracy,
        double[] Means, double[] Spreads, double[] Weights, double Bias);

    public record Status(int Labels, int FraudConfirmed, int Cleared, int Needed, ModelInfo? Model);

    public record Contribution(string Name, double Effect);

    public record ScoreResult(double Probability, List<Contribution> Contributions, ModelInfo Model);

    private sealed class Example
    {
        [VectorType(9)] public float[] Features { get; set; } = Array.Empty<float>();
        public bool Label { get; set; }
    }

    // The latest closed investigation of each claim.
    private async Task<Dictionary<int, bool>> LabelsAsync(CancellationToken cancellationToken) =>
        (await _context.ClaimInvestigations.AsNoTracking()
            .Where(i => i.ClosedAt != null && i.Outcome != null)
            .Select(i => new { i.ClaimId, i.ClosedAt, i.Outcome })
            .ToListAsync(cancellationToken))
        .GroupBy(i => i.ClaimId)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.ClosedAt).First().Outcome == InvestigationOutcome.FraudConfirmed);

    public async Task<Status> StatusAsync(CancellationToken cancellationToken = default)
    {
        var labels = await LabelsAsync(cancellationToken);
        return new Status(labels.Count, labels.Count(l => l.Value), labels.Count(l => !l.Value), MinimumLabels, await LoadAsync(cancellationToken));
    }

    // Trains when there are enough labels; otherwise removes any older model. Returns the status.
    public async Task<Status> TrainAsync(CancellationToken cancellationToken = default)
    {
        var labels = await LabelsAsync(cancellationToken);
        var fraud = labels.Count(l => l.Value);
        var cleared = labels.Count - fraud;
        if (labels.Count < MinimumLabels || fraud < MinimumOfEach || cleared < MinimumOfEach)
        {
            await _storage.DeleteAsync(ModelPath, cancellationToken);
            await _storage.DeleteAsync(InfoPath, cancellationToken);
            return new Status(labels.Count, fraud, cleared, MinimumLabels, null);
        }

        var rows = ClaimFeatures.FillMissing(await ClaimFeatures.LoadAsync(_context, cancellationToken))
            .Where(r => labels.ContainsKey(r.ClaimId)).ToList();
        var n = ClaimFeatures.Names.Length;
        var means = Enumerable.Range(0, n).Select(f => rows.Average(r => r.Values[f])).ToArray();
        var spreads = Enumerable.Range(0, n).Select(f =>
        {
            var sd = Math.Sqrt(rows.Average(r => Math.Pow(r.Values[f] - means[f], 2)));
            return sd > 1e-9 ? sd : 1;
        }).ToArray();

        var ml = new MLContext(seed: 42);
        var examples = rows.Select(r => new Example
        {
            Features = Standardise(r.Values, means, spreads).Select(v => (float)v).ToArray(),
            Label = labels[r.ClaimId],
        }).ToList();
        var data = ml.Data.LoadFromEnumerable(examples);
        var trainer = ml.BinaryClassification.Trainers.LbfgsLogisticRegression(labelColumnName: "Label", featureColumnName: "Features");
        var accuracy = CrossValidatedAccuracy(ml, trainer, examples, Math.Min(5, Math.Min(fraud, cleared)));
        var model = trainer.Fit(data);
        var parameters = model.Model.SubModel;
        var info = new ModelInfo(DateTime.UtcNow, labels.Count, fraud, cleared, accuracy, means, spreads,
            parameters.Weights.Select(w => (double)w).ToArray(), parameters.Bias);

        using (var zip = new MemoryStream())
        {
            ml.Model.Save(model, data.Schema, zip);
            zip.Position = 0;
            await _storage.SaveAsync(zip, ModelPath, cancellationToken);
        }
        await _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, Json))), InfoPath, cancellationToken);
        return new Status(labels.Count, fraud, cleared, MinimumLabels, info);
    }

    public async Task<ModelInfo?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var stream = await _storage.OpenReadAsync(InfoPath, cancellationToken);
        if (stream is null) return null;
        try
        {
            return await JsonSerializer.DeserializeAsync<ModelInfo>(stream, Json, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // How likely this claim is to be like the confirmed fraud cases, and what pushed it most.
    public static ScoreResult Score(ModelInfo model, double[] features)
    {
        var z = Standardise(features, model.Means, model.Spreads);
        var effects = z.Select((v, i) => v * model.Weights[i]).ToArray();
        var probability = 1 / (1 + Math.Exp(-(effects.Sum() + model.Bias)));
        var contributions = effects.Select((e, i) => new Contribution(ClaimFeatures.Names[i], e))
            .Where(c => Math.Abs(c.Effect) > 0.05).OrderByDescending(c => Math.Abs(c.Effect)).ToList();
        return new ScoreResult(probability, contributions, model);
    }

    private sealed class Prediction
    {
        public bool PredictedLabel { get; set; }
    }

    // Stratified k-fold: each fold holds the same share of fraud and cleared claims, the model is
    // trained on the other folds and judged on this one. The accuracy is on claims it hadn't seen.
    private static double CrossValidatedAccuracy(MLContext ml, Microsoft.ML.Trainers.LbfgsLogisticRegressionBinaryTrainer trainer,
        List<Example> examples, int folds)
    {
        var fold = new Dictionary<Example, int>();
        foreach (var group in examples.GroupBy(e => e.Label))
        {
            var i = 0;
            foreach (var example in group) fold[example] = i++ % folds;
        }
        var correct = 0;
        for (var k = 0; k < folds; k++)
        {
            var train = examples.Where(e => fold[e] != k).ToList();
            var test = examples.Where(e => fold[e] == k).ToList();
            var model = trainer.Fit(ml.Data.LoadFromEnumerable(train));
            var predictions = ml.Data.CreateEnumerable<Prediction>(model.Transform(ml.Data.LoadFromEnumerable(test)), reuseRowObject: false);
            correct += predictions.Zip(test).Count(p => p.First.PredictedLabel == p.Second.Label);
        }
        return (double)correct / examples.Count;
    }

    private static double[] Standardise(double[] values, double[] means, double[] spreads) =>
        values.Select((v, i) => double.IsNaN(v) ? 0 : (v - means[i]) / spreads[i]).ToArray();
}
