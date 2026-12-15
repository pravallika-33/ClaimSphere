using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 4c: valuing a home claim item by item (wear, worth today), the claim's one deductible, what
// is paid now and held back until the repair, and the two payments with their money record.
public class HomeEvaluationTests
{
    private const int Cabinets = 1, Countertops = 2, Fixtures = 3, Walls = 4, Paint = 5, Cleaning = 11;
    private const int SmallAppliances = 15, Textiles = 16, Food = 18, Furniture = 12;

    private sealed record Setup(TestSeed Seed, Claim Claim, ClaimCoverage Dwelling, ClaimCoverage Belongings, ClaimCoverage LossOfUse,
        ClaimEvaluationService Evaluation, ClaimSettlementService Settlement, ClaimsController Controller);

    // Jordan's kitchen fire (CL17): PH01's coverages, the claim under review with verification done and the
    // contractor's estimate reviewed.
    private static async Task<Setup> BuildAsync(ApplicationDbContext context, SettlementBasis belongingsBasis = SettlementBasis.ReplacementCost)
    {
        var seed = TestSeed.Build(context);
        var policy = new Policy
        {
            PolicyNumber = "PH-EVAL", Customer = seed.CustomerA, ProductLine = ProductLine.Homeowners, IsActive = true,
            EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31), CoverageLimit = 385000m, Deductible = 1000m,
            InsuredProperty = new InsuredProperty { Street = "48 Maple Avenue", City = "Edison", State = "NJ", Zip = "08817", YearBuilt = 1998, ReplacementCost = 385000m, RoofYear = 2015 },
        };
        policy.Terms.Add(new PolicyTerm { TermNumber = 1, EffectiveDate = policy.EffectiveDate, ExpirationDate = policy.ExpirationDate });
        PolicyCoverage Coverage(CoverageType type, decimal limit, decimal? deductible = null) => new()
        {
            Policy = policy, PolicyTerm = policy.Terms.Single(), CoverageType = type, IsIncluded = true, Limit = limit, Deductible = deductible,
        };
        var dwelling = Coverage(CoverageType.Dwelling, 385000m, 1000m);
        dwelling.ExtendedReplacementPercent = 25;
        var belongings = Coverage(CoverageType.PersonalProperty, 192500m);
        belongings.SettlementBasis = belongingsBasis;
        var lossOfUse = Coverage(CoverageType.LossOfUse, 77000m);
        lossOfUse.LimitMonths = 24;
        context.Policies.Add(policy);
        context.PolicyCoverages.AddRange(dwelling, belongings, lossOfUse);

