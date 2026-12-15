using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ClaimSphere.Api.Tests;

// C3: who gets a claim. Work is counted in points (Low 1, Medium 2, High 3, half while waiting on
// the customer); High severity or High risk goes to a senior; an inactive adjuster's claims move.
public class AssignmentRulesTests
{
    private static int _number;

    private static Claim NewClaim(TestSeed seed, ClaimSeverity severity, ClaimStatus status, Employee? assigned) => new()
    {
        Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
        ClaimNumber = $"CLM-R{++_number}", Policy = seed.PolicyA, Customer = seed.CustomerA,
        Department = seed.Department, DepartmentId = seed.Department.Id, AssignedEmployee = assigned, IncidentType = IncidentType.CollisionWithVehicleOrObject,
        IncidentTypeLabel = "Collision", IncidentDescription = "Test", IncidentDate = new DateOnly(2026, 9, 1),
        IncidentTime = new TimeOnly(9, 0), IncidentLocation = "123 Test St", EstimatedLossAmount = 2000m,
        PoliceReportStatus = PoliceReportStatus.Available, Status = status, Severity = severity, CreatedAt = DateTime.UtcNow,
    };

    private static IActivityLogger Logger(Data.ApplicationDbContext context) =>
        new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    private static Employee Adjuster(TestSeed seed, string name, AdjusterLevel level, int capacity) => new()
    {
        FirstName = name, LastName = "Test", Email = $"{name.ToLowerInvariant()}@test.com", Role = EmployeeRole.Adjuster,
        AdjusterLevel = level, Department = seed.Department, DailyCapacity = capacity, IsActive = true,
    };

    [Fact]
    public void Points_count_size_and_halve_while_waiting_on_the_customer()
    {
        Assert.Equal(1m, AssignmentService.Points(ClaimSeverity.Low, ClaimStatus.UnderReview));
        Assert.Equal(2m, AssignmentService.Points(ClaimSeverity.Medium, ClaimStatus.New));
        Assert.Equal(3m, AssignmentService.Points(ClaimSeverity.High, ClaimStatus.UnderReview));
        Assert.Equal(0.5m, AssignmentService.Points(ClaimSeverity.Low, ClaimStatus.MoreInfoRequired));
    }

    [Fact]
    public async Task The_least_busy_by_points_gets_the_claim_not_the_one_with_fewest_claims()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var sam = Adjuster(seed, "Sam", AdjusterLevel.Senior, 15);
        context.Employees.Add(sam);
        // The seed's senior (Ada): three small claims, two waiting on the customer = 2 points.
        context.Claims.AddRange(
            NewClaim(seed, ClaimSeverity.Low, ClaimStatus.MoreInfoRequired, seed.Adjuster),
            NewClaim(seed, ClaimSeverity.Low, ClaimStatus.MoreInfoRequired, seed.Adjuster),
            NewClaim(seed, ClaimSeverity.Low, ClaimStatus.UnderReview, seed.Adjuster),
            // Sam: one big claim = 3 points.
            NewClaim(seed, ClaimSeverity.High, ClaimStatus.UnderReview, sam));
        seed.Adjuster.DailyCapacity = 15;
        context.SaveChanges();
        var service = new AssignmentService(context);

