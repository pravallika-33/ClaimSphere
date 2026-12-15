using System.Text.Json;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Customers receive a customer-safe view of their claims (03 Remaining Work #6): no internal
// review data, while adjusters still get the full claim.
public class CustomerClaimViewTests
{
    private static readonly string[] InternalFields =
    {
        "dailyCapacity", "adjusterLevel", "isActive", "departmentId", "severity", "payableAmount",
        "supportedLossAmount", "verifiedEstimateAmount", "reductionReason",
        "verificationCompletedAt", "evaluationCompletedAt", "vehicleValue", "vehicleClass", "vin",
    };

    // The same camelCase shape the API writes.
    private static string Json(object? value) =>
        JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
        });

    private static async Task<(Claim Claim, ClaimsController Adjuster)> FinalizedClaimAsync(Data.ApplicationDbContext context, TestSeed seed)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-TEST-VIEW",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });
        await context.SaveChangesAsync();

        var adjuster = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));
        Assert.IsType<OkObjectResult>(await adjuster.CompleteVerification(claim.Id));
        await TestEvaluation.FinalizeSingleLineAsync(context, adjuster, claim, 1800m);
        return (claim, adjuster);
    }

    [Fact]
    public async Task Customer_GetsNoInternalFields_OnListOrDetail()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = await FinalizedClaimAsync(context, seed);
        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var list = Json(Assert.IsType<OkObjectResult>(await customer.GetClaims()).Value);
        var detail = Json(Assert.IsType<OkObjectResult>(await customer.GetClaim(claim.Id)).Value);

        foreach (var field in InternalFields)
        {
            Assert.DoesNotContain($"\"{field}\"", list);
            Assert.DoesNotContain($"\"{field}\"", detail);
        }

        // What the customer pages do use is still there.
        var view = Assert.IsType<CustomerClaimDto>(Assert.IsType<OkObjectResult>(await customer.GetClaim(claim.Id)).Value);
        Assert.Equal("CLM-TEST-VIEW", view.ClaimNumber);
        Assert.Equal("POL-TEST-A", view.Policy!.PolicyNumber);
        Assert.Equal("Camry", view.Vehicle!.Model);
        Assert.Equal("Ada", view.AssignedEmployee!.FirstName);
        Assert.Equal("ada@test.com", view.AssignedEmployee.Email);
        Assert.Equal(15000m, Assert.Single(view.ClaimCoverages).PolicyCoverage.Limit);
        Assert.True(view.ReviewCompleted);
    }

    [Fact]
    public async Task Adjuster_StillGetsTheFullClaim()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, adjuster) = await FinalizedClaimAsync(context, seed);

        var full = Assert.IsType<Claim>(Assert.IsType<OkObjectResult>(await adjuster.GetClaim(claim.Id)).Value);
        Assert.NotNull(full.EvaluationCompletedAt);
        Assert.NotNull(full.PayableAmount);
        Assert.Contains("\"dailyCapacity\"", Json(full));
    }

    [Fact]
    public async Task ReviewCompleted_IsFalse_UntilTheEvaluationIsFinalized()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        context.Claims.Add(new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-NEW",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low,
        });
        await context.SaveChangesAsync();
        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var view = Assert.Single(Assert.IsAssignableFrom<IEnumerable<CustomerClaimDto>>(
            Assert.IsType<OkObjectResult>(await customer.GetClaims()).Value));
        Assert.False(view.ReviewCompleted);
        Assert.Null(view.AssignedEmployee);
    }
}
