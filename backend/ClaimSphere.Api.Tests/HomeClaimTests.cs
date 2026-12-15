using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 4b: reporting fire or smoke damage to an insured home. What was damaged maps to the
// Homeowners coverages, the claim goes to an adjuster who handles Property, and the car-only checks
// stay out of the way.
public class HomeClaimTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-home-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, recursive: true);
    }

    private sealed record Home(TestSeed Seed, Policy Policy, PolicyCoverage Dwelling, PolicyCoverage OtherStructures,
        PolicyCoverage LossOfUse, Employee PropertyAdjuster);

    // Customer A's Homeowners policy (Other Structures not included) and a senior who handles homes.
    private static Home Build(ApplicationDbContext context, Occupancy occupancy = Occupancy.OwnerOccupied)
    {
        var seed = TestSeed.Build(context);
        var policy = new Policy
        {
            PolicyNumber = "PH-TEST", Customer = seed.CustomerA, ProductLine = ProductLine.Homeowners, IsActive = true,
            EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31), CoverageLimit = 300000m, Deductible = 1000m,
            InsuredProperty = new InsuredProperty
            {
                Street = "48 Maple Avenue", City = "Edison", State = "NJ", Zip = "08817", YearBuilt = 1998,
                ReplacementCost = 300000m, RoofYear = 2015, Occupancy = occupancy,
            },
        };
        policy.Terms.Add(new PolicyTerm { TermNumber = 1, EffectiveDate = policy.EffectiveDate, ExpirationDate = policy.ExpirationDate });
        PolicyCoverage Coverage(CoverageType type, bool included, decimal? limit, decimal? deductible = null) => new()
        {
            Policy = policy, PolicyTerm = policy.Terms.Single(), CoverageType = type, IsIncluded = included, Limit = limit, Deductible = deductible,
        };
        var dwelling = Coverage(CoverageType.Dwelling, true, 300000m, 1000m);
        var other = Coverage(CoverageType.OtherStructures, false, null);
        var belongings = Coverage(CoverageType.PersonalProperty, true, 150000m, 1000m);
        var lossOfUse = Coverage(CoverageType.LossOfUse, true, 60000m);
        var propertyAdjuster = new Employee
        {
            FirstName = "Pat", LastName = "Property", Email = "pat@test.com", Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Senior, Department = seed.Department, DailyCapacity = 10, IsActive = true,
        };
        propertyAdjuster.Specialties.Add(new EmployeeSpecialty { Family = ProductFamily.Property });
        context.Policies.Add(policy);
        context.PolicyCoverages.AddRange(dwelling, other, belongings, lossOfUse);
        context.Employees.Add(propertyAdjuster);
        context.SaveChanges();
        return new Home(seed, policy, dwelling, other, lossOfUse, propertyAdjuster);
    }

    private static CreateClaimRequest Fire(int policyId) => new(
        PolicyId: policyId, IncidentType: IncidentType.Fire, IncidentTypeLabel: "Fire or smoke",
        IncidentDescription: "A pan caught fire on the stove.", IncidentDate: new DateOnly(2026, 9, 1), IncidentTime: new TimeOnly(19, 40),
        IncidentLocation: "48 Maple Avenue, Edison, NJ 08817", EstimatedLossAmount: 12000m, PoliceReportStatus: PoliceReportStatus.NotAvailable,
        HouseDamaged: true, StayedElsewhere: true, StayedElsewhereSince: new DateOnly(2026, 9, 1), SafeToLiveIn: false,
        FireDepartmentCalled: true, FireReportNumber: " EFD-1 ", FireReportPending: true);

    [Fact]
    public async Task A_fire_claim_records_the_home_maps_damage_to_coverages_and_goes_to_a_property_adjuster()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(home.Seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(Fire(home.Policy.Id)));

        var saved = await context.Claims.Include(c => c.Property).Include(c => c.Department).Include(c => c.PendingDocuments)
            .SingleAsync(c => c.Id == claim.Id);
        Assert.Null(saved.Auto);
        Assert.Equal(home.Policy.InsuredProperty!.Id, saved.Property!.InsuredPropertyId);
        Assert.True(saved.Property.HouseDamaged && saved.Property.StayedElsewhere && saved.Property.FireDepartmentCalled);
        Assert.Equal("EFD-1", saved.Property.FireReportNumber);
        Assert.False(saved.Property.SafeToLiveIn);
        Assert.False(saved.Property.HomeWasVacant);
        Assert.Equal(ClaimSeverity.High, saved.Severity);
        Assert.Equal(PropertyClaimIntake.DepartmentNameValue, saved.Department.Name);
        Assert.Equal(new[] { home.Dwelling.Id, home.LossOfUse.Id }.Order(),
            (await context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id).Select(cc => cc.PolicyCoverageId).ToListAsync()).Order());
        Assert.Contains(saved.PendingDocuments, p => p.DocumentType == ClaimDocumentType.FireReport);
        // The car senior handles Auto only (no specialties recorded), so the home goes to Pat.
        Assert.Equal(home.PropertyAdjuster.Id, saved.AssignedEmployeeId);
    }

    [Fact]
    public async Task Damage_the_policy_does_not_include_is_recorded_but_not_covered()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        var components = PropertyClaimIntake.Components(new HomeFacts(true, true, false, false),
            await context.PolicyCoverages.Where(c => c.PolicyId == home.Policy.Id).ToListAsync());

        Assert.Equal(new[] { IncidentFact.HouseDamaged, IncidentFact.OtherStructuresDamaged }, components.Select(c => c.Fact));
        var garage = components.Single(c => c.Fact == IncidentFact.OtherStructuresDamaged);
        Assert.Equal(CoverageType.OtherStructures, garage.CoverageType);
        Assert.False(garage.IsIncluded);
    }

    [Fact]
    public async Task Only_fire_and_something_damaged_can_be_reported_and_only_on_your_own_home()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        var mine = TestClaimsController.Build(context, TestPrincipal.ForCustomer(home.Seed.CustomerA.Id));

        var theft = Assert.IsType<BadRequestObjectResult>(await mine.CreateClaim(Fire(home.Policy.Id) with { IncidentType = IncidentType.Theft }));
        Assert.Contains(PropertyClaimIntake.OnlyFireForNow, theft.Value!.ToString());
        Assert.IsType<BadRequestObjectResult>(await mine.CreateClaim(Fire(home.Policy.Id) with { HouseDamaged = false, StayedElsewhere = false }));

        var someoneElse = TestClaimsController.Build(context, TestPrincipal.ForCustomer(home.Seed.CustomerB.Id));
        Assert.IsNotType<CreatedResult>(await someoneElse.CreateClaim(Fire(home.Policy.Id)));

        // Stage 6: a cancelled policy covers nothing from its cancellation date on.
        PolicyStatusRules.Cancel(home.Policy, Fire(home.Policy.Id).IncidentDate, PolicyEndReason.CustomerRequest);
        context.SaveChanges();
        Assert.IsType<BadRequestObjectResult>(await mine.CreateClaim(Fire(home.Policy.Id)));
        Assert.Empty(await context.Claims.ToListAsync());
    }

    [Fact]
    public async Task An_empty_home_gets_a_note_for_the_adjuster()
    {
        using var context = TestDb.Create();
        var home = Build(context, Occupancy.Vacant);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(home.Seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(Fire(home.Policy.Id)));

        Assert.True((await context.Claims.Include(c => c.Property).SingleAsync(c => c.Id == claim.Id)).Property!.HomeWasVacant);
    }

    [Theory]
    [InlineData(2000, null, false, ClaimSeverity.Low)]
    [InlineData(5000, null, false, ClaimSeverity.Medium)]
    [InlineData(null, false, false, ClaimSeverity.High)]
    [InlineData(null, true, true, ClaimSeverity.High)]
    [InlineData(null, true, false, ClaimSeverity.Medium)]
    public void Severity_follows_the_cost_or_else_whether_the_home_can_be_lived_in(
        int? amount, bool? safeToLiveIn, bool stayedElsewhere, ClaimSeverity expected)
    {
        var request = Fire(1) with { EstimatedLossAmount = amount, SafeToLiveIn = safeToLiveIn, StayedElsewhere = stayedElsewhere };
        Assert.Equal(expected, PropertyClaimIntake.Instance.Severity(request, new InsuredItem(1, 300000m)));
    }

    [Fact]
    public async Task With_no_property_adjuster_a_home_claim_waits_unassigned()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        home.PropertyAdjuster.IsActive = false;
        context.SaveChanges();
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(home.Seed.CustomerA.Id));

        var claim = TestResults.CreatedClaim(context, await controller.CreateClaim(Fire(home.Policy.Id)));

        Assert.Null((await context.Claims.SingleAsync(c => c.Id == claim.Id)).AssignedEmployeeId);
    }

    [Fact]
    public async Task A_home_claim_submitted_from_the_form_keeps_its_answers_and_gets_an_adjuster()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        var drafts = DraftsController(context, home.Seed.CustomerA.Id);
        var answers = new HomeDraftAnswers(true, false, true, false, null, true, true, "EFD-9", true);
        var save = new SaveClaimDraftRequest(home.Policy.Id, IncidentType.Fire, "Fire or smoke", "Smoke from the kitchen.",
            new DateOnly(2026, 9, 1), new TimeOnly(19, 0), "48 Maple Avenue", "Edison", "NJ", "08817",
            false, false, false, false, 4000m, PoliceReportStatus.NotAvailable, 1, Home: answers);

        var created = Assert.IsType<CreatedResult>(await drafts.Create(save));
        var draft = Assert.IsType<ClaimDraftDto>(created.Value);
        Assert.Equal(answers, draft.Home);

        var claim = TestResults.CreatedClaim(context, await drafts.Finalize(draft.Id));
        var saved = await context.Claims.Include(c => c.Property).Include(c => c.PendingDocuments).SingleAsync(c => c.Id == claim.Id);
        Assert.True(saved.Property!.HouseDamaged && saved.Property.BelongingsDamaged);
        Assert.Equal("EFD-9", saved.Property.FireReportNumber);
        Assert.Contains(saved.PendingDocuments, p => p.DocumentType == ClaimDocumentType.FireReport);
        Assert.Equal(ClaimSeverity.Medium, saved.Severity);
        Assert.Equal(home.PropertyAdjuster.Id, saved.AssignedEmployeeId);
    }

    [Fact]
    public async Task The_admin_sets_which_kinds_of_claim_an_adjuster_handles()
    {
        using var context = TestDb.Create();
        var home = Build(context);
        var controller = new EmployeesController(context);
        var adjusterId = home.Seed.Adjuster.Id;

        var ok = Assert.IsType<OkObjectResult>(await controller.SetSpecialties(adjusterId,
            new SetSpecialtiesRequest(new() { ProductFamily.Property, ProductFamily.Auto })));
        Assert.Equal(new[] { ProductFamily.Auto, ProductFamily.Property }, Assert.IsType<EmployeeDto>(ok.Value).Specialties);
        Assert.IsType<OkObjectResult>(await controller.SetSpecialties(adjusterId, new SetSpecialtiesRequest(new() { ProductFamily.Property })));
        Assert.Equal(new[] { ProductFamily.Property },
            await context.EmployeeSpecialties.Where(s => s.EmployeeId == adjusterId).Select(s => s.Family).ToListAsync());

        Assert.IsType<BadRequestObjectResult>(await controller.SetSpecialties(adjusterId, new SetSpecialtiesRequest(new())));
        Assert.IsType<BadRequestObjectResult>(await controller.SetSpecialties(adjusterId,
            new SetSpecialtiesRequest(new() { (ProductFamily)99 })));
    }

    private ClaimDraftsController DraftsController(ApplicationDbContext context, int customerId)
    {
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        var assignmentService = new AssignmentService(context);
        // After submit the controller finds the assignment service per request, as at runtime.
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton(assignmentService)
            .AddSingleton<IActivityLogger>(activityLogger)
            .BuildServiceProvider();
        var storage = new LocalFileStorage(_storageRoot);
        return new ClaimDraftsController(
            context,
            storage,
            new ClaimCreationService(context, assignmentService, activityLogger, new TestNumberGenerator()),
            TestDraftReader.WithoutAi(context, storage),
            new Services.Intake.IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }
}