        var workloads = await service.WorkloadsAsync();
        Assert.Equal(2m, workloads[seed.Adjuster.Id]);
        Assert.Equal(3m, workloads[sam.Id]);
        Assert.Equal(seed.Adjuster.Id, (await service.AssignAsync(NewClaim(seed, ClaimSeverity.Medium, ClaimStatus.New, null)))!.Id);
    }

    [Fact]
    public async Task High_severity_or_high_risk_goes_to_a_senior_and_capacity_is_in_points()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var junior = Adjuster(seed, "Jo", AdjusterLevel.Junior, 15);
        context.Employees.Add(junior);
        // The senior is busier than the junior, so only the senior rule can send claims to them.
        seed.Adjuster.DailyCapacity = 4;
        context.Claims.Add(NewClaim(seed, ClaimSeverity.High, ClaimStatus.UnderReview, seed.Adjuster));   // 3 of 4 points
        context.SaveChanges();
        var service = new AssignmentService(context);

        Assert.Equal(junior.Id, (await service.AssignAsync(NewClaim(seed, ClaimSeverity.Medium, ClaimStatus.New, null)))!.Id);
        Assert.Equal(seed.Adjuster.Id, (await service.AssignAsync(NewClaim(seed, ClaimSeverity.High, ClaimStatus.New, null)))!.Id);
        var risky = NewClaim(seed, ClaimSeverity.Low, ClaimStatus.New, null);
        risky.RiskLevel = RiskLevel.High;
        Assert.Equal(seed.Adjuster.Id, (await service.AssignAsync(risky))!.Id);

        // At 4 of 4 points the senior is full: a High claim waits rather than going to the junior.
        context.Claims.Add(NewClaim(seed, ClaimSeverity.Low, ClaimStatus.UnderReview, seed.Adjuster));
        context.SaveChanges();
        Assert.Null(await service.AssignAsync(NewClaim(seed, ClaimSeverity.High, ClaimStatus.New, null)));
    }

    [Fact]
    public async Task A_new_claim_is_assigned_once_and_an_approved_one_never()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var open = NewClaim(seed, ClaimSeverity.Low, ClaimStatus.New, null);
        var approved = NewClaim(seed, ClaimSeverity.Low, ClaimStatus.Approved, null);
        context.Claims.AddRange(open, approved);
        context.SaveChanges();
        var service = new AssignmentService(context);

        Assert.Equal(seed.Adjuster.Id, (await service.AssignNewClaimAsync(open.Id, Logger(context)))!.Id);
        Assert.Null(await service.AssignNewClaimAsync(open.Id, Logger(context)));   // already has one
        Assert.Null(await service.AssignNewClaimAsync(approved.Id, Logger(context)));
        Assert.Null(context.Claims.Single(c => c.Id == approved.Id).AssignedEmployeeId);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.ClaimAssigned && a.ClaimId == open.Id);
    }

    [Fact]
    public async Task An_inactive_adjusters_open_claims_move_to_colleagues_or_wait()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var jo = Adjuster(seed, "Jo", AdjusterLevel.Junior, 15);
        context.Employees.Add(jo);
        var low = NewClaim(seed, ClaimSeverity.Low, ClaimStatus.UnderReview, seed.Adjuster);
        var high = NewClaim(seed, ClaimSeverity.High, ClaimStatus.UnderReview, seed.Adjuster);   // needs a senior: none left
        var closed = NewClaim(seed, ClaimSeverity.Low, ClaimStatus.Closed, seed.Adjuster);
        context.Claims.AddRange(low, high, closed);
        seed.Adjuster.IsActive = false;
        context.SaveChanges();

        var moved = await new AssignmentService(context).ReassignFromAsync(seed.Adjuster.Id, Logger(context));

        Assert.Equal(1, moved);
        Assert.Equal(jo.Id, context.Claims.Single(c => c.Id == low.Id).AssignedEmployeeId);
        Assert.Null(context.Claims.Single(c => c.Id == high.Id).AssignedEmployeeId);
        Assert.Equal(seed.Adjuster.Id, context.Claims.Single(c => c.Id == closed.Id).AssignedEmployeeId);
        Assert.Contains(context.ActivityLogs, a => a.ClaimId == low.Id && a.Reason!.Contains("no longer active"));
    }

    [Fact]
    public async Task An_automatically_approved_claim_gets_an_adjuster_to_pay_it_for_half_a_point()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var jo = Adjuster(seed, "Jo", AdjusterLevel.Junior, 15);
        context.Employees.Add(jo);
        context.Claims.Add(NewClaim(seed, ClaimSeverity.Low, ClaimStatus.UnderReview, seed.Adjuster));   // the senior is busier
        var approved = NewClaim(seed, ClaimSeverity.Medium, ClaimStatus.Approved, null);
        approved.AutoApprovedAt = DateTime.UtcNow;
        context.Claims.Add(approved);
        context.SaveChanges();
        var service = new AssignmentService(context);

        var payer = await service.AssignNewClaimAsync(approved.Id, Logger(context));

        Assert.Equal(jo.Id, payer!.Id);   // any level, least busy
        Assert.Equal(0.5m, (await service.WorkloadsAsync())[jo.Id]);
        Assert.Contains(context.ActivityLogs, a => a.ClaimId == approved.Id && a.Reason == "Approved automatically: assigned to arrange the payment");

        // Still being paid when Jo leaves: it moves to the senior, even though Jo had it for payment only.
        jo.IsActive = false;
        context.SaveChanges();
        Assert.Equal(1, await service.ReassignFromAsync(jo.Id, Logger(context)));
        Assert.Equal(seed.Adjuster.Id, context.Claims.Single(c => c.Id == approved.Id).AssignedEmployeeId);
    }
}
