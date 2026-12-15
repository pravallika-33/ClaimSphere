namespace ClaimSphere.Api.Services.Fraud;

// Isolation Forest (Liu, Ting & Zhou, 2008): an unsupervised anomaly detector. Each tree splits the
// claims on a random feature at a random value until every claim stands alone; an unusual claim
// gets isolated in few splits. The score is 2^(-average depth / expected depth): near 1 means very
// unusual, around 0.5 or below means ordinary. It needs no examples of fraud. A fixed seed keeps
// the result the same for the same claims.
public sealed class IsolationForest
{
    private readonly List<Node> _trees;
    private readonly int _sampleSize;

    private IsolationForest(List<Node> trees, int sampleSize)
    {
        _trees = trees;
        _sampleSize = sampleSize;
    }

    public static IsolationForest Fit(IReadOnlyList<double[]> rows, int trees = 200, int sampleSize = 256, int seed = 42)
    {
        if (rows.Count < 2) throw new ArgumentException("Need at least two rows.", nameof(rows));
        var random = new Random(seed);
        var size = Math.Min(sampleSize, rows.Count);
        var heightLimit = (int)Math.Ceiling(Math.Log2(size));
        var forest = new List<Node>(trees);
        for (var t = 0; t < trees; t++)
        {
            var sample = rows.OrderBy(_ => random.Next()).Take(size).ToList();
            forest.Add(Build(sample, 0, heightLimit, random));
        }
        return new IsolationForest(forest, size);
    }

    public double Score(double[] row)
    {
        var depth = _trees.Average(t => PathLength(t, row, 0));
        return Math.Pow(2, -depth / AveragePath(_sampleSize));
    }

    private sealed record Node(int Feature, double Split, Node? Left, Node? Right, int Size);

    private static Node Build(List<double[]> rows, int depth, int limit, Random random)
    {
        if (depth >= limit || rows.Count <= 1) return new Node(-1, 0, null, null, rows.Count);
        // Only features that still vary can split these rows.
        var features = Enumerable.Range(0, rows[0].Length).Where(f => rows.Max(r => r[f]) > rows.Min(r => r[f])).ToList();
        if (features.Count == 0) return new Node(-1, 0, null, null, rows.Count);
        var feature = features[random.Next(features.Count)];
        var min = rows.Min(r => r[feature]);
        var max = rows.Max(r => r[feature]);
        var split = min + random.NextDouble() * (max - min);
        return new Node(feature, split,
            Build(rows.Where(r => r[feature] < split).ToList(), depth + 1, limit, random),
            Build(rows.Where(r => r[feature] >= split).ToList(), depth + 1, limit, random),
            rows.Count);
    }

    private static double PathLength(Node node, double[] row, int depth)
    {
        if (node.Left is null || node.Right is null) return depth + AveragePath(node.Size);
        return PathLength(row[node.Feature] < node.Split ? node.Left : node.Right, row, depth + 1);
    }

    // The average depth of an unsuccessful search in a binary search tree of n items.
    private static double AveragePath(int n) =>
        n <= 1 ? 0 : n == 2 ? 1 : 2 * (Math.Log(n - 1) + 0.5772156649) - 2.0 * (n - 1) / n;
}
