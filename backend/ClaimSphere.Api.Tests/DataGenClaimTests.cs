using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using ClaimSphere.DataGen;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 8c: generated claims tell a consistent story (status history, money record, dates) and the run is finished
// like a real insurer's book: numbers in date order, adjusters from the workload holding every claim, a few logins.
public class DataGenClaimTests
{
    private static readonly DateOnly UpTo = new(2026, 10, 28);

    private static async Task<(ApplicationDbContext Db, RunFinisher.Report Report, int RunId)> Generate(int customers)
    {
        var db = TestDb.Create();
        TestSeed.Build(db);
        foreach (var role in new[] { "Customer", "Adjuster", "Admin" }) db.Roles.Add(new IdentityRole<int>(role) { NormalizedName = role.ToUpperInvariant() });
        var run = new DataGenerationRun { Seed = 42, Customers = customers, UpToDate = UpTo };
        db.DataGenerationRuns.Add(run);
        db.SaveChanges();
        await new HistoryGenerator(db, new HistoryGenerator.Settings(customers, 42, UpTo)).GenerateAsync(run.Id);
        var report = await RunFinisher.FinishAsync(db, new TestNumberGenerator(), Logins.Manager(db), run.Id, 42, UpTo);
        return (db, report, run.Id);
    }

    [Fact]
    public async Task Each_claims_history_and_money_record_agree_and_stay_within_its_policy()
    {
        var (db, _, runId) = await Generate(600);
        using var _ = db;
        var claims = await db.Claims.Where(c => c.GenerationRunId == runId).Include(c => c.Policy).Include(c => c.PolicyTerm).ToListAsync();
        var history = (await db.ClaimStatusHistory.ToListAsync()).ToLookup(h => h.ClaimId);
        var money = (await db.ClaimTransactions.ToListAsync()).ToLookup(m => m.ClaimId);
        Assert.InRange(claims.Count, 100, 600);

        foreach (var claim in claims)
        {
            // Within its term, before any cancellation, reported by the run's date.
            Assert.InRange(claim.IncidentDate, claim.PolicyTerm.EffectiveDate, claim.PolicyTerm.ExpirationDate);
            if (claim.Policy.CancelledOn is { } cancelled) Assert.True(claim.IncidentDate < cancelled);
            Assert.InRange(BusinessClock.DateOn(claim.CreatedAt), claim.IncidentDate, UpTo);

            // The status history starts at New and ends at the claim's status; the decision date is the first decision.
            var steps = history[claim.Id].OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).ToList();
            Assert.Equal(ClaimStatus.New, steps[0].ToStatus);
            Assert.Equal(claim.Status, steps[^1].ToStatus);
            Assert.Equal(steps.FirstOrDefault(s => s.ToStatus is ClaimStatus.Approved or ClaimStatus.Denied)?.ChangedAt, claim.DecidedAt);
            Assert.Equal(claim.Status == ClaimStatus.Closed, claim.ClosedAt is not null);

            // The money record: never paid more than set aside; nothing left when closed or denied; nothing paid when denied.
            var rows = money[claim.Id].ToList();
            Assert.All(rows, r => Assert.True(r.EffectiveDate <= UpTo));
            foreach (var pot in rows.GroupBy(r => r.ReserveBucket))
            {
                var reserved = pot.Where(r => r.TransactionType is TransactionType.ReserveSet or TransactionType.ReserveChange).Sum(r => r.Amount);
                var paid = pot.Where(r => r.TransactionType == TransactionType.Payment).Sum(r => r.Amount);
                Assert.True(paid <= reserved + 0.01m, $"{claim.ClaimNumber} {pot.Key}: paid {paid} > reserved {reserved}");
                if (claim.Status is ClaimStatus.Closed or ClaimStatus.Denied) Assert.Equal(reserved, paid);
            }
            if (claim.Status == ClaimStatus.Denied) Assert.DoesNotContain(rows, r => r.TransactionType == TransactionType.Payment);
        }
    }

    [Fact]
    public async Task The_run_is_numbered_in_date_order_with_adjusters_from_the_workload_and_logins()
    {
        var (db, report, runId) = await Generate(400);
        using var _ = db;

        var claims = await db.Claims.Where(c => c.GenerationRunId == runId).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync();
        Assert.Equal(claims.Select(c => int.Parse(c.ClaimNumber[2..])).Order(), claims.Select(c => int.Parse(c.ClaimNumber[2..])));
        Assert.DoesNotContain(await db.Policies.Select(p => p.PolicyNumber).ToListAsync(), n => n.StartsWith("TMP"));

        // Every generated claim is held by a generated adjuster of its family; the demo adjuster holds none of them.
        var adjusters = await db.Employees.Where(e => e.GenerationRunId == runId).Include(e => e.Specialties).ToListAsync();
        Assert.Equal(report.Adjusters.Values.Sum(), adjusters.Count);
        Assert.All(report.Adjusters.Values, n => Assert.True(n >= 1));
        var policies = await db.Policies.ToDictionaryAsync(p => p.Id);
        Assert.All(claims, c =>
        {
            var holder = Assert.Single(adjusters, a => a.Id == c.AssignedEmployeeId);
            Assert.Equal(BusinessNumbers.FamilyOf(policies[c.PolicyId].ProductLine), holder.Specialties.Single().Family);
        });

        // Logins: every generated adjuster, and up to five customers who stop waiting for sign-up.
        var users = await db.Users.ToListAsync();
        Assert.All(adjusters, a => Assert.Contains(users, u => u.EmployeeId == a.Id));
        var customerLogins = report.Logins.Where(l => !l.Kind.StartsWith("Adjuster")).ToList();
        Assert.InRange(customerLogins.Count, 3, 5);
        Assert.All(customerLogins, l => Assert.Contains(users, u => u.Email == l.Email && u.CustomerId != null));
        Assert.Equal(customerLogins.Count, await db.Customers.CountAsync(c => c.GenerationRunId == runId && !c.AwaitingSignUp));
    }
}
