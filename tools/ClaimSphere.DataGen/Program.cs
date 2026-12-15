using ClaimSphere.Api.Data;
using ClaimSphere.DataGen;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

// Stage 8: the data generator (docs/DASHBOARDS-AND-DATA-REQUIREMENTS.md is its brief).
//   datagen runs                                   the generation runs in the database
//   datagen generate --customers 2000 --seed 42    write ~5 years of history (stage 8b, 8c)
//   datagen remove --run 3                         delete one run's rows, and nothing else
//   datagen live --per-minute 10 [--minutes 30]    new claims and their next steps as they happen (stage 10)
// The database comes from DATAGEN_CONNECTION (or --connection). Azure SQL needs --azure as well, and the everyday
// ClaimSphere database is refused: practice on a copy first.

var options = Options.Parse(args);
if (options.Command is null || options.Help)
{
    Console.WriteLine("""
        datagen runs | generate --customers N [--seed S] [--up-to yyyy-MM-dd] | remove --run N
               | live [--per-minute 10] [--minutes M] [--seed S]
          DATAGEN_CONNECTION (or --connection "...")  the database to write to
          --azure                                      required when that database is Azure SQL
        """);
    return options.Help ? 0 : 1;
}

var connectionString = options.Connection ?? Environment.GetEnvironmentVariable("DATAGEN_CONNECTION");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Set DATAGEN_CONNECTION (or pass --connection) to the database to use.");
    return 1;
}
var target = new SqlConnectionStringBuilder(connectionString);
var where = $"{target.InitialCatalog} on {target.DataSource}";
if (target.DataSource.Contains("database.windows.net", StringComparison.OrdinalIgnoreCase) && !options.Azure)
{
    Console.Error.WriteLine($"{where} is Azure SQL. Add --azure if that is really the target (after a backup).");
    return 1;
}
if (string.Equals(target.InitialCatalog, "ClaimSphere", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("The everyday ClaimSphere database is not a target. Use a practice copy or the demo database.");
    return 1;
}

var dbBuilder = new DbContextOptionsBuilder<ApplicationDbContext>()
    // Long commands allowed (5 minutes): big batches, and Azure SQL Basic is slow at bulk writes.
    .UseSqlServer(connectionString, sql => sql.CommandTimeout(300)
        .EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null));
// Only `live` writes live events (to OutboxEvents, which the app's sender sends): it plays out things happening now.
// The history from `generate` happened in the past, so it writes none.
if (options.Command == "live") dbBuilder.AddInterceptors(new ClaimSphere.Api.Services.Streaming.OutboxInterceptor());
var dbOptions = dbBuilder.Options;
await using var db = new ApplicationDbContext(dbOptions);
Console.WriteLine($"Database: {where}");

