using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.LossRuns;
using ClaimSphere.Api.Tests.Helpers;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 7: loss runs as of a valuation date, from the money record and status history only. Paid, still set aside and
// total cost per claim; written and earned premium and the loss ratio (on earned premium) per term.
public class LossRunTests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1);
    private static readonly DateOnly Dec31 = new(2026, 12, 31);

    private sealed class Book
    {
        public required ApplicationDbContext Context { get; init; }
        public required TestSeed Seed { get; init; }
        public LossRunService Service => new(Context);

        public Policy Policy(string number, ProductLine product, decimal? premium, DateOnly? start = null, DateOnly? end = null, Customer? holder = null)
        {
            var from = start ?? Jan1;
            var to = end ?? Dec31;
            var policy = new Policy
            {
                PolicyNumber = number, ProductLine = product, Customer = holder ?? Seed.CustomerA, State = "NJ", EffectiveDate = from, ExpirationDate = to,
                Terms = { new PolicyTerm { TermNumber = 1, EffectiveDate = from, ExpirationDate = to, WrittenPremium = premium } },
            };
            Context.Policies.Add(policy);
            Context.SaveChanges();
            return policy;
        }

        // A claim reported on `reported`, with its status changes and money rows (date, type, pot, amount).
        public Claim Claim(Policy policy, string number, DateOnly reported, (DateOnly On, ClaimStatus To)[] statuses,
            params (DateOnly On, TransactionType Type, ReserveBucket Pot, decimal Amount)[] money)
        {
            var claim = new Claim
            {
                ClaimNumber = number, Policy = policy, PolicyTermId = policy.Terms.Single().Id, Customer = policy.Customer, Department = Seed.Department,
                IncidentDate = reported.AddDays(-1), IncidentTypeLabel = "Collision", IncidentLocation = "1 Main St", IncidentDescription = number,
                CreatedAt = At(reported), Status = statuses.Last().To, EstimatedLossAmount = money.Length > 0 ? 1m : null,
                ClosedAt = statuses.Last().To == ClaimStatus.Closed ? At(statuses.Last().On) : null,
            };
            Context.Claims.Add(claim);
            ClaimStatus? previous = null;
            foreach (var (on, to) in statuses)
            {
                Context.ClaimStatusHistory.Add(new ClaimStatusChange { Claim = claim, FromStatus = previous, ToStatus = to, ChangedAt = At(on) });
                previous = to;
            }
            foreach (var (on, type, pot, amount) in money)
            {
                Context.ClaimTransactions.Add(new ClaimTransaction { Claim = claim, EffectiveDate = on, TransactionType = type, ReserveBucket = pot, Amount = amount, Reason = "test" });
            }
            Context.SaveChanges();
            return claim;
        }

        // Noon in New Jersey on that day, as UTC.
        private static DateTime At(DateOnly day) => day.ToDateTime(new TimeOnly(16, 0), DateTimeKind.Utc);
    }

    private static Book Open()
    {
        var context = TestDb.Create();
        return new Book { Context = context, Seed = TestSeed.Build(context) };
    }

    private static readonly DateOnly D0 = new(2026, 9, 6), D1 = new(2026, 9, 20), D2 = new(2026, 10, 2), D3 = new(2026, 10, 20);

    [Fact]
    public async Task A_home_claim_is_valued_as_it_stood_on_each_date()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var home = b.Policy("PH-LR", ProductLine.Homeowners, 1920m);
        var claim = b.Claim(home, "CL-FIRE", D0,
            new[] { (D0, ClaimStatus.New), (D1, ClaimStatus.Approved), (D2, ClaimStatus.SettlementInProgress), (D3, ClaimStatus.Closed) },
            (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 20840m),
            (D1, TransactionType.ReserveChange, ReserveBucket.Loss, -20840m),
            (D1, TransactionType.ReserveChange, ReserveBucket.ACV, 12657m),
            (D1, TransactionType.ReserveChange, ReserveBucket.RecoverableDepreciation, 8183m),
            (D2, TransactionType.Payment, ReserveBucket.ACV, 12657m),
            (D3, TransactionType.Payment, ReserveBucket.RecoverableDepreciation, 8183m));

        LossRunClaim Line(LossRun run) => run.Policies.Single().Terms.Single().Claims.Single();

        var reported = Line((await b.Service.BuildAsync(new(PolicyId: home.Id, AsOf: D0)))!);
        Assert.Equal((ClaimStatus.New, 0m, 20840m, 20840m), (reported.Status, reported.PaidTotal, reported.Outstanding, reported.TotalCost));

        var firstPayment = Line((await b.Service.BuildAsync(new(PolicyId: home.Id, AsOf: D2)))!);
        Assert.Equal((ClaimStatus.SettlementInProgress, 12657m, 8183m, 20840m), (firstPayment.Status, firstPayment.PaidTotal, firstPayment.Outstanding, firstPayment.TotalCost));
        Assert.Equal(new[] { 12657m }, firstPayment.Paid);   // homes show one Paid column

        var closed = Line((await b.Service.BuildAsync(new(PolicyId: home.Id, AsOf: D3)))!);
        Assert.Equal((ClaimStatus.Closed, 20840m, 0m, 20840m, D3), (closed.Status, closed.PaidTotal, closed.Outstanding, closed.TotalCost, closed.ClosedOn));

        // Before it was reported, the claim isn't on the loss run at all.
        Assert.Empty((await b.Service.BuildAsync(new(PolicyId: home.Id, AsOf: D0.AddDays(-1))))!.Policies.Single().Terms.Single().Claims);
    }

    [Fact]
    public async Task Liability_shows_defence_costs_and_workers_comp_medical_and_wages()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var gl = b.Policy("GL-LR", ProductLine.GeneralLiability, 4700m);
        b.Claim(gl, "CL-SLIP", D0, new[] { (D0, ClaimStatus.New), (D3, ClaimStatus.Closed) },
            (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 30000m), (D0, TransactionType.ReserveSet, ReserveBucket.ALAE, 8600m),
            (D2, TransactionType.Payment, ReserveBucket.ALAE, 8600m), (D3, TransactionType.Payment, ReserveBucket.Loss, 30000m));
        var wc = b.Policy("WC-LR", ProductLine.WorkersComp, 18900m);
        b.Claim(wc, "CL-BACK", D0, new[] { (D0, ClaimStatus.New), (D1, ClaimStatus.UnderReview) },
            (D0, TransactionType.ReserveSet, ReserveBucket.Medical, 6200m), (D0, TransactionType.ReserveSet, ReserveBucket.Indemnity, 3780m),
            (D2, TransactionType.Payment, ReserveBucket.Indemnity, 1260m));

        var liability = (await b.Service.BuildAsync(new(PolicyId: gl.Id, AsOf: D3)))!.Policies.Single();
        Assert.Equal(("Loss & defence ratio", true), (liability.RatioLabel, liability.IncludesDefence));
        Assert.Equal(new[] { "Paid to claimant", "Paid for defence" }, liability.PaidColumns);
        Assert.Equal(("Claimant demanded", "Claimant"), (liability.ClaimedLabel, liability.PersonLabel));
        var slip = liability.Terms.Single().Claims.Single();
        Assert.Equal(new[] { 30000m, 8600m }, slip.Paid);
        Assert.Equal(38600m, slip.TotalCost);

        var workersComp = (await b.Service.BuildAsync(new(PolicyId: wc.Id, AsOf: D3)))!.Policies.Single();
        Assert.Equal("Loss ratio", workersComp.RatioLabel);
        Assert.Equal(new[] { "Paid for medical care", "Paid as wages" }, workersComp.PaidColumns);
        Assert.Equal(("Customer claimed", "Injured employee"), (workersComp.ClaimedLabel, workersComp.PersonLabel));
        var back = workersComp.Terms.Single().Claims.Single();
        Assert.Equal(new[] { 0m, 1260m }, back.Paid);
        Assert.Equal((8720m, 9980m), (back.Outstanding, back.TotalCost));
    }

    [Fact]
    public async Task Premium_is_earned_day_by_day_and_the_loss_ratio_uses_it()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var asOf = new DateOnly(2026, 10, 23);
        var running = b.Policy("PA-RUN", ProductLine.Auto, 3420m);
        b.Claim(running, "CL-A", D0, new[] { (D0, ClaimStatus.UnderReview) }, (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 18500m));
        b.Claim(running, "CL-D", D0, new[] { (D0, ClaimStatus.New), (D1, ClaimStatus.Denied) },
            (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 21000m), (D1, TransactionType.ReserveChange, ReserveBucket.Loss, -21000m));

        var run = (await b.Service.BuildAsync(new(PolicyId: running.Id, AsOf: asOf)))!;
        var term = run.Policies.Single().Terms.Single();
        Assert.Equal(2773.48m, term.EarnedPremium);   // $3,420 × 296 of 365 days
        Assert.Equal((2, 1, 1, 1), (term.Totals.Claims, term.Totals.Open, term.Totals.Closed, term.Totals.ClosedWithoutPayment));
        Assert.Equal((18500m, 667.0m), (term.Totals.TotalCost, term.Totals.LossRatio!.Value));
        var denied = term.Claims.Single(c => c.ClaimNumber == "CL-D");
        Assert.Equal((ClaimStatus.Denied, 0m, "Denied: no payment"), (denied.Status, denied.TotalCost, denied.Note));

        // Cancelled on Mar 15: covered Jan 1 to Mar 14 (73 days).
        var cancelled = b.Policy("PA-CAN", ProductLine.Auto, 1410m);
        PolicyStatusRules.Cancel(cancelled, new DateOnly(2026, 3, 15), PolicyEndReason.CustomerRequest);
        b.Context.SaveChanges();
        var cut = (await b.Service.BuildAsync(new(PolicyId: cancelled.Id, AsOf: asOf)))!.Policies.Single().Terms.Single();
        Assert.Equal((282.00m, true), (cut.EarnedPremium, cut.CutShort));

        // No premium recorded: no earned premium and no ratio.
        var unpriced = b.Policy("PA-NONE", ProductLine.Auto, null);
        var none = (await b.Service.BuildAsync(new(PolicyId: unpriced.Id, AsOf: asOf)))!.Policies.Single().Terms.Single();
        Assert.Equal(((decimal?)null, (decimal?)null), (none.EarnedPremium, none.Totals.LossRatio));
    }

    [Fact]
    public async Task A_customer_loss_run_covers_their_policies_and_leaves_out_terms_not_started()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var car = b.Policy("PA-CUST", ProductLine.Auto, 1680m);
        var home = b.Policy("PH-CUST", ProductLine.Homeowners, 1920m, new DateOnly(2026, 10, 21), new DateOnly(2027, 10, 20));
        b.Policy("PA-OTHER", ProductLine.Auto, 999m, holder: b.Seed.CustomerB);

        var today = await b.Service.BuildAsync(new(CustomerId: b.Seed.CustomerA.Id, AsOf: new DateOnly(2026, 10, 23)));
        Assert.Equal(new[] { "PA-CUST", "PH-CUST" }, today!.Policies.Select(p => p.PolicyNumber).Where(n => n.EndsWith("CUST")));
        Assert.DoesNotContain(today.Policies, p => p.PolicyNumber == "PA-OTHER");
        Assert.Equal(15.78m, today.Policies.Single(p => p.PolicyNumber == "PH-CUST").Terms.Single().EarnedPremium);   // 3 days of 365

        var sep30 = await b.Service.BuildAsync(new(CustomerId: b.Seed.CustomerA.Id, AsOf: new DateOnly(2026, 9, 30)));
        Assert.DoesNotContain(sep30!.Policies, p => p.PolicyNumber == "PH-CUST");   // its term hadn't started
        Assert.Contains(sep30.Policies, p => p.Id == car.Id);
        Assert.Equal(new[] { "PA-CUST", "PH-CUST" }, sep30.PolicyNumbers.Where(n => n.EndsWith("CUST")));
        Assert.Contains(new LossRunLeftOut("PH-CUST", "hadn't started by Sep 30, 2026"), sep30.LeftOut);
        Assert.Null(await b.Service.BuildAsync(new()));
    }

    [Fact]
    public async Task The_csv_has_one_row_per_claim_with_the_same_numbers()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var gl = b.Policy("GL-CSV", ProductLine.GeneralLiability, 4700m);
        b.Claim(gl, "CL-1", D0, new[] { (D0, ClaimStatus.New) },
            (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 15000m), (D0, TransactionType.ReserveSet, ReserveBucket.ALAE, 5000m),
            (D1, TransactionType.Payment, ReserveBucket.ALAE, 1200m));
        var run = (await b.Service.BuildAsync(new(PolicyId: gl.Id, AsOf: D3)))!;

        var lines = LossRunService.Csv(run).TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Insured,Valued as of,Policy,Product,State,Term", lines[0]);
        Assert.Contains("Claimant or injured employee,Coverage and limit,Customer claimed or claimant demanded,Status", lines[0]);
        Assert.EndsWith("Paid by insurer,Paid for defence (ALAE),Paid for medical care,Paid as wages (indemnity),Recovered,Still to pay,Total cost", lines[0]);
        Assert.Contains("GL-CSV,General Liability,NJ,1,New,2026-01-01,2026-12-31,4700.00,", lines[1]);
        Assert.EndsWith("CL-1,2026-09-05,2026-09-06,Collision,,,,New,,1200.00,1200.00,,,0.00,18800.00,20000.00", lines[1]);
        Assert.Equal($"loss-run_GL-CSV_{D3:yyyy-MM-dd}.csv", LossRunService.FileName(run));
    }

    [Fact]
    public async Task Each_claim_shows_what_was_claimed_and_its_coverage_and_each_term_its_coverages()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var car = b.Policy("PA-COV", ProductLine.Auto, 1680m);
        var term = car.Terms.Single();
        var collision = new PolicyCoverage { Policy = car, PolicyTerm = term, CoverageType = CoverageType.Collision, IsIncluded = true, Limit = 50000m, Deductible = 500m };
        var injury = new PolicyCoverage { Policy = car, PolicyTerm = term, CoverageType = CoverageType.BodilyInjuryLiability, IsIncluded = true, PerPersonLimit = 50000m, PerAccidentLimit = 100000m };
        var roadside = new PolicyCoverage { Policy = car, PolicyTerm = term, CoverageType = CoverageType.RoadsideMobility, IsIncluded = false };
        b.Context.PolicyCoverages.AddRange(collision, injury, roadside);
        var claim = b.Claim(car, "CL-COV", D0, new[] { (D0, ClaimStatus.New) }, (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 4200m));
        claim.ReportedLossAmount = 4800m;
        b.Context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = collision });
        var gl = b.Policy("GL-COV", ProductLine.GeneralLiability, 4700m);
        var slip = b.Claim(gl, "CL-DEMAND", D0, new[] { (D0, ClaimStatus.New) }, (D0, TransactionType.ReserveSet, ReserveBucket.Loss, 15000m));
        slip.ReportedLossAmount = 1m;
        slip.ThirdPartyClaimant = new ThirdPartyClaimant { Name = "Ana Ruiz", DemandAmount = 45000m };
        b.Context.SaveChanges();

        var autoRun = (await b.Service.BuildAsync(new(PolicyId: car.Id, AsOf: D3)))!.Policies.Single().Terms.Single();
        var line = autoRun.Claims.Single();
        Assert.Equal((4800m, "Collision · $50,000 (deductible $500)", (string?)null), (line.Claimed!.Value, line.Coverage, line.Person));
        Assert.Contains(new LossRunCoverage("Bodily Injury Liability", "$50,000 per person / $100,000 per accident", true), autoRun.Coverages);
        Assert.Contains(autoRun.Coverages, c => c.Limit == "not included" && !c.Included);

        // On liability the claimant's demand is what was claimed, not the amount on the report.
        var demand = (await b.Service.BuildAsync(new(PolicyId: gl.Id, AsOf: D3)))!.Policies.Single().Terms.Single().Claims.Single();
        Assert.Equal((45000m, "Ana Ruiz", (string?)null), (demand.Claimed!.Value, demand.Person, demand.Coverage));
    }

    [Fact]
    public async Task The_search_finds_policies_and_customers_by_any_part_and_leaves_out_merged_records()
    {
        using var book = new BookScope(Open());
        var b = book.Book;
        var bistro = b.Policy("GL-SRCH", ProductLine.GeneralLiability, 4700m);
        b.Context.InsuredBusinesses.Add(new InsuredBusiness { PolicyId = bistro.Id, LegalName = "Harbor Point Bistro LLC", Industry = "Restaurant" });
        var merged = new Customer { FirstName = "Ann", LastName = "Test", Email = "ann.old@test.com", MergedIntoCustomerId = b.Seed.CustomerA.Id };
        b.Context.Customers.Add(merged);
        b.Context.SaveChanges();

        var byBusiness = await b.Service.SearchAsync(customers: false, "bistro");
        Assert.Equal(new LossRunMatch(bistro.Id, "GL-SRCH · Ann Test · Harbor Point Bistro LLC", "General Liability · NJ · Active"), byBusiness.Single());
        Assert.Equal(bistro.Id, (await b.Service.SearchAsync(false, "gl-srch")).Single().Id);
        Assert.All(await b.Service.SearchAsync(false, "ann test"), m => Assert.Contains("Ann Test", m.Title));
        Assert.Empty(await b.Service.SearchAsync(false, "nobody"));

        var byPolicy = await b.Service.SearchAsync(customers: true, "GL-SRCH");
        Assert.Equal(b.Seed.CustomerA.Id, byPolicy.Single().Id);
        Assert.StartsWith("ann@test.com · Policies ", byPolicy.Single().Detail);
        Assert.Equal(b.Seed.CustomerB.Id, (await b.Service.SearchAsync(true, "BO@TEST")).Single().Id);
        Assert.DoesNotContain(await b.Service.SearchAsync(true, "ann"), m => m.Id == merged.Id);

        for (var i = 0; i < 10; i++) b.Policy($"PA-MANY{i}", ProductLine.Auto, 100m);
        Assert.Equal(LossRunService.SearchLimit, (await b.Service.SearchAsync(false, "many")).Count);
    }

    private sealed class BookScope : IDisposable
    {
        public BookScope(Book book) => Book = book;
        public Book Book { get; }
        public void Dispose() => Book.Context.Dispose();
    }
}
