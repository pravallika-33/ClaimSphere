using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Tests;

// Phase 1 policy terms: every policy starts in Term 1, whose coverage rows are its own, and every
// claim belongs to the term that covered its incident date.
public class PolicyTermTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private sealed class FakeDecoder : IVinDecoder
    {
        public Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default) =>
            Task.FromResult<DecodedVin?>(new DecodedVin(2023, "Toyota", "RAV4", "Sport Utility Vehicle", null, VehicleClass.Standard));
    }

    [Theory]
    [InlineData(2026, 1, 1, true)]     // first day
    [InlineData(2026, 12, 31, true)]   // last day
    [InlineData(2025, 12, 31, false)]
    [InlineData(2027, 1, 1, false)]
    public void A_term_covers_its_first_and_last_day(int year, int month, int day, bool covered)
    {
        var term = new PolicyTerm { EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31) };
        Assert.Equal(covered, term.Covers(new DateOnly(year, month, day)));
    }

    [Fact]
    public async Task An_issued_policy_starts_in_term_1_and_its_coverages_belong_to_it()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }),
            new TestNumberGenerator(), new FakeDecoder());

        var (policy, errors) = await service.IssueAsync(new IssuePolicyInput("Akanksh", "Reddy", new DateOnly(1998, 7, 12), Gender.Male,
            Today, Today.AddYears(1).AddDays(-1),
            new List<IssueCoverageInput> { new(CoverageType.Collision, true, Deductible: 500m, Limit: 50000m) },
            new List<IssueCarInput> { new("2T3RWRFV2PW000777", "NJ-RAV4", 30000m) }, "akanksh@test.com", State: "NJ"));

        Assert.Empty(errors);
        var term = Assert.Single(context.PolicyTerms.Where(t => t.PolicyId == policy!.Id));
        Assert.Equal((1, Today, Today.AddYears(1).AddDays(-1)), (term.TermNumber, term.EffectiveDate, term.ExpirationDate));
        var coverages = context.PolicyCoverages.Where(c => c.PolicyId == policy!.Id).ToList();
        Assert.Equal(5, coverages.Count);
        Assert.All(coverages, c => Assert.Equal(term.Id, c.PolicyTermId));
    }

    [Fact]
    public async Task A_submitted_claim_belongs_to_its_policys_term()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(new CreateClaimRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", 2000m, PoliceReportStatus.Available,
            OwnVehicleDamaged: true)));

        var term = context.PolicyTerms.Single(t => t.PolicyId == seed.PolicyA.Id);
        Assert.Equal(term.Id, claim.PolicyTermId);
        Assert.True(term.Covers(claim.IncidentDate));
    }

    [Fact]
    public async Task Every_seeded_claim_and_coverage_belongs_to_a_term_of_its_own_policy()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        var terms = await context.PolicyTerms.ToListAsync();
        // One term per policy, except the stage 5 examples (GL01 renewed twice, WC01 once).
        Assert.Equal(await context.Policies.CountAsync() + 3, terms.Count);
        foreach (var group in terms.GroupBy(t => t.PolicyId))
        {
            Assert.Equal(Enumerable.Range(1, group.Count()), group.Select(t => t.TermNumber).Order());
        }

        foreach (var claim in await context.Claims.ToListAsync())
        {
            var term = terms.Single(t => t.Id == claim.PolicyTermId);
            Assert.Equal(claim.PolicyId, term.PolicyId);
            Assert.True(term.Covers(claim.IncidentDate), $"{claim.ClaimNumber} is outside its term");
        }
        foreach (var coverage in await context.PolicyCoverages.ToListAsync())
        {
            Assert.Equal(coverage.PolicyId, terms.Single(t => t.Id == coverage.PolicyTermId).PolicyId);
        }
    }
}
