using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 8d (docs/STAGE8D-ADMIN-PAGING-PLAN.md): the admin Policies page one page at a time, searched, filtered and
// sorted by the server, and the Dashboard's numbers counted by the server.
public class AdminPolicyListTests
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private int _claimNumber;

    private static PolicyIssueService Service(ApplicationDbContext context) =>
        new(context, new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }),
            new TestNumberGenerator(), new PolicyIssueTests.FakeDecoder());

    private static Policy AddPolicy(ApplicationDbContext context, string number, ProductLine product = ProductLine.Auto,
        string first = "Pat", string last = "Lee", PolicyStatus status = PolicyStatus.Active, bool online = false,
        bool fromHistory = false, decimal? premium = null, DateOnly? start = null)
    {
        var from = start ?? Start;
        var policy = new Policy
        {
            PolicyNumber = number,
            ProductLine = product,
            Customer = new Customer
            {
                FirstName = first, LastName = last, Email = $"{number.ToLower()}@test.com", AwaitingSignUp = !online,
                GenerationRunId = fromHistory ? 1 : null,
            },
            EffectiveDate = from,
            ExpirationDate = from.AddYears(1).AddDays(-1),
            State = "NJ",
            Status = status,
            IsActive = status == PolicyStatus.Active,
            GenerationRunId = fromHistory ? 1 : null,
        };
        policy.Terms.Add(new PolicyTerm { TermNumber = 1, EffectiveDate = from, ExpirationDate = policy.ExpirationDate, WrittenPremium = premium });
        context.Policies.Add(policy);
        context.SaveChanges();
        return policy;
    }

    private Claim AddClaim(ApplicationDbContext context, Policy policy, Department department, ClaimStatus status,
        ClaimSeverity severity = ClaimSeverity.Low, Employee? adjuster = null, DateTime? autoApprovedAt = null)
    {
        var claim = new Claim
        {
            ClaimNumber = $"CL{++_claimNumber:00}",
            Policy = policy,
            PolicyTerm = policy.Terms.First(),
            Customer = policy.Customer,
            Department = department,
            AssignedEmployee = adjuster,
            Status = status,
            Severity = severity,
            AutoApprovedAt = autoApprovedAt,
            IncidentDate = Start.AddDays(10),
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    private static List<string> Numbers(AdminPolicyPage page) => page.Items.Select(r => r.PolicyNumber).ToList();

    [Fact]
    public async Task Policies_come_25_to_a_page_with_the_total()
    {
        using var context = TestDb.Create();
        for (var i = 1; i <= 30; i++) AddPolicy(context, $"PA{i:00}");
        var service = Service(context);

        var first = await service.ListAsync();
        var second = await service.ListAsync(new AdminPolicyQuery(Page: 2));
        var pastTheEnd = await service.ListAsync(new AdminPolicyQuery(Page: 3));

        Assert.Equal((25, 30, 1, 25), (first.Items.Count, first.Total, first.Page, first.PageSize));
        Assert.Equal("PA01", first.Items[0].PolicyNumber);
        Assert.Equal(["PA26", "PA27", "PA28", "PA29", "PA30"], Numbers(second));
        Assert.Empty(pastTheEnd.Items);
        Assert.Equal(30, pastTheEnd.Total);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(500, 25)]
    [InlineData(0, 25)]
    public async Task Only_25_50_or_100_rows_a_page(int asked, int expected)
    {
        using var context = TestDb.Create();
        AddPolicy(context, "PA01");

        var page = await Service(context).ListAsync(new AdminPolicyQuery(PageSize: asked));

        Assert.Equal(expected, page.PageSize);
    }

    [Fact]
    public async Task Policy_numbers_sort_in_natural_order_both_ways()
    {
        using var context = TestDb.Create();
        foreach (var number in new[] { "PA100", "PA10", "CA5", "PA99", "PA2" }) AddPolicy(context, number);
        var service = Service(context);

        Assert.Equal(["CA5", "PA2", "PA10", "PA99", "PA100"], Numbers(await service.ListAsync()));
        Assert.Equal(["PA100", "PA99", "PA10", "PA2", "CA5"], Numbers(await service.ListAsync(new AdminPolicyQuery(Dir: "desc"))));
    }

    [Fact]
    public async Task Columns_sort_both_ways_with_ties_by_policy_number()
    {
        using var context = TestDb.Create();
        var department = new Department { Name = "Auto Claims" };
        AddPolicy(context, "PA01", first: "Zoe", last: "Adams", premium: 900m);
        var busy = AddPolicy(context, "PA02", first: "Al", last: "Young", premium: 2500m);
        AddPolicy(context, "PA03", first: "Bea", last: "Adams", premium: 900m);
        AddClaim(context, busy, department, ClaimStatus.Closed);
        AddClaim(context, busy, department, ClaimStatus.Closed);
        var service = Service(context);

        Assert.Equal(["PA02", "PA01", "PA03"], Numbers(await service.ListAsync(new AdminPolicyQuery(Sort: "premium", Dir: "desc"))));
        Assert.Equal(["PA01", "PA03", "PA02"], Numbers(await service.ListAsync(new AdminPolicyQuery(Sort: "premium"))));
        Assert.Equal(["PA03", "PA01", "PA02"], Numbers(await service.ListAsync(new AdminPolicyQuery(Sort: "holder"))));
        Assert.Equal(["PA02", "PA01", "PA03"], Numbers(await service.ListAsync(new AdminPolicyQuery(Sort: "claims", Dir: "desc"))));
    }

    [Fact]
    public async Task Search_finds_number_holder_business_car_VIN_and_address_and_needs_every_word()
    {
        using var context = TestDb.Create();
        var car = AddPolicy(context, "PA01", first: "Maria", last: "Lopez");
        var vehicle = new Vehicle { Customer = car.Customer, Year = 2021, Make = "Toyota", Model = "Camry", VIN = "4T1BF1FK5CU000777" };
        context.PolicyVehicles.Add(new PolicyVehicle { Policy = car, Vehicle = vehicle });
        var home = AddPolicy(context, "PH01", ProductLine.Homeowners, first: "James", last: "Chen");
        context.InsuredProperties.Add(new InsuredProperty { PolicyId = home.Id, Street = "12 Oak Ln", City = "Montclair", State = "NJ", Zip = "07042" });
        var business = AddPolicy(context, "GL01", ProductLine.GeneralLiability, first: "Priya", last: "Patel");
        context.InsuredBusinesses.Add(new InsuredBusiness { PolicyId = business.Id, LegalName = "Harbor Point Bistro LLC", State = "NJ" });
        context.SaveChanges();
        var service = Service(context);
        async Task<List<string>> Find(string q) => Numbers(await service.ListAsync(new AdminPolicyQuery(Q: q)));

        Assert.Equal(["PH01"], await Find("ph01"));
        Assert.Equal(["PA01"], await Find("lopez"));
        Assert.Equal(["PA01"], await Find("maria camry"));
        Assert.Empty(await Find("maria bistro"));
        Assert.Equal(["PA01"], await Find("000777"));
        Assert.Equal(["PH01"], await Find("montclair"));
        Assert.Equal(["GL01"], await Find("harbor bistro"));
    }

    [Fact]
    public async Task An_exact_policy_number_comes_first()
    {
        using var context = TestDb.Create();
        foreach (var number in new[] { "PA10", "PA11", "PA1" }) AddPolicy(context, number);

        var page = await Service(context).ListAsync(new AdminPolicyQuery(Q: "PA1"));

        Assert.Equal(["PA1", "PA10", "PA11"], Numbers(page));
    }

    [Fact]
    public async Task Status_product_and_waiting_filter_alone_and_together()
    {
        using var context = TestDb.Create();
        AddPolicy(context, "PA01");
        AddPolicy(context, "PA02", status: PolicyStatus.Cancelled);
        AddPolicy(context, "PH01", ProductLine.Homeowners, online: true);
        AddPolicy(context, "PH02", ProductLine.Homeowners, status: PolicyStatus.Cancelled);
        var service = Service(context);
        async Task<List<string>> Find(AdminPolicyQuery q) => Numbers(await service.ListAsync(q));

        Assert.Equal(["PA02", "PH02"], await Find(new AdminPolicyQuery(Status: PolicyStatus.Cancelled)));
        Assert.Equal(["PH01", "PH02"], await Find(new AdminPolicyQuery(Product: ProductLine.Homeowners)));
        Assert.Equal(["PA01", "PA02", "PH02"], await Find(new AdminPolicyQuery(Waiting: true)));
        Assert.Equal(["PH02"], await Find(new AdminPolicyQuery(Status: PolicyStatus.Cancelled, Product: ProductLine.Homeowners, Waiting: true)));
    }

    [Fact]
    public async Task Generated_policies_without_an_account_are_not_waiting_for_sign_up()
    {
        using var context = TestDb.Create();
        AddPolicy(context, "PA01");                       // issued in the app, holder not signed up yet
        AddPolicy(context, "PA02", fromHistory: true);    // generated history, never had an online account
        AddPolicy(context, "PA03", online: true);
        var service = Service(context);

        var page = await service.ListAsync();
        var waiting = await service.ListAsync(new AdminPolicyQuery(Waiting: true));

        Assert.Equal(["PA01"], Numbers(waiting));
        Assert.Equal(1, page.Stats.Waiting);
        var rows = page.Items.ToDictionary(r => r.PolicyNumber);
        Assert.Equal((null, false), (rows["PA01"].AccountEmail, rows["PA01"].FromHistory));
        Assert.Equal((null, true), (rows["PA02"].AccountEmail, rows["PA02"].FromHistory));
        Assert.Equal("pa03@test.com", rows["PA03"].AccountEmail);
    }

    [Fact]
    public async Task The_stats_are_for_all_policies_whatever_the_filter()
    {
        using var context = TestDb.Create();
        AddPolicy(context, "PA01");
        AddPolicy(context, "PA02", status: PolicyStatus.Expired, online: true);
        AddPolicy(context, "WC01", ProductLine.WorkersComp);

        var page = await Service(context).ListAsync(new AdminPolicyQuery(Q: "WC01", Status: PolicyStatus.Active));

        Assert.Equal(["WC01"], Numbers(page));
        Assert.Equal(new AdminPolicyStats(Policies: 3, Active: 2, Waiting: 2, Products: 2), page.Stats);
    }

    [Fact]
    public async Task The_dashboard_counts_on_the_server_and_agrees_with_the_assignment()
    {
        using var context = TestDb.Create();
        var department = new Department { Name = "Auto Claims" };
        var senior = new Employee
        {
            FirstName = "Sam", LastName = "Senior", Email = "sam@test.com", Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Senior, Department = department, DailyCapacity = 10,
        };
        var away = new Employee
        {
            FirstName = "Ina", LastName = "Away", Email = "ina@test.com", Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Junior, Department = department, DailyCapacity = 8, IsActive = false,
        };
        context.Employees.AddRange(senior, away);
        var mine = AddPolicy(context, "PA01", online: true);
        AddPolicy(context, "PA02");
        AddPolicy(context, "PA03", fromHistory: true);
        context.Customers.Add(new Customer { FirstName = "Old", LastName = "Copy", Email = "copy@test.com", MergedIntoCustomerId = mine.CustomerId });
        context.SaveChanges();
        AddClaim(context, mine, department, ClaimStatus.UnderReview, ClaimSeverity.High, senior);                       // 3 points
        AddClaim(context, mine, department, ClaimStatus.MoreInfoRequired, ClaimSeverity.Medium, senior);                // 1 point
        AddClaim(context, mine, department, ClaimStatus.SettlementInProgress, ClaimSeverity.Low, senior, DateTime.UtcNow); // 0.5
        AddClaim(context, mine, department, ClaimStatus.New, ClaimSeverity.Low);                                        // waiting for an adjuster
        AddClaim(context, mine, department, ClaimStatus.Closed, ClaimSeverity.High, senior);                            // closed: not counted
        var assignment = new AssignmentService(context);

        var dashboard = await new AdminDashboardService(context, assignment).GetAsync();

        Assert.Equal((3, 1), (dashboard.Customers, dashboard.CustomersOnline));
        Assert.Equal(1, dashboard.ActiveAdjusters);
        Assert.Equal(4, dashboard.OpenClaims);
        Assert.Equal(1, dashboard.OpenHighSeverity);
        Assert.Equal(1, dashboard.WaitingForAdjuster);
        Assert.Equal((3, 1), (dashboard.Policies, dashboard.WaitingForSignUp));
        var row = Assert.Single(dashboard.Workload);
        Assert.Equal(("Sam Senior", 3, 4.5m, 10), (row.Name, row.OpenClaims, row.Points, row.Capacity));
        Assert.Equal((await assignment.WorkloadsAsync())[senior.Id], row.Points);
    }
}
