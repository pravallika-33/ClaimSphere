using ClaimSphere.Api.Models;
using ClaimSphere.Api.Tests.Helpers;
using ClaimSphere.DataGen;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 8a: `datagen remove` deletes one generation run's rows and everything hanging off them (also what was
// added in the app since), and leaves every other row as it was.
public class DataGenRemoveTests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1);

    private static Claim AddClaim(Api.Data.ApplicationDbContext context, Policy policy, Customer customer, Department department, string number, int? run = null)
    {
        var claim = new Claim
        {
            ClaimNumber = number, Policy = policy, PolicyTermId = policy.Terms.Single().Id, Customer = customer, Department = department,
            IncidentDate = Jan1.AddDays(30), IncidentTypeLabel = "Collision", IncidentLocation = "1 Main St", IncidentDescription = number,
            CreatedAt = new DateTime(2026, 2, 1, 16, 0, 0, DateTimeKind.Utc), Status = ClaimStatus.UnderReview, GenerationRunId = run,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    [Fact]
    public async Task Remove_deletes_a_runs_rows_and_what_hangs_off_them_and_nothing_else()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var demoClaim = AddClaim(context, seed.PolicyA, seed.CustomerA, seed.Department, "CL-DEMO");

        var run = new DataGenerationRun { Seed = 42, Customers = 1, UpToDate = new DateOnly(2026, 10, 28) };
        context.DataGenerationRuns.Add(run);
        context.SaveChanges();

        // One generated customer with a business policy and a lawsuit; one generated adjuster with a login.
        var customer = new Customer { FirstName = "Gen", LastName = "Erated", Email = "gen@example.com", AwaitingSignUp = true, GenerationRunId = run.Id };
        var policy = new Policy
        {
            PolicyNumber = "GL-GEN1", ProductLine = ProductLine.GeneralLiability, Customer = customer, State = "NJ", EffectiveDate = Jan1,
            ExpirationDate = Jan1.AddYears(1).AddDays(-1), GenerationRunId = run.Id,
            Terms = { new PolicyTerm { TermNumber = 1, EffectiveDate = Jan1, ExpirationDate = Jan1.AddYears(1).AddDays(-1), WrittenPremium = 4700m } },
            InsuredBusiness = new InsuredBusiness { LegalName = "Gen Bistro LLC", Industry = "Restaurant" },
        };
        context.Policies.Add(policy);
        context.SaveChanges();
        var coverage = new PolicyCoverage { Policy = policy, PolicyTerm = policy.Terms.Single(), CoverageType = CoverageType.BodilyInjuryAndPropertyDamage, IsIncluded = true, Limit = 1_000_000m };
        context.PolicyCoverages.Add(coverage);
        var adjuster = new Employee
        {
            FirstName = "Maya", LastName = "Gen", Email = "maya.gen@test.com", Role = EmployeeRole.Adjuster, Department = seed.Department,
            DailyCapacity = 10, GenerationRunId = run.Id, Specialties = { new EmployeeSpecialty { Family = ProductFamily.Liability } },
        };
        context.Employees.Add(adjuster);
        context.SaveChanges();
        context.Users.Add(new AppUser { UserName = "maya.gen@test.com", Email = "maya.gen@test.com", EmployeeId = adjuster.Id });
        context.Users.Add(new AppUser { UserName = "gen@example.com", Email = "gen@example.com", CustomerId = customer.Id });

        var lawsuit = AddClaim(context, policy, customer, seed.Department, "CL-GEN1", run.Id);
        lawsuit.ThirdPartyClaimant = new ThirdPartyClaimant { Name = "Ana Ruiz", DemandAmount = 45000m };
        lawsuit.AssignedEmployeeId = adjuster.Id;
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = lawsuit, PolicyCoverage = coverage });
        context.ClaimTransactions.Add(new ClaimTransaction { Claim = lawsuit, TransactionType = TransactionType.ReserveSet, ReserveBucket = ReserveBucket.Loss, Amount = 15000m, EffectiveDate = Jan1.AddDays(32), Reason = "gen" });
        // Added in the app afterwards: a note by a demo adjuster on the generated claim; a demo claim given to the generated adjuster.
        context.ClaimNotes.Add(new ClaimNote { Claim = lawsuit, EmployeeId = seed.Adjuster.Id, Text = "Called the claimant." });
        demoClaim.AssignedEmployeeId = adjuster.Id;
        context.SaveChanges();

        var before = (Customers: 2, Policies: 2, Employees: 1);
        var report = await GenerationRemover.RemoveAsync(context, run.Id);

        Assert.Equal(before.Customers, await context.Customers.CountAsync());
        Assert.Equal(before.Policies, await context.Policies.CountAsync());
        Assert.Equal(new[] { "Ada" }, await context.Employees.Select(e => e.FirstName).ToListAsync());
        Assert.Equal(new[] { "CL-DEMO" }, await context.Claims.Select(c => c.ClaimNumber).ToListAsync());
        Assert.Empty(await context.ClaimNotes.ToListAsync());
        Assert.Empty(await context.ThirdPartyClaimants.ToListAsync());
        Assert.Empty(await context.ClaimTransactions.ToListAsync());
        Assert.Empty(await context.InsuredBusinesses.ToListAsync());
        Assert.DoesNotContain(await context.PolicyCoverages.ToListAsync(), c => c.PolicyId == policy.Id);
        Assert.Empty(await context.Users.Where(u => u.EmployeeId == adjuster.Id || u.CustomerId == customer.Id).ToListAsync());
        Assert.Empty(await context.DataGenerationRuns.ToListAsync());

        // The demo claim the generated adjuster held is back in the unassigned queue.
        Assert.Null((await context.Claims.SingleAsync(c => c.ClaimNumber == "CL-DEMO")).AssignedEmployeeId);
        Assert.Equal((1, 0), (report.ClaimsUnassigned, report.AdjustersKept.Count));
        Assert.Equal(1, report.Removed["Claims"]);
    }
}
