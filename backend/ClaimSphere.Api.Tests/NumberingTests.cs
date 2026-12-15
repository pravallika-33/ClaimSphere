using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;

namespace ClaimSphere.Api.Tests;

// Phase 1 numbering: PA01… Auto policies, PH01… Homeowners policies, CL01… claims, with the
// pre-Phase 1 numbers (POL-…, CLM-…) still recognised where documents and emails show them.
public class NumberingTests
{
    [Theory]
    [InlineData("PA", 1, "PA01")]
    [InlineData("PA", 9, "PA09")]
    [InlineData("PA", 10, "PA10")]
    [InlineData("PH", 99, "PH99")]
    [InlineData("PA", 100, "PA100")]
    [InlineData("CL", 1234, "CL1234")]
    public void Numbers_have_at_least_two_digits_and_keep_growing(string prefix, long number, string expected)
    {
        Assert.Equal(expected, BusinessNumbers.Format(prefix, number));
    }

    [Fact]
    public void Each_product_has_its_own_prefix_and_counter()
    {
        Assert.Equal(("PA", "AutoPolicyNumbers"), (BusinessNumbers.PolicyPrefix(ProductLine.Auto), BusinessNumbers.PolicySequence(ProductLine.Auto)));
        Assert.Equal(("PH", "HomePolicyNumbers"), (BusinessNumbers.PolicyPrefix(ProductLine.Homeowners), BusinessNumbers.PolicySequence(ProductLine.Homeowners)));
    }

    [Fact]
    public async Task A_submitted_claim_gets_the_next_CL_number()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var first = TestResults.CreatedClaim(context, await controller.CreateClaim(Request(seed)));
        var second = TestResults.CreatedClaim(context, await controller.CreateClaim(Request(seed)));

        Assert.Equal(("CL01", "CL02"), (first.ClaimNumber, second.ClaimNumber));
        Assert.Null(first.LegacyClaimNumber);
    }

    [Fact]
    public async Task A_policy_can_be_added_with_its_pre_Phase_1_number()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var holder = new Customer { FirstName = "Alicia", LastName = "Moreno", Email = "alicia.moreno@policy.test", DateOfBirth = new DateOnly(1990, 4, 12), AwaitingSignUp = true };
        var today = DateOnly.FromDateTime(DateTime.Now);
        var policy = new Policy
        {
            PolicyNumber = "PA06", LegacyPolicyNumber = "POL-1006", Customer = holder,
            EffectiveDate = today.AddMonths(-1), ExpirationDate = today.AddMonths(11), IsActive = true,
        };
        var account = new Customer { FirstName = "Alicia", LastName = "Moreno", Email = "alicia@test.com" };
        context.AddRange(policy, account);
        context.SaveChanges();
        var service = new PolicyAccountService(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }));

        // The "Add this policy" link in an email sent before renumbering carries POL-1006.
        Assert.Null(await service.LinkPolicyAsync(account.Id, "POL-1006", new DateOnly(1990, 4, 12)));
        Assert.Equal(account.Id, context.Policies.Single(p => p.Id == policy.Id).CustomerId);
    }

    [Theory]
    [InlineData("CL09", "PA05", ComparisonResult.Match)]
    [InlineData("CLM-1009", "POL-1005", ComparisonResult.Match)]       // printed before renumbering
    [InlineData("CLM 1009", "pol-1005", ComparisonResult.Match)]       // spacing and case don't matter, as before
    [InlineData("CLM-1010", "POL-1004", ComparisonResult.Mismatch)]    // another claim's old numbers
    [InlineData("CL10", "PA04", ComparisonResult.Mismatch)]
    public void An_estimate_showing_the_old_or_the_new_number_matches_the_claim(string claimShown, string policyShown, ComparisonResult expected)
    {
        var (claim, customer, vehicle, policy) = ClaimNine();

        var rows = EstimateComparison.Compare(Estimate(claimShown, policyShown), claim, customer, vehicle, policy);

        Assert.Equal(expected, rows.Single(r => r.Field == "Claim number").Result);
        Assert.Equal(expected, rows.Single(r => r.Field == "Policy number").Result);
        Assert.Equal(("CL09", "PA05"), (rows.Single(r => r.Field == "Claim number").ClaimSphereValue, rows.Single(r => r.Field == "Policy number").ClaimSphereValue));
    }

    [Fact]
    public void A_claim_submitted_after_renumbering_has_no_old_number_to_match()
    {
        var (claim, customer, vehicle, policy) = ClaimNine();
        claim.LegacyClaimNumber = null;
        policy.LegacyPolicyNumber = null;

        var rows = EstimateComparison.Compare(Estimate("CLM-1009", "POL-1005"), claim, customer, vehicle, policy);

        Assert.Equal(ComparisonResult.Mismatch, rows.Single(r => r.Field == "Claim number").Result);
        Assert.Equal(ComparisonResult.Mismatch, rows.Single(r => r.Field == "Policy number").Result);
    }

    private static CreateClaimRequest Request(TestSeed seed) => new(
        seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision", "Test incident.",
        new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St", 2000m, PoliceReportStatus.Available,
        OwnVehicleDamaged: true);

    private static (Claim, Customer, Vehicle, Policy) ClaimNine()
    {
        var customer = new Customer { FirstName = "Daniel", LastName = "Kim" };
        var vehicle = new Vehicle { Year = 2024, Make = "Hyundai", Model = "Ioniq 5", VIN = "KM8CS24K8RU000007" };
        var policy = new Policy { PolicyNumber = "PA05", LegacyPolicyNumber = "POL-1005" };
        var claim = new Claim { ClaimNumber = "CL09", LegacyClaimNumber = "CLM-1009", EstimatedLossAmount = 11000m };
        return (claim, customer, vehicle, policy);
    }

    private static RepairEstimateExtraction Estimate(string claimNumber, string policyNumber) => new(
        "Northgate Collision Center", "E-1", "2026-09-19", "Daniel Kim", claimNumber, policyNumber, "KM8CS24K8RU000007",
        2024, "Hyundai", "Ioniq 5", 11000m, new List<ExtractedRepairLine>(), new List<string>());
}
