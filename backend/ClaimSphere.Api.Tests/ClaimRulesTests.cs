using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 2: a claim's family rules are chosen by its policy's product; only the Auto family has
// rules so far. Who is claiming must match the claimant type.
public class ClaimRulesTests
{
    private static CreateClaimRequest Collision(int policyId) => new(
        PolicyId: policyId, IncidentType: IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel: "Collision",
        IncidentDescription: "Test incident.", IncidentDate: new DateOnly(2026, 9, 1), IncidentTime: new TimeOnly(10, 0),
        IncidentLocation: "123 Test St", EstimatedLossAmount: 2000m, PoliceReportStatus: PoliceReportStatus.Available,
        OwnVehicleDamaged: true, OtherPropertyDamaged: false, OtherPersonInjured: false, NeededTowingOrRental: false);

    [Fact]
    public void Each_family_uses_its_own_rules_and_liability_and_workers_comp_have_none_yet()
    {
        Assert.Same(AutoClaimIntake.Instance, ClaimRulesRegistry.IntakeFor(ProductLine.Auto));
        Assert.Same(AutoClaimIntake.Instance, ClaimRulesRegistry.IntakeFor(ProductLine.CommercialAuto));
        Assert.All(new[] { ProductLine.Homeowners, ProductLine.DwellingFire, ProductLine.Renters, ProductLine.Condo },
            p => Assert.Same(PropertyClaimIntake.Instance, ClaimRulesRegistry.IntakeFor(p)));
        var others = Enum.GetValues<ProductLine>()
            .Where(p => BusinessNumbers.FamilyOf(p) is ProductFamily.Liability or ProductFamily.WorkersComp).ToList();
        Assert.Equal(7, others.Count);
        Assert.All(others, p => Assert.Null(ClaimRulesRegistry.IntakeFor(p)));
    }

    [Fact]
    public async Task A_claim_on_a_product_without_rules_is_refused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.PolicyA.ProductLine = ProductLine.GeneralLiability;
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var result = await controller.CreateClaim(Collision(seed.PolicyA.Id));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains(ClaimRulesRegistry.NotAvailable, badRequest.Value!.ToString());
        Assert.Empty(await context.Claims.ToListAsync());
    }

    [Fact]
    public async Task A_claim_on_a_commercial_auto_policy_goes_through_the_auto_rules()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.PolicyA.ProductLine = ProductLine.CommercialAuto;
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(Collision(seed.PolicyA.Id)));

        Assert.Equal(seed.VehicleA.Id, claim.Auto!.VehicleId);
        Assert.Equal(ClaimantType.Insured, claim.ClaimantType);
        Assert.Equal(new List<int> { seed.PolicyACollision.Id },
            await context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id).Select(cc => cc.PolicyCoverageId).ToListAsync());
    }

    [Fact]
    public void The_claimant_must_match_the_claimant_type()
    {
        var someone = new ThirdPartyClaimant { Name = "Maria Lopez" };
        Assert.Null(ClaimRulesRegistry.ClaimantError(new Claim { ClaimantType = ClaimantType.Insured }));
        Assert.Null(ClaimRulesRegistry.ClaimantError(new Claim { ClaimantType = ClaimantType.ThirdParty, ThirdPartyClaimant = someone }));
        Assert.Equal("A claim made by the policyholder can't name a third-party claimant.",
            ClaimRulesRegistry.ClaimantError(new Claim { ClaimantType = ClaimantType.Insured, ThirdPartyClaimant = someone }));
        Assert.Equal("A third-party claim must name the claimant.",
            ClaimRulesRegistry.ClaimantError(new Claim { ClaimantType = ClaimantType.ThirdParty }));
    }

    [Fact]
    public async Task Evaluating_a_claim_on_a_product_without_rules_is_refused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CL-RULES", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentDescription = "Test", IncidentLocation = "Edison",
            IncidentDate = new DateOnly(2026, 9, 1), Status = ClaimStatus.UnderReview,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        var evaluation = new ClaimEvaluationService(context, logger, new RepairBenchmarkService(context), Options.Create(new EvaluationOptions()));

        Assert.NotNull(await evaluation.GetAsync(claim));   // Personal Auto: the Auto rules

        seed.PolicyA.ProductLine = ProductLine.GeneralLiability;
        context.SaveChanges();
        var refused = await Assert.ThrowsAsync<FeatureNotAvailableException>(() => evaluation.GetAsync(claim));
        Assert.Equal(ClaimRulesRegistry.NotAvailable, refused.Message);

        // Homes have their own evaluation from LOB Phase 4c.
        seed.PolicyA.ProductLine = ProductLine.Homeowners;
        context.SaveChanges();
        Assert.NotNull((await evaluation.GetAsync(claim)).Home);
    }
}
