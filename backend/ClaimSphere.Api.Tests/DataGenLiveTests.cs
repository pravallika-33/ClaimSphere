using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Streaming;
using ClaimSphere.Api.Tests.Helpers;
using ClaimSphere.DataGen;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 10b: `datagen live` reports new claims and moves only its own claims forward, one step per save, with the
// status history, money record and live events the app itself would write; `remove` undoes a session exactly.
public class DataGenLiveTests
{
    private sealed record World(ApplicationDbContext History, ApplicationDbContext Live, LiveMode Mode, int LiveRun) : IDisposable
    {
        public void Dispose()
        {
            History.Dispose();
            Live.Dispose();
        }
    }

    // A generated history up to today (so policies are in force), then a live session on the same database whose
    // saves go through the outbox interceptor, as `datagen live` sets them up.
    private static async Task<World> Start(int seed = 7)
    {
        var root = new InMemoryDatabaseRoot();
        var name = Guid.NewGuid().ToString();
        var history = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name, root).Options);
        history.Database.EnsureCreated();
        TestSeed.Build(history);
        foreach (var role in new[] { "Customer", "Adjuster", "Admin" }) history.Roles.Add(new IdentityRole<int>(role) { NormalizedName = role.ToUpperInvariant() });
        var today = BusinessClock.Today;
        var run = new DataGenerationRun { Seed = 42, Customers = 400, UpToDate = today };
        history.DataGenerationRuns.Add(run);
        history.SaveChanges();
        await new HistoryGenerator(history, new HistoryGenerator.Settings(400, 42, today)).GenerateAsync(run.Id);
        await RunFinisher.FinishAsync(history, new TestNumberGenerator(), Logins.Manager(history), run.Id, 42, today);

        var live = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(name, root).AddInterceptors(new OutboxInterceptor()).Options);
        // Live numbers continue after the history's (the test generator counts from 1 per instance).
        var numbers = new TestNumberGenerator();
        var used = await live.Claims.CountAsync();
        for (var i = 0; i < used; i++) await numbers.NextClaimNumberAsync();
        var mode = new LiveMode(live, numbers, new LiveMode.Settings(seed, TimeSpan.Zero));
        var liveRun = await mode.StartAsync();
        return new World(history, live, mode, liveRun);
    }

    private static List<JsonElement> Events(ApplicationDbContext db, string type) =>
        db.OutboxEvents.Where(e => e.EventType == type).AsEnumerable().Select(e => JsonDocument.Parse(e.Content).RootElement).ToList();

    [Fact]
    public async Task Live_claims_are_reported_and_moved_forward_like_app_claims_with_their_events()
    {
        using var world = await Start();
        var db = world.Live;
        var before = await db.Claims.Where(c => c.GenerationRunId != world.LiveRun)
            .Select(c => new { c.Id, c.Status, c.AssignedEmployeeId }).ToListAsync();
        var moneyBefore = await db.ClaimTransactions.CountAsync();
        var historyBefore = await db.ClaimStatusHistory.CountAsync();

        for (var i = 0; i < 150; i++) await world.Mode.StepAsync();
        db.ChangeTracker.Clear();

        var claims = await db.Claims.Where(c => c.GenerationRunId == world.LiveRun).Include(c => c.Policy).ToListAsync();
        Assert.InRange(claims.Count, 30, 120);
        Assert.Contains(claims, c => c.Status == ClaimStatus.Closed);
        Assert.Contains(claims, c => c.Status == ClaimStatus.Denied);
        Assert.Contains(claims, c => c.Status is ClaimStatus.New or ClaimStatus.UnderReview or ClaimStatus.Approved or ClaimStatus.SettlementInProgress);

        var steps = (await db.ClaimStatusHistory.ToListAsync()).ToLookup(h => h.ClaimId);
        var money = (await db.ClaimTransactions.ToListAsync()).ToLookup(m => m.ClaimId);
        var adjusters = await db.Employees.Where(e => e.GenerationRunId != null).Include(e => e.Specialties).ToDictionaryAsync(e => e.Id);
        var today = BusinessClock.Today;
        foreach (var claim in claims)
        {
            Assert.StartsWith("CL", claim.ClaimNumber);
            Assert.InRange(claim.IncidentDate, today.AddDays(-30), today);

            // Held by a generated adjuster of its family.
            var adjuster = adjusters[Assert.IsType<int>(claim.AssignedEmployeeId)];
            Assert.Contains(adjuster.Specialties, s => s.Family == BusinessNumbers.FamilyOf(claim.Policy.ProductLine));

            // Its history starts at New and ends at its status, one step at a time; decided and closed dates agree.
            var history = steps[claim.Id].OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).ToList();
            Assert.Equal(ClaimStatus.New, history[0].ToStatus);
            Assert.Equal(claim.Status, history[^1].ToStatus);
            Assert.All(history.Skip(1), h => Assert.NotNull(h.FromStatus));
            Assert.Equal(history.Any(h => h.ToStatus is ClaimStatus.Approved or ClaimStatus.Denied), claim.DecidedAt is not null);
            Assert.Equal(claim.Status == ClaimStatus.Closed, claim.ClosedAt is not null);

            // Money: never more paid than set aside; nothing left once closed or denied; nothing paid when denied.
            var rows = money[claim.Id].ToList();
            Assert.NotEmpty(rows);
            Assert.All(rows, r => Assert.False(r.IsReconstructed));
            foreach (var pot in rows.GroupBy(r => r.ReserveBucket))
            {
                var reserved = pot.Where(r => r.TransactionType is TransactionType.ReserveSet or TransactionType.ReserveChange).Sum(r => r.Amount);
                var paid = pot.Where(r => r.TransactionType == TransactionType.Payment).Sum(r => r.Amount);
                Assert.True(paid <= reserved, $"{claim.ClaimNumber} {pot.Key}: paid {paid} > reserved {reserved}");
                if (claim.Status is ClaimStatus.Closed or ClaimStatus.Denied) Assert.Equal(reserved, paid);
            }
            if (claim.Status == ClaimStatus.Denied) Assert.DoesNotContain(rows, r => r.TransactionType == TransactionType.Payment);
        }

        // One "claim reported" event per live claim; payments and status changes have theirs too.
        Assert.Equal(claims.Count, Events(db, OutboxInterceptor.ClaimReported).Count);
        var paidRows = claims.SelectMany(c => money[c.Id]).Where(r => r.TransactionType == TransactionType.Payment).ToList();
        Assert.Equal(paidRows.Sum(r => r.Amount), Events(db, OutboxInterceptor.PaymentMade).Sum(e => e.GetProperty("amount").GetDecimal()));
        Assert.Equal(claims.Sum(c => steps[c.Id].Count() - 1), Events(db, OutboxInterceptor.ClaimStatusChanged).Count);

        // Nothing else moved: every other claim kept its status and adjuster, and gained no history or money rows.
        var after = await db.Claims.Where(c => c.GenerationRunId != world.LiveRun)
            .Select(c => new { c.Id, c.Status, c.AssignedEmployeeId }).ToListAsync();
        Assert.Equal(before.OrderBy(c => c.Id), after.OrderBy(c => c.Id));
        Assert.Equal(moneyBefore, await db.ClaimTransactions.CountAsync(t => t.Claim.GenerationRunId != world.LiveRun));
        Assert.Equal(historyBefore, await db.ClaimStatusHistory.CountAsync(h => h.Claim.GenerationRunId != world.LiveRun));
    }

    [Fact]
    public async Task A_live_session_is_listed_as_live_and_removed_exactly()
    {
        using var world = await Start(seed: 11);
        var db = world.Live;
        for (var i = 0; i < 40; i++) await world.Mode.StepAsync();
        db.ChangeTracker.Clear();

        Assert.True(LiveMode.IsLiveRun(await db.DataGenerationRuns.SingleAsync(r => r.Id == world.LiveRun)));
        Assert.False(LiveMode.IsLiveRun(await db.DataGenerationRuns.SingleAsync(r => r.Id != world.LiveRun)));
        var liveClaims = await db.Claims.Where(c => c.GenerationRunId == world.LiveRun).Select(c => c.Id).ToListAsync();
        Assert.NotEmpty(liveClaims);
        var otherClaims = await db.Claims.CountAsync(c => c.GenerationRunId != world.LiveRun);
        var policies = await db.Policies.CountAsync();

        // One event already sent (it's in Fabric and stays), and an unsent one about a claim that isn't removed.
        var sent = await db.OutboxEvents.OrderBy(e => e.Id).FirstAsync();
        sent.SentAt = DateTime.UtcNow;
        var other = new OutboxEvent
        {
            EventType = OutboxInterceptor.ClaimReported, CreatedAt = DateTime.UtcNow,
            Content = """{"eventType":"claim_reported","claimNumber":"CL-OTHER","policyNumber":"PA01","product":"Personal Auto"}""",
        };
        db.OutboxEvents.Add(other);
        await db.SaveChangesAsync();
        var unsentBefore = await db.OutboxEvents.CountAsync(e => e.SentAt == null);
        Assert.True(unsentBefore > 1);

        var report = await GenerationRemover.RemoveAsync(db, world.LiveRun);
        db.ChangeTracker.Clear();

        // Unsent events about the session are gone, so the Live dashboard never shows a removed claim.
        Assert.Equal(unsentBefore - 1, report.Removed["OutboxEvents (not sent)"]);
        Assert.Equal(new[] { other.Id }, await db.OutboxEvents.Where(e => e.SentAt == null).Select(e => e.Id).ToListAsync());
        Assert.True(await db.OutboxEvents.AnyAsync(e => e.Id == sent.Id));

        Assert.False(await db.Claims.AnyAsync(c => liveClaims.Contains(c.Id)));
        Assert.False(await db.ClaimTransactions.AnyAsync(t => liveClaims.Contains(t.ClaimId)));
        Assert.False(await db.ClaimStatusHistory.AnyAsync(h => liveClaims.Contains(h.ClaimId)));
        Assert.False(await db.DataGenerationRuns.AnyAsync(r => r.Id == world.LiveRun));
        Assert.Equal(otherClaims, await db.Claims.CountAsync());
        Assert.Equal(policies, await db.Policies.CountAsync());
    }

    [Fact]
    public async Task Without_live_claims_to_move_it_reports_new_ones_and_never_writes_events_for_the_history()
    {
        using var world = await Start(seed: 3);
        // The history was written without the interceptor: no events, as `generate` writes none.
        Assert.Empty(world.History.OutboxEvents);

        var line = await world.Mode.StepAsync();
        Assert.Contains("reported", line);
        Assert.Single(Events(world.Live, OutboxInterceptor.ClaimReported));
    }
}