        var claim = new Claim
        {
            ClaimNumber = "CL-HOME", Policy = policy, Customer = seed.CustomerA, Department = seed.Department, AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.Fire, IncidentTypeLabel = "Fire or smoke", IncidentDescription = "Kitchen fire.",
            IncidentDate = new DateOnly(2026, 10, 18), IncidentTime = new TimeOnly(19, 40), IncidentLocation = "48 Maple Avenue, Edison, NJ 08817",
            EstimatedLossAmount = 18500m, PoliceReportStatus = PoliceReportStatus.NotAvailable, Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.High, VerificationCompletedAt = DateTime.UtcNow,
            Property = new PropertyClaimDetails { InsuredProperty = policy.InsuredProperty, HouseDamaged = true, BelongingsDamaged = true,
                StayedElsewhere = true, StayedElsewhereSince = new DateOnly(2026, 10, 18) },
        };
        var cDwelling = new ClaimCoverage { Claim = claim, PolicyCoverage = dwelling };
        var cBelongings = new ClaimCoverage { Claim = claim, PolicyCoverage = belongings };
        var cLossOfUse = new ClaimCoverage { Claim = claim, PolicyCoverage = lossOfUse };
        context.Claims.Add(claim);
        context.ClaimCoverages.AddRange(cDwelling, cBelongings, cLossOfUse);
        context.ClaimDocuments.Add(new ClaimDocument
        {
            Claim = claim, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "maple-ave-contractor-estimate.pdf",
            StoragePath = "x", ReviewStatus = DocumentReviewStatus.Reviewed,
        });
        await context.SaveChangesAsync();

        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        var evaluation = new ClaimEvaluationService(context, logger, new RepairBenchmarkService(context), Options.Create(new EvaluationOptions()));
        return new Setup(seed, claim, cDwelling, cBelongings, cLossOfUse, evaluation, new ClaimSettlementService(context, logger), controller);
    }

    private static EvaluationLineRequest Item(ClaimCoverage coverage, string description, decimal cost, int kind, decimal? age) =>
        new(coverage.Id, description, null, cost, EvaluationLineStatus.Supported, null, null, null, null, ItemLifespanId: kind, AgeYears: age);

    private static EvaluationLineRequest Expense(ClaimCoverage coverage, string description, decimal cost, DateOnly? date = null) =>
        new(coverage.Id, description, null, cost, EvaluationLineStatus.Supported, null, null, null, null, ExpenseDate: date);

    private static async Task AddAsync(Setup s, EvaluationLineRequest request)
    {
        var result = await s.Evaluation.AddLineAsync(s.Claim, request, s.Seed.Adjuster.Id);
        Assert.True(result.Success, result.ErrorMessage);
    }

    // The contractor's estimate, the belongings and the hotel, as in the 4c plan.
    private static async Task AddJordansItemsAsync(Setup s)
    {
        await AddAsync(s, Item(s.Dwelling, "Kitchen cabinets, upper and lower", 7800m, Cabinets, 12));
        await AddAsync(s, Item(s.Dwelling, "Countertop (laminate)", 1650m, Countertops, 12));
        await AddAsync(s, Item(s.Dwelling, "Range hood and electrical outlet", 980m, Fixtures, 6));
        await AddAsync(s, Item(s.Dwelling, "Drywall repair, walls and ceiling", 2400m, Walls, 28));
        await AddAsync(s, Item(s.Dwelling, "Smoke cleaning and deodorizing", 2850m, Cleaning, null));
        await AddAsync(s, Item(s.Dwelling, "Prime and paint", 1820m, Paint, 4));
        await AddAsync(s, Item(s.Belongings, "Microwave and toaster", 450m, SmallAppliances, 3));
        await AddAsync(s, Item(s.Belongings, "Food in the fridge and pantry", 300m, Food, null));
        await AddAsync(s, Item(s.Belongings, "Kitchen curtains and towels", 250m, Textiles, 5));
        await AddAsync(s, Expense(s.LossOfUse, "Hotel, 21 nights at $140", 2940m, new DateOnly(2026, 11, 8)));
        await AddAsync(s, Expense(s.LossOfUse, "Extra meal costs", 400m));
    }

    private static async Task<decimal> PotAsync(ApplicationDbContext context, Claim claim, ReserveBucket pot)
    {
        var rows = await context.ClaimTransactions.Where(t => t.ClaimId == claim.Id && t.ReserveBucket == pot).ToListAsync();
        return ClaimLedger.Totals(rows, DateOnly.MaxValue).Outstanding;
    }

    [Fact]
    public async Task Jordans_kitchen_fire_pays_12657_now_and_holds_back_8183_until_the_repair()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        await AddJordansItemsAsync(s);

        var result = await s.Evaluation.GetAsync(s.Claim);
        var dwelling = result.Evaluations.Single(e => e.CoverageType == CoverageType.Dwelling);
        Assert.Equal(17500m, dwelling.SupportedLossAmount);
        Assert.Equal(7848m, dwelling.DepreciationTotal);
        Assert.Equal(9652m, dwelling.ActualCashValueTotal);
        Assert.Equal(1000m, dwelling.DeductibleApplied);
        Assert.Equal(8652m, dwelling.PayableAmount);
        Assert.Equal(7848m, dwelling.HeldBackAmount);
        var belongings = result.Evaluations.Single(e => e.CoverageType == CoverageType.PersonalProperty);
        Assert.Equal((335m, 665m, 0m, 665m, 335m),
            (belongings.DepreciationTotal, belongings.ActualCashValueTotal, belongings.DeductibleApplied, belongings.PayableAmount, belongings.HeldBackAmount));
        // Curtains: 5 years of a 5-year lifespan, held at the 80% maximum.
        var curtains = belongings.Lines.Single(l => l.Description.StartsWith("Kitchen curtains"));
        Assert.Equal((80m, true, 200m, 50m), (curtains.WearPercent, curtains.WearCapped, curtains.Depreciation, curtains.ActualCashValue));
        var hotel = result.Evaluations.Single(e => e.CoverageType == CoverageType.LossOfUse);
        Assert.Equal((0m, 3340m, 0m), (hotel.DepreciationTotal, hotel.PayableAmount, hotel.HeldBackAmount));
        Assert.Equal((12657m, 8183m, 20840m), (result.Home!.PayNow, result.Home.HeldBack, result.Home.TotalIfRepaired));
        Assert.True(result.CanFinalize, string.Join(" ", result.FinalizeBlockers));

        Assert.True((await s.Evaluation.FinalizeAsync(s.Claim, new FinalizeEvaluationRequest(null), s.Seed.Adjuster.Id)).Success);
        var claim = await context.Claims.SingleAsync(c => c.Id == s.Claim.Id);
        Assert.Equal((12657m, 8183m), (claim.PayableAmount, claim.HeldBackAmount));
        Assert.Equal(12657m, await PotAsync(context, claim, ReserveBucket.ACV));
        Assert.Equal(8183m, await PotAsync(context, claim, ReserveBucket.RecoverableDepreciation));
        Assert.Equal(0m, await PotAsync(context, claim, ReserveBucket.Loss));
        Assert.Equal(DecisionType.Full, (await s.Evaluation.GetAsync(claim)).DerivedDecisionType);
        Assert.True(await s.Evaluation.IsFinalizedAndCurrentAsync(claim));
    }

    [Fact]
    public async Task Wear_is_capped_at_80_percent_and_the_adjuster_can_set_another_with_a_reason()
    {
        Assert.Equal(60m, HomeValuation.WearPercent(20, 12, null));
        Assert.Equal(80m, HomeValuation.WearPercent(5, 9, null));
        Assert.Equal(0m, HomeValuation.WearPercent(null, 10, null));
        Assert.Equal(95m, HomeValuation.WearPercent(20, 2, 95m));

        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        var noReason = await s.Evaluation.AddLineAsync(s.Claim,
            Item(s.Dwelling, "Cabinets in poor condition", 1000m, Cabinets, 2) with { WearPercentOverride = 70m }, s.Seed.Adjuster.Id);
        Assert.Equal("Explain why the wear is different (internal).", noReason.ErrorMessage);
        await AddAsync(s, Item(s.Dwelling, "Cabinets in poor condition", 1000m, Cabinets, 2)
            with { WearPercentOverride = 70m, WearOverrideReason = "Water damage from years before the fire." });
        var line = (await s.Evaluation.GetAsync(s.Claim)).Evaluations.Single().Lines.Single();
        Assert.Equal((70m, 700m, 300m), (line.WearPercent, line.Depreciation, line.ActualCashValue));

        var noAge = await s.Evaluation.AddLineAsync(s.Claim, Item(s.Dwelling, "Paint", 500m, Paint, null), s.Seed.Adjuster.Id);
        Assert.Equal("Enter the item's age in years.", noAge.ErrorMessage);
        var wrongKind = await s.Evaluation.AddLineAsync(s.Claim, Item(s.Dwelling, "Sofa", 900m, Furniture, 3), s.Seed.Adjuster.Id);
        Assert.Equal("That kind of item doesn't belong to Dwelling.", wrongKind.ErrorMessage);
    }

    [Fact]
    public void The_one_deductible_moves_on_to_the_next_coverage_and_never_to_loss_of_use()
    {
        var dwelling = new PolicyCoverage { CoverageType = CoverageType.Dwelling, Limit = 300000m };
        var belongings = new PolicyCoverage { CoverageType = CoverageType.PersonalProperty, Limit = 100000m, SettlementBasis = SettlementBasis.ReplacementCost };
        var lossOfUse = new PolicyCoverage { CoverageType = CoverageType.LossOfUse, Limit = 50000m };

        var money = HomeValuation.Allocate(new[] { (lossOfUse, 2000m, 0m), (belongings, 1500m, 500m), (dwelling, 1000m, 400m) }, 1000m);

        var house = money.Single(m => m.Type == CoverageType.Dwelling);
        var things = money.Single(m => m.Type == CoverageType.PersonalProperty);
        var hotel = money.Single(m => m.Type == CoverageType.LossOfUse);
        Assert.Equal((600m, 0m, 400m), (house.Deductible, house.PayNow, house.HeldBack));
        Assert.Equal((400m, 600m, 500m), (things.Deductible, things.PayNow, things.HeldBack));
        Assert.Equal((0m, 2000m, 0m), (hotel.Deductible, hotel.PayNow, hotel.HeldBack));
    }

    [Fact]
    public void Limits_cap_both_payments_and_dwelling_adds_its_extended_replacement()
    {
        var dwelling = new PolicyCoverage { CoverageType = CoverageType.Dwelling, Limit = 10000m, ExtendedReplacementPercent = 25 };
        Assert.Equal(12500m, HomeValuation.Cap(dwelling));

        var money = HomeValuation.Allocate(new[] { (dwelling, 20000m, 4000m) }, 1000m).Single();
        Assert.Equal((12500m, 0m, true), (money.PayNow, money.HeldBack, money.LimitApplied));
    }

    [Fact]
    public async Task Belongings_on_actual_cash_value_never_pay_the_wear()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context, SettlementBasis.ActualCashValue);
        await AddAsync(s, Item(s.Belongings, "Microwave and toaster", 450m, SmallAppliances, 3));

        var belongings = (await s.Evaluation.GetAsync(s.Claim)).Evaluations.Single();
        Assert.Equal((315m, 0m), (belongings.ActualCashValueTotal, belongings.HeldBackAmount));
    }

    [Fact]
    public async Task A_hotel_bill_after_the_loss_of_use_months_is_a_warning()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        await AddAsync(s, Expense(s.LossOfUse, "Hotel", 900m, new DateOnly(2029, 1, 5)));

        Assert.Contains((await s.Evaluation.GetAsync(s.Claim)).Home!.Warnings, w => w.Contains("after the 24 months Loss of Use covers"));
    }

    private static async Task<Claim> ApprovedAndFirstPaymentAsync(ApplicationDbContext context, Setup s)
    {
        await AddJordansItemsAsync(s);
        Assert.True((await s.Evaluation.FinalizeAsync(s.Claim, new FinalizeEvaluationRequest(null), s.Seed.Adjuster.Id)).Success);
        var claim = await context.Claims.SingleAsync(c => c.Id == s.Claim.Id);
        claim.Status = ClaimStatus.Approved;
        claim.DecisionType = DecisionType.Full;
        await context.SaveChangesAsync();
        Assert.Null(await s.Settlement.StartAsync(claim, s.Seed.Adjuster.Id));
        Assert.Null(await s.Settlement.RecordAsync(claim, new RecordSettlementRequest(12657m, SettlementMethod.BankTransfer, "BT-55120", null), s.Seed.Adjuster.Id));
        return claim;
    }

    [Fact]
    public async Task After_the_first_payment_the_held_back_amount_waits_for_the_final_invoice()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        var claim = await ApprovedAndFirstPaymentAsync(context, s);

        var proof = await context.ClaimPendingDocuments.SingleAsync(p => p.ClaimId == claim.Id);
        Assert.Equal(ClaimDocumentType.RepairInvoice, proof.DocumentType);
        Assert.Equal(180, (proof.DueAt - proof.PromisedAt).Days);
        Assert.Equal(8183m, (await context.ClaimSettlements.SingleAsync()).HeldBackAmount);
        Assert.Equal(0m, await PotAsync(context, claim, ReserveBucket.ACV));
        Assert.StartsWith("The held-back amount is waiting for proof of repair", await s.Settlement.CloseAsync(claim));
        Assert.Equal("Wait for the customer's final repair invoice before paying the held-back amount.",
            await s.Settlement.RecordSecondPaymentAsync(claim, new SecondPaymentRequest(17500m, 1000m, 8183m, SettlementMethod.BankTransfer, null, null), s.Seed.Adjuster.Id));

        // The invoice arrives (the upload marks the promise received).
        proof.ReceivedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();
        Assert.Equal(8183m, await s.Settlement.SuggestedSecondPaymentAsync(claim, 17500m, 1000m));
        Assert.Equal(6683m, await s.Settlement.SuggestedSecondPaymentAsync(claim, 16000m, 1000m));
        Assert.StartsWith("The second payment can't be more than",
            await s.Settlement.RecordSecondPaymentAsync(claim, new SecondPaymentRequest(16000m, 1000m, 8183m, SettlementMethod.BankTransfer, null, null), s.Seed.Adjuster.Id));
        Assert.Equal("Explain in the internal note why the second payment is less than suggested.",
            await s.Settlement.RecordSecondPaymentAsync(claim, new SecondPaymentRequest(16000m, 1000m, 6000m, SettlementMethod.BankTransfer, null, null), s.Seed.Adjuster.Id));
        Assert.Null(await s.Settlement.RecordSecondPaymentAsync(claim,
            new SecondPaymentRequest(16000m, 1000m, 6683m, SettlementMethod.BankTransfer, "BT-60011", null), s.Seed.Adjuster.Id));

        Assert.Null(await s.Settlement.CloseAsync(claim));
        Assert.Equal(ClaimStatus.Closed, claim.Status);
        var totals = ClaimLedger.Totals(await context.ClaimTransactions.Where(t => t.ClaimId == claim.Id).ToListAsync(), DateOnly.MaxValue);
        Assert.Equal((0m, 12657m + 6683m), (totals.Outstanding, totals.Paid));
    }

    [Fact]
    public async Task With_no_proof_by_the_due_date_the_claim_closes_without_the_held_back_amount()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        var claim = await ApprovedAndFirstPaymentAsync(context, s);

        Assert.StartsWith("The final repair invoice is due",
            await s.Settlement.CloseWithoutHeldBackAsync(claim, "Customer decided not to rebuild the kitchen.", s.Seed.Adjuster.Id));
        var proof = await context.ClaimPendingDocuments.SingleAsync();
        proof.DueAt = DateTime.UtcNow.AddDays(-1);
        await context.SaveChangesAsync();
        Assert.Equal("Explain why the held-back amount isn't paid (at least 10 characters).",
            await s.Settlement.CloseWithoutHeldBackAsync(claim, "no", s.Seed.Adjuster.Id));

        Assert.Null(await s.Settlement.CloseWithoutHeldBackAsync(claim, "Customer decided not to rebuild the kitchen.", s.Seed.Adjuster.Id));
        Assert.Equal(ClaimStatus.Closed, claim.Status);
        Assert.NotNull(proof.WaivedAt);
        Assert.Equal(0m, await PotAsync(context, claim, ReserveBucket.RecoverableDepreciation));
        var settlement = await context.ClaimSettlements.SingleAsync();
        Assert.NotNull(settlement.HeldBackReleasedAt);
        Assert.True(CustomerSettlementDto.From(settlement).HeldBack!.NotPaid);
        Assert.Contains(await context.ActivityLogs.ToListAsync(), a => a.Action == ActivityAction.HeldBackReleased);
    }

    [Fact]
    public async Task A_car_claim_settles_in_one_payment_as_before()
    {
        using var context = TestDb.Create();
        var s = await BuildAsync(context);
        var car = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = s.Seed.VehicleA, OwnVehicleDamaged = true }, ClaimNumber = "CL-CAR", Policy = s.Seed.PolicyA,
            Customer = s.Seed.CustomerA, Department = s.Seed.Department, AssignedEmployee = s.Seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentDescription = "Test", IncidentLocation = "Edison", IncidentDate = new DateOnly(2026, 9, 1), Status = ClaimStatus.Approved,
            PayableAmount = 850m, DecisionType = DecisionType.Full,
        };
        context.Claims.Add(car);
        await context.SaveChangesAsync();

        Assert.Null(await s.Settlement.StartAsync(car, s.Seed.Adjuster.Id));
        Assert.Null(await s.Settlement.RecordAsync(car, new RecordSettlementRequest(850m, SettlementMethod.Check, null, null), s.Seed.Adjuster.Id));
        Assert.Empty(await context.ClaimPendingDocuments.Where(p => p.ClaimId == car.Id).ToListAsync());
        Assert.Null(await s.Settlement.CloseAsync(car));
        Assert.All(await context.ClaimTransactions.Where(t => t.ClaimId == car.Id).ToListAsync(), t => Assert.Equal(ReserveBucket.Loss, t.ReserveBucket));
    }
}
