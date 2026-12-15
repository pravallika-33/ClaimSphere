using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 6c: the main tables carry created and last-changed dates for Fabric's incremental copy, set on every save
// and kept out of the API; a claim records when it was first approved or denied.
public class CreatedAndChangedDatesTests
{
    private static DateTime Created(ApplicationDbContext context, object row) =>
        (DateTime)context.Entry(row).Property(ApplicationDbContext.CreatedAtColumn).CurrentValue!;

    private static DateTime Changed(ApplicationDbContext context, object row) =>
        (DateTime)context.Entry(row).Property(ApplicationDbContext.LastChangedAtColumn).CurrentValue!;

    private static Claim AddClaim(ApplicationDbContext context, TestSeed seed)
    {
        var claim = new Claim
        {
            ClaimNumber = "CL-DATES", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            IncidentDate = BusinessClock.Today.AddDays(-3), IncidentLocation = "1 Main St", IncidentDescription = "Dates.",
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    [Fact]
    public async Task A_new_row_gets_both_dates_and_a_change_moves_only_the_last_changed_one()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var before = DateTime.UtcNow;

        Assert.InRange(Created(context, seed.CustomerA), before.AddMinutes(-1), DateTime.UtcNow);
        var created = Created(context, seed.PolicyA);
        Assert.NotEqual(default, created);
        Assert.Equal(created, Changed(context, seed.PolicyA));
        Assert.NotEqual(default, Changed(context, seed.PolicyA.Terms.Single()));   // a term has its own CreatedAt already

        await Task.Delay(20);
        PolicyStatusRules.Cancel(seed.PolicyA, BusinessClock.Today, PolicyEndReason.CustomerRequest);
        await context.SaveChangesAsync();

        Assert.Equal(created, Created(context, seed.PolicyA));
        Assert.True(Changed(context, seed.PolicyA) > created);
    }

    [Fact]
    public async Task A_claim_and_its_details_are_dated_and_its_first_decision_is_recorded()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        Assert.NotEqual(default, Changed(context, claim));
        Assert.NotEqual(default, Created(context, claim.Auto!));
        Assert.Null(claim.DecidedAt);

        claim.Status = ClaimStatus.UnderReview;
        await context.SaveChangesAsync();
        Assert.Null(claim.DecidedAt);
        claim.Status = ClaimStatus.Approved;
        await context.SaveChangesAsync();
        var decided = Assert.IsType<DateTime>(claim.DecidedAt);

        // A later status change keeps the first decision date.
        claim.Status = ClaimStatus.SettlementInProgress;
        await context.SaveChangesAsync();
        Assert.Equal(decided, claim.DecidedAt);
    }

    [Fact]
    public async Task A_claim_added_already_decided_takes_its_decision_date_from_its_own_history()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var reported = new DateTime(2025, 3, 16, 14, 0, 0, DateTimeKind.Utc);
        var denied = new DateTime(2025, 4, 2, 9, 30, 0, DateTimeKind.Utc);
        var claim = new Claim
        {
            ClaimNumber = "CL-HIST", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            IncidentDate = new DateOnly(2025, 3, 14), IncidentLocation = "1 Main St", IncidentDescription = "History.",
            Status = ClaimStatus.Denied, CreatedAt = reported,
        };
        context.Claims.Add(claim);
        context.ClaimStatusHistory.AddRange(
            new ClaimStatusChange { Claim = claim, ToStatus = ClaimStatus.New, ChangedAt = reported },
            new ClaimStatusChange { Claim = claim, FromStatus = ClaimStatus.New, ToStatus = ClaimStatus.Denied, ChangedAt = denied });
        await context.SaveChangesAsync();

        Assert.Equal(denied, claim.DecidedAt);
        Assert.Equal(reported, claim.CreatedAt);
    }

    [Fact]
    public void The_dates_stay_out_of_what_the_api_sends()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var added = AddClaim(context, seed);
        added.DecidedAt = DateTime.UtcNow;

        var claim = JsonSerializer.Serialize(added, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles });
        var policy = JsonSerializer.Serialize(seed.PolicyA, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles });

        Assert.DoesNotContain("LastChangedAt", claim);
        Assert.DoesNotContain("DecidedAt", claim);
        Assert.DoesNotContain("LastChangedAt", policy);
    }
}
