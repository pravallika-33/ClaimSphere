using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Phase 2 (Refer_Doc/ClaimSphere_01_Policy_Vehicle_Coverage_Rules.md §9-§10, §17 "Mixed
// Incidents"): incident facts are recorded independently of coverage ownership, mapped to
// coverage components, and a missing coverage never erases a reported fact.
public class IncidentFactsTests
{
    private static readonly IncidentFacts OwnDamageOnly = new(true, false, false, false);

    [Theory]
    [InlineData(IncidentType.CollisionWithVehicleOrObject, CoverageType.Collision)]
    [InlineData(IncidentType.Theft, CoverageType.Comprehensive)]
    [InlineData(IncidentType.WeatherOrNaturalEvent, CoverageType.Comprehensive)]
    [InlineData(IncidentType.Vandalism, CoverageType.Comprehensive)]
    public void OwnVehicleDamage_MapsByCause(IncidentType cause, CoverageType expected) =>
        Assert.Equal(expected, CoverageComponents.OwnVehicleCoverage(cause));

    [Fact]
    public void OwnVehicleDamage_WithUnknownCause_NeedsTheAdjuster_NotADenial()
    {
        var component = Assert.Single(CoverageComponents.Derive(IncidentType.OtherOrNotSure, OwnDamageOnly, new List<PolicyCoverage>()));

        Assert.Null(component.CoverageType);
        Assert.Contains("adjuster", component.Message);
    }

    [Fact]
    public void MixedIncident_IsOneClaim_WithOneComponentPerFact()
    {
        var coverages = new List<PolicyCoverage>
        {
            new() { Id = 1, CoverageType = CoverageType.Collision, IsIncluded = true },
            new() { Id = 2, CoverageType = CoverageType.PropertyDamageLiability, IsIncluded = true },
            new() { Id = 3, CoverageType = CoverageType.BodilyInjuryLiability, IsIncluded = false },
        };

        var components = CoverageComponents.Derive(
            IncidentType.CollisionWithVehicleOrObject, new IncidentFacts(true, true, true, false), coverages);

        Assert.Equal(3, components.Count);
        Assert.True(components.Single(c => c.CoverageType == CoverageType.Collision).IsIncluded);
        Assert.True(components.Single(c => c.CoverageType == CoverageType.PropertyDamageLiability).IsIncluded);
        var injury = components.Single(c => c.Fact == IncidentFact.OtherPersonInjured);
        Assert.False(injury.IsIncluded);
        Assert.Contains("not included", injury.Message);
    }

    [Fact]
    public async Task CheckClaim_MissingBodilyInjury_StillLetsTheCustomerContinue_AndShowsIt()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var service = new ClaimEligibilityService(context);

        var result = await service.CheckClaimEligibilityAsync(
            seed.CustomerA.Id, seed.PolicyA.Id, seed.VehicleA.Id, new DateOnly(2026, 9, 1),
            IncidentType.CollisionWithVehicleOrObject, new IncidentFacts(true, false, true, false));

        Assert.True(result.EligibleToContinue);
        Assert.False(result.Components.Single(c => c.Fact == IncidentFact.OtherPersonInjured).IsIncluded);
    }

    [Fact]
    public async Task CheckClaim_NothingReported_CannotContinue()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var service = new ClaimEligibilityService(context);

        var result = await service.CheckClaimEligibilityAsync(
            seed.CustomerA.Id, seed.PolicyA.Id, seed.VehicleA.Id, new DateOnly(2026, 9, 1),
            IncidentType.CollisionWithVehicleOrObject, new IncidentFacts(false, false, false, false));

        Assert.False(result.EligibleToContinue);
    }

    [Fact]
    public async Task Seed_EveryClaimsLinkedCoverages_EqualTheIncludedComponentsOfItsFacts()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        // Car and home claims (the stage 5 Liability and Workers' Comp examples have no fact rules).
        foreach (var claim in context.Claims.ToList().Where(c => c.Auto is not null || c.Property is not null))
        {
            var policyCoverages = context.PolicyCoverages.Where(c => c.PolicyId == claim.PolicyId).ToList();
            var expected = CoverageComponents.ForClaim(claim, policyCoverages)
                .Where(c => c.IsIncluded).Select(c => c.PolicyCoverageId!.Value).OrderBy(id => id).ToList();
            var linked = context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id)
                .Select(cc => cc.PolicyCoverageId).OrderBy(id => id).ToList();

            Assert.True(claim.Property is { } home ? Services.ClaimRules.HomeFacts.From(home).Any : IncidentFacts.From(claim).Any,
                $"{claim.ClaimNumber} has no reported facts");
            Assert.Equal(expected, linked);
        }
    }

    [Fact]
    public async Task CoverageComponentsEndpoint_OwnerSeesThem_OtherCustomerIsForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var owner = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        var created = TestResults.CreatedClaim(context, await owner.CreateClaim(new CreateClaimRequest(
            seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", 2000m, PoliceReportStatus.Available,
            OwnVehicleDamaged: true, OtherPersonInjured: true)));

        var ok = Assert.IsType<OkObjectResult>(await owner.GetCoverageComponents(created.Id));
        var components = Assert.IsAssignableFrom<IEnumerable<CoverageComponent>>(ok.Value).ToList();
        Assert.Equal(2, components.Count);

        var stranger = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerB.Id));
        var forbidden = Assert.IsType<ObjectResult>(await stranger.GetCoverageComponents(created.Id));
        Assert.Equal(403, forbidden.StatusCode);
    }
}
