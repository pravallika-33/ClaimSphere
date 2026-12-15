using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 5 (light LOB expansion): every product's coverages, the commercial policy and claim details, the
// read-only policy and claim record for staff, and what customers see.
public class LightLobTests
{
    [Fact]
    public void Every_product_offers_exactly_its_coverages()
    {
        using var context = TestDb.Create();
        var offered = context.CoverageDefinitions.AsEnumerable()
            .GroupBy(d => d.ProductLine).ToDictionary(g => g.Key, g => g.Select(d => d.CoverageType).Order().ToList());

        Assert.Equal(13, offered.Count);
        Assert.Equal(new[] { CoverageType.PersonalProperty, CoverageType.LossOfUse, CoverageType.PersonalLiability, CoverageType.MedicalPayments },
            offered[ProductLine.Renters]);
        Assert.DoesNotContain(CoverageType.Dwelling, offered[ProductLine.Renters]);
        Assert.Contains(CoverageType.FairRentalValue, offered[ProductLine.DwellingFire]);
        Assert.Contains(CoverageType.HiredAndNonOwnedAuto, offered[ProductLine.CommercialAuto]);
        Assert.Equal(new[] { CoverageType.WorkersCompensation, CoverageType.EmployersLiability }, offered[ProductLine.WorkersComp]);
        Assert.Equal(3, offered[ProductLine.DirectorsAndOfficers].Count);
        Assert.Equal("Dwelling (walls-in)",
            context.CoverageDefinitions.Single(d => d.ProductLine == ProductLine.Condo && d.CoverageType == CoverageType.Dwelling).DisplayName);
    }

