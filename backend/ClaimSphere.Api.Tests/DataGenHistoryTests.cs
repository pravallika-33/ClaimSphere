using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Tests.Helpers;
using ClaimSphere.DataGen;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 8b: the generator's customers and policies follow the rules in docs/DASHBOARDS-AND-DATA-REQUIREMENTS.md and
// come out the same for the same seed.
public class DataGenHistoryTests
{
    private static readonly DateOnly UpTo = new(2026, 10, 28);

    private static async Task<(ApplicationDbContext Db, HistoryGenerator.Summary Summary)> Generate(int customers, int seed)
    {
        var db = TestDb.Create();
        TestSeed.Build(db);
        var run = new DataGenerationRun { Seed = seed, Customers = customers, UpToDate = UpTo };
        db.DataGenerationRuns.Add(run);
        db.SaveChanges();
        var summary = await new HistoryGenerator(db, new HistoryGenerator.Settings(customers, seed, UpTo)).GenerateAsync(run.Id);
        return (db, summary);
    }

    [Fact]
    public async Task The_same_seed_gives_the_same_customers_and_policies()
    {
        static async Task<List<string>> Book(int seed)
        {
            var (db, _) = await Generate(120, seed);
            using (db)
            {
                return await db.Policies.Where(p => p.GenerationRunId != null).Include(p => p.Customer).Include(p => p.Terms)
                    .OrderBy(p => p.Id)
                    .Select(p => $"{p.Customer.FirstName} {p.Customer.LastName} {p.ProductLine} {p.Status} {p.EffectiveDate} " +
                        string.Join(",", p.Terms.OrderBy(t => t.TermNumber).Select(t => t.WrittenPremium)))
                    .ToListAsync();
            }
        }

        var first = await Book(7);
        Assert.Equal(first, await Book(7));
        Assert.NotEqual(first, await Book(8));
    }

    [Fact]
    public async Task Every_policy_is_a_chain_of_yearly_terms_ending_as_its_status_says()
    {
        var (db, summary) = await Generate(300, 42);
        using var _ = db;
        var policies = await db.Policies.Where(p => p.GenerationRunId != null).Include(p => p.Terms).ToListAsync();
        var coverages = await db.PolicyCoverages.Where(c => c.Policy.GenerationRunId != null).ToListAsync();
        var offered = await db.CoverageDefinitions.ToListAsync();

        Assert.Equal(summary.Policies, policies.Count);
        Assert.Equal(300, summary.People + summary.Businesses);
        Assert.InRange(summary.Businesses, 30, 90);   // about 20%
        foreach (var policy in policies)
        {
            var terms = policy.Terms.OrderBy(t => t.TermNumber).ToList();
            Assert.Equal(TermType.New, terms[0].TermType);
            Assert.All(terms.Skip(1), t => Assert.Equal(TermType.Renewal, t.TermType));
            for (var i = 0; i < terms.Count; i++)
            {
                Assert.Equal(terms[i].EffectiveDate.AddYears(1).AddDays(-1), terms[i].ExpirationDate);
                if (i > 0)
                {
                    Assert.Equal(terms[i - 1].ExpirationDate.AddDays(1), terms[i].EffectiveDate);
                    Assert.True(terms[i].WrittenPremium >= terms[i - 1].WrittenPremium);   // renewals cost a little more
                }
            }
            Assert.True(terms[0].EffectiveDate >= HistoryGenerator.HistoryStart && terms[^1].EffectiveDate <= UpTo);
            Assert.Equal((terms[0].EffectiveDate, terms[^1].ExpirationDate), (policy.EffectiveDate, policy.ExpirationDate));

            var last = terms[^1];
            switch (policy.Status)
            {
                case PolicyStatus.Active: Assert.True(last.ExpirationDate >= UpTo); break;
                case PolicyStatus.Cancelled: Assert.InRange(policy.CancelledOn!.Value, last.EffectiveDate, last.ExpirationDate); break;
                default: Assert.True(last.ExpirationDate < UpTo); break;
            }
            Assert.Equal(policy.Status == PolicyStatus.Active, policy.IsActive);

            // Claims-made products keep the first term's start as the retroactive date.
            if (Products.IsClaimsMade(policy.ProductLine)) Assert.All(terms, t => Assert.Equal(terms[0].EffectiveDate, t.RetroactiveDate));
            else Assert.All(terms, t => Assert.Null(t.RetroactiveDate));

            // Each term has exactly the product's coverages.
            var expected = offered.Where(d => d.ProductLine == policy.ProductLine).Select(d => d.CoverageType).OrderBy(t => t);
            Assert.All(terms, t => Assert.Equal(expected, coverages.Where(c => c.PolicyTermId == t.Id).Select(c => c.CoverageType).OrderBy(x => x)));
        }

        // What is insured: cars on car policies, a home on property policies, the business on business policies.
        var withParts = await db.Policies.Where(p => p.GenerationRunId != null).Include(p => p.PolicyVehicles).Include(p => p.InsuredProperty)
            .Include(p => p.InsuredBusiness).ToListAsync();
        Assert.All(withParts, p =>
        {
            var family = Api.Services.BusinessNumbers.FamilyOf(p.ProductLine);
            Assert.Equal(p.ProductLine is ProductLine.Auto or ProductLine.CommercialAuto, p.PolicyVehicles.Count > 0);
            Assert.Equal(family == ProductFamily.Property, p.InsuredProperty is not null);
            Assert.Equal(p.ProductLine is not (ProductLine.Auto or ProductLine.Homeowners or ProductLine.Renters or ProductLine.Condo or ProductLine.DwellingFire),
                p.InsuredBusiness is not null);
        });
        Assert.Equal(await db.Vehicles.CountAsync(), (await db.Vehicles.Select(v => v.VIN).Distinct().CountAsync()));
    }
}
