namespace ClaimSphere.DataGen;

// The generator's random choices, all from one seed: the same seed gives the same data.
public sealed class Dice
{
    private readonly Random _random;

    public Dice(int seed) => _random = new Random(seed);

    public double Next() => _random.NextDouble();
    public bool Chance(double probability) => _random.NextDouble() < probability;
    public int Between(int min, int max) => _random.Next(min, max + 1);
    public decimal Between(decimal min, decimal max) => min + (max - min) * (decimal)_random.NextDouble();
    public T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];
    public DateOnly Day(DateOnly from, DateOnly to) => from.AddDays(_random.Next(to.DayNumber - from.DayNumber + 1));

    // One of several options, each with its weight: Weighted(("Auto", 60), ("Home", 40)).
    public T Weighted<T>(params (T Item, double Weight)[] options)
    {
        var roll = _random.NextDouble() * options.Sum(o => o.Weight);
        foreach (var (item, weight) in options)
        {
            if ((roll -= weight) < 0) return item;
        }
        return options[^1].Item;
    }

    // Rounded to a neat amount (premiums to $10, limits to $1,000).
    public static decimal Round(decimal amount, decimal step) => Math.Round(amount / step) * step;
}