    [Fact]
    public async Task The_seeded_liability_and_workers_comp_claims_have_exact_money_and_status_histories()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());
        var records = new ClaimRecordService(context);

        var slip = await records.GetClaimAsync(context.Claims.Single(c => c.ClaimNumber == "CL18").Id);
        Assert.Equal((ProductLine.GeneralLiability, 2, "Harbor Point Bistro LLC", "Maria Lopez"),
            (slip!.ProductLine, slip.TermNumber, slip.BusinessName, slip.Claimant!.Name));
        Assert.True(slip.Liability!.LawsuitFiled);
        Assert.Equal((38600m, 0m, 38600m), (slip.Paid, slip.Outstanding, slip.Incurred));
        Assert.Equal(new[] { ReserveBucket.Loss, ReserveBucket.ALAE }, slip.Pots.Select(p => p.Bucket));
        Assert.Equal(new[] { 30000m, 8600m }, slip.Pots.Select(p => p.Paid));
        Assert.Equal(new[] { ClaimStatus.New, ClaimStatus.UnderReview, ClaimStatus.Approved, ClaimStatus.SettlementInProgress, ClaimStatus.Closed },
            slip.StatusHistory.Select(h => h.To));
        Assert.All(slip.StatusHistory, h => Assert.False(h.IsReconstructed));

        var strain = await records.GetClaimAsync(context.Claims.Single(c => c.ClaimNumber == "CL19").Id);
        Assert.Equal(("Luis Ortiz", 18, 9980m), (strain!.WorkersComp!.InjuredEmployeeName, strain.WorkersComp.LostTimeDays, strain.Incurred));
        Assert.Equal(new[] { (ReserveBucket.Medical, 6200m), (ReserveBucket.Indemnity, 3780m) }, strain.Pots.Select(p => (p.Bucket, p.Paid)));

        var policy = await records.GetPolicyAsync(slip.PolicyId);
        Assert.Equal(("GL01", 13350m, 3), (policy!.PolicyNumber, policy.PremiumTotal, policy.Terms.Count));
        Assert.Equal(1000000m, policy.Terms[0].Coverages.Single(c => c.CoverageType == CoverageType.BodilyInjuryAndPropertyDamage).Limit);
        Assert.Equal(2000000m, policy.Terms[0].Coverages.Single(c => c.CoverageType == CoverageType.BodilyInjuryAndPropertyDamage).AggregateLimit);
        Assert.Equal((38600m, 2), (Assert.Single(policy.Claims).Incurred, Assert.Single(policy.Claims).TermNumber));
    }

    [Fact]
    public async Task Only_the_admin_and_the_assigned_adjuster_see_a_claims_money_record()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());
        var slip = context.Claims.Single(c => c.ClaimNumber == "CL18");
        var alex = context.Employees.Single(e => e.Email == "alex@test.com");
        var sam = context.Employees.Single(e => e.Email == "sam@test.com");
        var admin = context.Employees.Single(e => e.Email == "taylor@test.com");

        Assert.IsType<OkObjectResult>(await TestClaimsController.Build(context, TestPrincipal.ForEmployee(admin.Id, "Admin")).GetRecord(slip.Id));
        Assert.IsType<OkObjectResult>(await TestClaimsController.Build(context, TestPrincipal.ForEmployee(alex.Id, "Adjuster")).GetRecord(slip.Id));
        Assert.Equal(403, Assert.IsType<ObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForEmployee(sam.Id, "Adjuster")).GetRecord(slip.Id)).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForCustomer(slip.CustomerId)).GetRecord(slip.Id)).StatusCode);
    }

    [Fact]
    public async Task The_customer_sees_the_facts_of_a_liability_claim_but_never_its_reserves()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());
        var slip = context.Claims.Single(c => c.ClaimNumber == "CL18");

        var view = Assert.IsType<CustomerClaimDto>(Assert.IsType<OkObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForCustomer(slip.CustomerId)).GetClaim(slip.Id)).Value);
        Assert.Equal(("Harbor Point Bistro LLC", "Maria Lopez", true), (view.Business!.BusinessName, view.Business.ClaimantName, view.Business.LawsuitFiled));
        // The claim page's coverage list has nothing to map for a liability claim.
        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<CoverageComponent>>(Assert.IsType<OkObjectResult>(
            await TestClaimsController.Build(context, TestPrincipal.ForCustomer(slip.CustomerId)).GetCoverageComponents(slip.Id)).Value));
        var json = System.Text.Json.JsonSerializer.Serialize(view);
        Assert.DoesNotContain("ReserveBucket", json);
        Assert.DoesNotContain("Reyes", json);   // defence counsel stays internal
    }

    [Fact]
    public async Task A_renters_customer_reports_fire_damage_to_belongings_with_the_home_form()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var policy = new Policy
        {
            PolicyNumber = "RT-TEST", Customer = seed.CustomerA, ProductLine = ProductLine.Renters, IsActive = true,
            EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31),
            InsuredProperty = new InsuredProperty { Street = "12 Oak Street", City = "Metuchen", State = "NJ", Zip = "08840", YearBuilt = 1985 },
        };
        policy.Terms.Add(new PolicyTerm { TermNumber = 1, EffectiveDate = policy.EffectiveDate, ExpirationDate = policy.ExpirationDate, WrittenPremium = 210m });
        var belongings = new PolicyCoverage { Policy = policy, PolicyTerm = policy.Terms.Single(), CoverageType = CoverageType.PersonalProperty,
            IsIncluded = true, Limit = 30000m, Deductible = 500m };
        context.Policies.Add(policy);
        context.PolicyCoverages.Add(belongings);
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(new CreateClaimRequest(
            PolicyId: policy.Id, IncidentType: IncidentType.Fire, IncidentTypeLabel: "Fire or smoke", IncidentDescription: "Kitchen fire in my flat.",
            IncidentDate: new DateOnly(2026, 9, 1), IncidentTime: new TimeOnly(19, 0), IncidentLocation: "12 Oak Street, Metuchen, NJ 08840",
            EstimatedLossAmount: 4000m, PoliceReportStatus: PoliceReportStatus.NotAvailable, HouseDamaged: true, BelongingsDamaged: true)));

        // Belongings are covered; the building isn't (it's the landlord's), so Dwelling isn't linked.
        Assert.Equal(new[] { belongings.Id }, await context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id).Select(cc => cc.PolicyCoverageId).ToListAsync());
        var components = Services.ClaimRules.PropertyClaimIntake.Components(new Services.ClaimRules.HomeFacts(true, false, true, false),
            await context.PolicyCoverages.Where(c => c.PolicyId == policy.Id).ToListAsync());
        Assert.False(components.Single(c => c.Fact == IncidentFact.HouseDamaged).IsIncluded);
    }

    [Fact]
    public async Task The_new_policy_form_records_the_premium_on_term_one()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var service = new PolicyIssueService(context, new ActivityLogger(context, new Microsoft.AspNetCore.Http.HttpContextAccessor
            { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }), new TestNumberGenerator(), new PolicyIssueTests.FakeDecoder());
        var input = new IssuePolicyInput("Akanksh", "Rao", new DateOnly(1995, 5, 5), Gender.Male, DateOnly.FromDateTime(DateTime.Now),
            DateOnly.FromDateTime(DateTime.Now).AddYears(1).AddDays(-1),
            new List<IssueCoverageInput> { new(CoverageType.Collision, true, 500m, 50000m) },
            new List<IssueCarInput> { new("2T3RWRFV3PW000321", "NJ-1", 34000m) }, "akanksh@test.com", Premium: 1280m, State: "NJ");

        var (policy, errors) = await service.IssueAsync(input);

        Assert.True(policy is not null, string.Join(" ", errors.Values));
        Assert.Equal(1280m, (await context.PolicyTerms.SingleAsync(t => t.PolicyId == policy!.Id)).WrittenPremium);
    }
}