switch (options.Command)
{
    case "runs":
        var runs = await db.DataGenerationRuns.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        if (runs.Count == 0) Console.WriteLine("No generation runs.");
        foreach (var run in runs)
        {
            var customers = await db.Customers.CountAsync(c => c.GenerationRunId == run.Id);
            var policies = await db.Policies.CountAsync(p => p.GenerationRunId == run.Id);
            var claims = await db.Claims.CountAsync(c => c.GenerationRunId == run.Id);
            if (LiveMode.IsLiveRun(run))
            {
                Console.WriteLine($"Run {run.Id}: live session, seed {run.Seed}, started {run.StartedAt:yyyy-MM-dd HH:mm} UTC" +
                    $"{(run.FinishedAt is { } ended ? $", ended {ended:HH:mm}" : "")} — {claims} claims");
                continue;
            }
            Console.WriteLine($"Run {run.Id}: seed {run.Seed}, {run.Customers} customers asked, history up to {run.UpToDate:yyyy-MM-dd}, " +
                $"started {run.StartedAt:yyyy-MM-dd HH:mm} UTC{(run.FinishedAt is null ? " (not finished)" : "")} — " +
                $"{customers} customers, {policies} policies, {claims} claims");
        }
        return 0;

    case "remove":
        if (options.Run is not { } runId || !await db.DataGenerationRuns.AnyAsync(r => r.Id == runId))
        {
            Console.Error.WriteLine("Give an existing run: --run N (see `datagen runs`).");
            return 1;
        }
        var report = await GenerationRemover.RemoveAsync(db, runId);
        foreach (var (table, count) in report.Removed.OrderBy(r => r.Key)) Console.WriteLine($"  {table}: {count} removed");
        if (report.ClaimsUnassigned > 0) Console.WriteLine($"  {report.ClaimsUnassigned} demo claims went back to the unassigned queue.");
        if (report.AdjustersKept.Count > 0)
            Console.WriteLine($"  Kept but deactivated (their names are on demo work): {string.Join(", ", report.AdjustersKept)}. The run stays listed.");
        Console.WriteLine($"Run {runId} removed.");
        return 0;

    case "generate":
    {
        if (options.Customers < 1)
        {
            Console.Error.WriteLine("Give the number of customers: --customers N (at least 1).");
            return 1;
        }
        var upTo = options.UpTo ?? ClaimSphere.Api.Services.BusinessClock.Today;
        var run = new ClaimSphere.Api.Models.DataGenerationRun { Seed = options.Seed, Customers = options.Customers, UpToDate = upTo };
        db.DataGenerationRuns.Add(run);
        await db.SaveChangesAsync();
        Console.WriteLine($"Run {run.Id}: {options.Customers} customers, seed {options.Seed}, history {HistoryGenerator.HistoryStart:yyyy-MM-dd} to {upTo:yyyy-MM-dd}");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var generator = new HistoryGenerator(db, new HistoryGenerator.Settings(options.Customers, options.Seed, upTo));
        var result = await generator.GenerateAsync(run.Id, line => Console.WriteLine($"  {line} ({clock.Elapsed:mm\\:ss})"));
        Console.WriteLine($"Written in {clock.Elapsed:mm\\:ss}: {result.People} people, {result.Businesses} businesses; {result.Policies} policies " +
            $"({result.ActivePolicies} active, {result.Cancelled} cancelled, {result.NotRenewed} not renewed, {result.Expired} expired), " +
            $"{result.Terms} terms, {result.Vehicles} vehicles, {result.Homes} homes, {result.Claims} claims.");
        foreach (var (product, count) in result.ByProduct.OrderByDescending(p => p.Value)) Console.WriteLine($"  {product}: {count}");

        var finished = await RunFinisher.FinishAsync(db, new ClaimSphere.Api.Services.SqlNumberGenerator(db), Logins.Manager(db), run.Id, options.Seed, upTo,
            line => Console.WriteLine($"  {line} ({clock.Elapsed:mm\\:ss})"));
        run.FinishedAt = DateTime.UtcNow;
        db.DataGenerationRuns.Update(run);
        await db.SaveChangesAsync();
        Console.WriteLine($"Done in {clock.Elapsed:mm\\:ss}. {finished.OpenClaims} claims open today. Adjusters: " +
            string.Join(", ", finished.Adjusters.Select(a => $"{a.Value} {RunFinisher.FamilyName(a.Key)}")) + ".");
        Console.WriteLine($"Logins (password {RunFinisher.Password}):");
        foreach (var login in finished.Logins) Console.WriteLine($"  {login.Kind,-30} {login.Name,-22} {login.Email}");
        return 0;
    }

    case "live":
    {
        if (options.PerMinute is <= 0 or > 600)
        {
            Console.Error.WriteLine("--per-minute must be more than 0 and at most 600.");
            return 1;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;   // finish the current step, then stop
            stop.Cancel();
        };
        var seed = options.SeedGiven ? options.Seed : Environment.TickCount & int.MaxValue;
        var live = new LiveMode(db, new ClaimSphere.Api.Services.SqlNumberGenerator(db),
            new LiveMode.Settings(seed, TimeSpan.FromSeconds(30)));
        var liveRun = await live.StartAsync();
        Console.WriteLine($"Live session = run {liveRun} (seed {seed}), {options.PerMinute:0.#} things a minute" +
            (options.Minutes is { } m ? $" for {m} minutes" : "") + ". Ctrl+C stops. Undo with: datagen remove --run " + liveRun);
        Console.WriteLine("Events wait in OutboxEvents until the app's sender (Streaming:Enabled) sends them.");
        var steps = await live.RunAsync(options.PerMinute, options.Minutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
            Console.WriteLine, stop.Token);
        var finishedRun = await db.DataGenerationRuns.FirstAsync(r => r.Id == liveRun);
        finishedRun.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Console.WriteLine($"Stopped after {steps} steps. Run {liveRun}.");
        return 0;
    }

    default:
        Console.Error.WriteLine($"Unknown command \"{options.Command}\". Try --help.");
        return 1;
}

internal sealed record Options(string? Command, string? Connection, bool Azure, int? Run, int Customers, int Seed, DateOnly? UpTo, bool Help,
    bool SeedGiven = false, double PerMinute = 10, int? Minutes = null)
{
    public static Options Parse(string[] args)
    {
        string? Value(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        int? Number(string name) => int.TryParse(Value(name), out var n) ? n : null;
        var command = args.FirstOrDefault(a => !a.StartsWith('-'));
        return new Options(command, Value("--connection"), args.Contains("--azure"), Number("--run"),
            Number("--customers") ?? 2000, Number("--seed") ?? 42, DateOnly.TryParse(Value("--up-to"), out var upTo) ? upTo : null,
            args.Contains("--help") || args.Contains("-h"),
            SeedGiven: Number("--seed") is not null,
            PerMinute: double.TryParse(Value("--per-minute"), System.Globalization.CultureInfo.InvariantCulture, out var pace) ? pace : 10,
            Minutes: Number("--minutes"));
    }
}
