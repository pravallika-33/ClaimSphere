using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;

namespace ClaimSphere.DataGen;

// Stage 8c: the claims on one policy term. How many depends on the product and how long the term was in force (yearly
// rates below); when, on the season (home claims up in Jul–Sep, car claims up in Dec–Feb) and on the made-up storm of
// summer 2025. Each claim is played out like a real one, with its status history and money record (per pot) matching:
// reported a few days after the loss, reviewed, approved or denied, paid, closed. Anything dated after the run's date
// hasn't happened yet, so recent claims are still open in the status they had reached.
public sealed class ClaimMaker
{
    public static readonly DateOnly StormFrom = new(2025, 8, 12), StormTo = new(2025, 9, 5);

    private readonly ApplicationDbContext _db;
    private readonly Dice _dice;
    private readonly DateOnly _upTo;
    private readonly int _runId;
    private readonly Func<object, DateOnly, object> _created;
    private readonly IReadOnlyDictionary<ProductFamily, int> _departments;
    private int _serial;

    public int Claims { get; private set; }

    public ClaimMaker(ApplicationDbContext db, Dice dice, DateOnly upTo, int runId, Func<object, DateOnly, object> created,
        IReadOnlyDictionary<ProductFamily, int> departments)
    {
        _db = db;
        _dice = dice;
        _upTo = upTo;
        _runId = runId;
        _created = created;
        _departments = departments;
    }

    // Claims a year per policy (cars, workers' comp: per car or employee).
    private static double YearlyRate(ProductLine product) => product switch
    {
        // Cars: about 14 claims per 100 cars a year (collision, theft, glass, liability together), as at real insurers.
        ProductLine.Auto => 0.14, ProductLine.CommercialAuto => 0.18,
        ProductLine.Homeowners => 0.065, ProductLine.Condo => 0.04, ProductLine.Renters => 0.035, ProductLine.DwellingFire => 0.06,
        ProductLine.GeneralLiability => 0.09, ProductLine.ProfessionalLiability => 0.045, ProductLine.Cyber => 0.06,
        ProductLine.EmploymentPractices => 0.055, ProductLine.DirectorsAndOfficers => 0.03, ProductLine.MedicalMalpractice => 0.07,
        ProductLine.WorkersComp => 0.045,
        _ => 0,
    };

    public void ForTerm(Policy policy, PolicyTerm term, List<PolicyCoverage> coverages, Customer customer, int units)
    {
        var last = term.ExpirationDate;
        if (_upTo < last) last = _upTo;
        if (policy.CancelledOn is { } cancelled && cancelled.AddDays(-1) < last) last = cancelled.AddDays(-1);
        if (last < term.EffectiveDate) return;
        var family = BusinessNumbers.FamilyOf(policy.ProductLine);

        var years = (last.DayNumber - term.EffectiveDate.DayNumber + 1) / 365.0;
        var count = Poisson(YearlyRate(policy.ProductLine) * Math.Max(1, units) * years);
        for (var i = 0; i < count; i++) Make(policy, term, coverages, customer, SeasonalDay(family, term.EffectiveDate, last), storm: false);

        // The 2025 storm: wind, falling trees and roofs, for homes in New Jersey and New York.
        if (family == ProductFamily.Property && policy.State is "NJ" or "NY" && term.EffectiveDate <= StormTo && last >= StormFrom
            && _dice.Chance(policy.ProductLine == ProductLine.Renters ? 0.04 : 0.11))
        {
            var from = term.EffectiveDate > StormFrom ? term.EffectiveDate : StormFrom;
            var to = last < StormTo ? last : StormTo;
            Make(policy, term, coverages, customer, _dice.Day(from, to), storm: true);
        }
    }

    private int Poisson(double mean)
    {
        var limit = Math.Exp(-mean);
        var product = _dice.Next();
        var n = 0;
        while (product > limit) { n++; product *= _dice.Next(); }
        return n;
    }

    private DateOnly SeasonalDay(ProductFamily family, DateOnly from, DateOnly to)
    {
        while (true)
        {
            var day = _dice.Day(from, to);
            var weight = family switch
            {
                ProductFamily.Property when day.Month is 7 or 8 or 9 => 1.35,
                ProductFamily.Auto when day.Month is 12 or 1 or 2 => 1.15,
                _ => 1.0,
            };
            if (_dice.Next() * 1.35 < weight) return day;
        }
    }

    // One claim's story: the loss, then dated status changes and money rows; only what happened by the run's date is kept.
    private Story StoryFor(Policy policy, List<PolicyCoverage> coverages, bool storm) => BusinessNumbers.FamilyOf(policy.ProductLine) switch
    {
        ProductFamily.Auto => AutoStory(policy, coverages),
        ProductFamily.Property => PropertyStory(policy, coverages, storm),
        ProductFamily.Liability => LiabilityStory(policy, coverages),
        _ => WorkersCompStory(policy, coverages),
    };

    // Stage 10 (datagen live): one claim reported right now, with the same stories as the history but only the report
    // itself: status New and the first money set aside. LiveMode takes the later steps one at a time. The claim's
    // status history and its live "claim reported" event come from the app's own save.
    public Claim ReportNow(Policy policy, PolicyTerm term, List<PolicyCoverage> coverages, string claimNumber, DateTime now)
    {
        var family = BusinessNumbers.FamilyOf(policy.ProductLine);
        var story = StoryFor(policy, coverages, storm: false);
        var today = BusinessClock.DateOn(now);
        var lossDay = today.AddDays(-_dice.Between(0, family == ProductFamily.Liability ? 30 : 3));
        if (lossDay < term.EffectiveDate) lossDay = term.EffectiveDate;
        // A lawsuit, if it comes, comes months later.
        if (story.Liability is { } suit)
        {
            suit.LawsuitFiled = false;
            suit.LawsuitFiledOn = null;
        }

        var claim = NewClaim(policy, term, policy.Customer, family, story, lossDay, now, claimNumber);
        claim.Status = ClaimStatus.New;
        if (story.Coverage is not null) _db.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = story.Coverage });
        foreach (var (pot, amount) in story.FirstReserves.Where(r => r.Amount != 0m))
        {
            _db.ClaimTransactions.Add(new ClaimTransaction
            {
                Claim = claim, TransactionType = TransactionType.ReserveSet, ReserveBucket = pot, Amount = amount,
                EffectiveDate = today, CreatedAt = now, Reason = "Claim reported",
            });
        }
        _db.Claims.Add(claim);
        Claims++;
        return claim;
    }

    private void Make(Policy policy, PolicyTerm term, List<PolicyCoverage> coverages, Customer customer, DateOnly lossDay, bool storm)
    {
        var family = BusinessNumbers.FamilyOf(policy.ProductLine);
        var story = StoryFor(policy, coverages, storm);

        var reportedDay = lossDay.AddDays(family switch
        {
            ProductFamily.Auto => _dice.Between(0, 3),
            ProductFamily.Property => _dice.Between(1, 7),
            ProductFamily.Liability => _dice.Between(7, 120),
            _ => _dice.Between(1, 5),
        });
        // A claims-made policy covers claims made while it runs.
        if (Products.IsClaimsMade(policy.ProductLine) && reportedDay > term.ExpirationDate) reportedDay = term.ExpirationDate.AddDays(-_dice.Between(0, 20));
        if (reportedDay < lossDay) reportedDay = lossDay;
        if (reportedDay > _upTo) return;
        var reported = At(reportedDay, _dice.Between(13, 22));

        var claim = NewClaim(policy, term, customer, family, story, lossDay, reported, $"TMP{_runId}-{++_serial}");
        if (story.Claimant is not null) _created(story.Claimant, reportedDay);
        // A lawsuit is filed one to four months after the claim; one not filed yet by the run's date isn't mentioned.
        if (story.Liability is { LawsuitFiled: true } suit)
        {
            var filed = reportedDay.AddDays(_dice.Between(30, 120));
            if (filed <= _upTo) suit.LawsuitFiledOn = filed;
            else suit.LawsuitFiled = false;
        }
        if (story.Coverage is not null) _db.ClaimCoverages.Add((ClaimCoverage)_created(new ClaimCoverage { Claim = claim, PolicyCoverage = story.Coverage }, reportedDay));

        // The timeline: (when, status or null, money row or null).
        var events = new List<(DateTime At, ClaimStatus? Status, ClaimTransaction? Money)>();
        void Status(DateTime at, ClaimStatus status) => events.Add((at, status, null));
        void Money(DateTime at, TransactionType type, ReserveBucket pot, decimal amount, string reason)
        {
            if (amount != 0m) events.Add((at, null, new ClaimTransaction { Claim = claim, TransactionType = type, ReserveBucket = pot, Amount = amount, Reason = reason }));
        }

        Status(reported, ClaimStatus.New);
        foreach (var (pot, amount) in story.FirstReserves) Money(reported, TransactionType.ReserveSet, pot, amount, "Claim reported");
        var t = reported.AddHours(_dice.Between(2, 40));
        Status(t, ClaimStatus.UnderReview);
        if (_dice.Chance(0.15))
        {
            t = t.AddDays(_dice.Between(2, 7));
            Status(t, ClaimStatus.MoreInfoRequired);
            t = t.AddDays(_dice.Between(2, 10));
            Status(t, ClaimStatus.UnderReview);
        }
        var decideDays = family switch
        {
            ProductFamily.Auto => _dice.Between(3, 10), ProductFamily.Property => _dice.Between(7, 20),
            ProductFamily.Liability => _dice.Between(30, 180), _ => _dice.Between(5, 15),
        };
        if (_dice.Chance(0.12)) decideDays = (int)(decideDays * _dice.Between(2.0m, 3.0m));
        var decided = reported.AddDays(decideDays);
        if (decided < t) decided = t.AddHours(4);

        if (story.Denied is { } why)
        {
            Status(decided, ClaimStatus.Denied);
            foreach (var (pot, amount) in story.FirstReserves) Money(decided, TransactionType.ReserveChange, pot, -amount, "Claim denied");
            claim.DecisionReason = why;
        }
        else
        {
            Status(decided, ClaimStatus.Approved);
            // The reserve becomes what will really be paid, pot by pot.
            foreach (var pot in story.FirstReserves.Select(r => r.Pot).Union(story.Payments.Select(p => p.Pot)).Distinct())
            {
                var change = story.Payments.Where(p => p.Pot == pot).Sum(p => p.Amount) - story.FirstReserves.Where(r => r.Pot == pot).Sum(r => r.Amount);
                Money(decided, TransactionType.ReserveChange, pot, change, "Evaluation finished");
            }
            var settling = decided.AddDays(_dice.Between(0, 3));
            Status(settling, ClaimStatus.SettlementInProgress);
            var paidAt = settling;
            foreach (var (pot, amount, afterDays, reason) in story.Payments)
            {
                var at = settling.AddDays(afterDays).AddHours(_dice.Between(0, 6));
                Money(at, TransactionType.Payment, pot, amount, reason);
                if (at > paidAt) paidAt = at;
            }
            Status(paidAt.AddDays(_dice.Between(1, 5)), ClaimStatus.Closed);
            if (story.Recovery > 0m) Money(paidAt.AddDays(_dice.Between(30, 180)), TransactionType.Recovery, ReserveBucket.Loss, story.Recovery, "Recovered from the other driver's insurer");
            claim.DecisionType = story.Partial ? DecisionType.Partial : DecisionType.Full;
            claim.DecisionReason = story.Partial ? "Paid less the deductible and what the policy doesn't cover." : "Covered; paid as evaluated.";
        }

        var cutoff = At(_upTo.AddDays(1), 4);   // the end of the run's day (New Jersey)
        var kept = events.Where(e => e.At < cutoff).OrderBy(e => e.At).ToList();
        ClaimStatus? previous = null;
        foreach (var e in kept)
        {
            if (e.Status is { } status)
            {
                _db.ClaimStatusHistory.Add(new ClaimStatusChange { Claim = claim, FromStatus = previous, ToStatus = status, ChangedAt = e.At });
                previous = status;
                if (status == ClaimStatus.Closed) claim.ClosedAt = e.At;
            }
            else
            {
                e.Money!.EffectiveDate = BusinessClock.DateOn(e.At);
                e.Money.CreatedAt = e.At;
                _db.ClaimTransactions.Add(e.Money);
            }
        }
        claim.Status = previous ?? ClaimStatus.New;
        if (claim.Status is ClaimStatus.New or ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired)
        {
            claim.DecisionType = null;
            claim.DecisionReason = null;
        }
        else if (claim.Status != ClaimStatus.Denied)
        {
            claim.PayableAmount = story.Payments.Where(p => p.Pot is not (ReserveBucket.ALAE)).Sum(p => p.Amount);
        }
        _db.Claims.Add((Claim)_created(claim, reportedDay));
        Claims++;
    }

    private Claim NewClaim(Policy policy, PolicyTerm term, Customer customer, ProductFamily family, Story story, DateOnly lossDay,
        DateTime reported, string claimNumber) => new()
    {
        ClaimNumber = claimNumber, Policy = policy, PolicyTerm = term, Customer = customer, DepartmentId = _departments[family],
        GenerationRunId = _runId, IncidentType = story.Type, IncidentTypeLabel = story.Label, IncidentDescription = story.Description,
        IncidentDate = lossDay, IncidentTime = new TimeOnly(_dice.Between(6, 22), _dice.Pick(new[] { 0, 15, 30, 45 })),
        IncidentLocation = story.Location, EstimatedLossAmount = story.Estimate, ReportedLossAmount = story.Claimed,
        PoliceReportStatus = story.PoliceReport ? PoliceReportStatus.Available : PoliceReportStatus.NotAvailable,
        Severity = story.Total < 5000m ? ClaimSeverity.Low : story.Total < 25000m ? ClaimSeverity.Medium : ClaimSeverity.High,
        CreatedAt = reported, Auto = story.Auto, Property = story.Property, Liability = story.Liability, WorkersComp = story.WorkersComp,
        ClaimantType = story.Claimant is null ? ClaimantType.Insured : ClaimantType.ThirdParty, ThirdPartyClaimant = story.Claimant,
    };

    private static DateTime At(DateOnly day, int hourUtc) => day.ToDateTime(new TimeOnly(hourUtc % 24, 0), DateTimeKind.Utc);

    private sealed record Story(IncidentType Type, string Label, string Description, string Location, decimal Estimate, decimal Claimed,
        decimal Total, bool PoliceReport, PolicyCoverage? Coverage, List<(ReserveBucket Pot, decimal Amount)> FirstReserves,
        List<(ReserveBucket Pot, decimal Amount, int AfterDays, string Reason)> Payments, string? Denied = null, bool Partial = false,
        decimal Recovery = 0m, AutoClaimDetails? Auto = null, PropertyClaimDetails? Property = null, LiabilityClaimDetails? Liability = null,
        WorkersCompClaimDetails? WorkersComp = null, ThirdPartyClaimant? Claimant = null);

    private decimal Amount(params (decimal Min, decimal Max, double Weight)[] buckets)
    {
        var (min, max) = _dice.Weighted(buckets.Select(b => ((b.Min, b.Max), b.Weight)).ToArray());
        return Dice.Round(_dice.Between(min, max), 10m);
    }

    private static PolicyCoverage? Find(List<PolicyCoverage> coverages, CoverageType type) => coverages.FirstOrDefault(c => c.CoverageType == type);

    private string Town(Policy policy) => policy.InsuredProperty is { } home ? $"{home.Street}, {home.City}, {home.State} {home.Zip}"
        : $"{_dice.Pick(new[] { "Route 9", "Main St", "Route 1", "Broad St", "Park Ave", "Highway 35" })}, {policy.State}";

    private Story AutoStory(Policy policy, List<PolicyCoverage> coverages)
    {
        var car = _dice.Pick(policy.PolicyVehicles.Select(v => v.Vehicle).ToList());
        var (type, label, coverageType) = _dice.Weighted(
            ((IncidentType.CollisionWithVehicleOrObject, "Collision", CoverageType.Collision), 58),
            ((IncidentType.Theft, "Theft", CoverageType.Comprehensive), 7),
            ((IncidentType.WeatherOrNaturalEvent, "Hail or storm damage", CoverageType.Comprehensive), 11),
            ((IncidentType.Vandalism, "Vandalism", CoverageType.Comprehensive), 7),
            ((IncidentType.DamageToAnothersProperty, "Damaged another car", CoverageType.PropertyDamageLiability), 10),
            ((IncidentType.AnotherPersonInjured, "Another driver injured", CoverageType.BodilyInjuryLiability), 7));
        var coverage = Find(coverages, coverageType);
        var liability = coverageType is CoverageType.PropertyDamageLiability or CoverageType.BodilyInjuryLiability;
        var loss = coverageType == CoverageType.BodilyInjuryLiability
            ? Amount((3000m, 15000m, 55), (15000m, 50000m, 35), (50000m, 120000m, 10))
            : Math.Min(Amount((800m, 4000m, 45), (4000m, 10000m, 35), (10000m, 25000m, 15), (25000m, 45000m, 5)), Math.Max(2000m, car.VehicleValue));
        var claimed = Dice.Round(loss * _dice.Between(0.9m, 1.3m), 10m);
        var deductible = liability ? 0m : coverage?.Deductible ?? 0m;
        var details = new AutoClaimDetails
        {
            Vehicle = car, OwnVehicleDamaged = !liability || _dice.Chance(0.6), OtherPropertyDamaged = coverageType == CoverageType.PropertyDamageLiability,
            OtherPersonInjured = coverageType == CoverageType.BodilyInjuryLiability, NeededTowingOrRental = loss > 6000m && _dice.Chance(0.5),
            DamagedArea = _dice.Pick(new[] { "Front", "Rear", "Driver side", "Passenger side", "Roof", "Windshield" }),
        };
        var first = new List<(ReserveBucket, decimal)> { (ReserveBucket.Loss, Dice.Round(claimed * 0.9m, 10m)) };
        var description = $"{label} involving the {car.Year} {car.Make} {car.Model}.";
        var location = Town(policy);
        if (coverage is null || !coverage.IsIncluded)
            return new(type, label, description, location, first[0].Item2, claimed, 0m, type == IncidentType.CollisionWithVehicleOrObject, coverage, first, new(),
                Denied: $"{CoverageComponents.Label(coverageType)} isn't on this policy.", Auto: details);
        if (_dice.Chance(0.05))
            return new(type, label, description, location, first[0].Item2, claimed, 0m, true, coverage, first, new(),
                Denied: "The damage wasn't caused by the reported event.", Auto: details);
        var paid = Math.Max(0m, loss - deductible);
        var payments = paid == 0m ? new List<(ReserveBucket, decimal, int, string)>() : new() { (ReserveBucket.Loss, paid, _dice.Between(1, 12), "Repair payment") };
        var recovery = coverageType == CoverageType.Collision && paid > 0m && _dice.Chance(0.12) ? Dice.Round(paid * _dice.Between(0.5m, 1m), 10m) : 0m;
        return new(type, label, description, location, first[0].Item2, claimed, paid, type is IncidentType.CollisionWithVehicleOrObject or IncidentType.Theft,
            coverage, first, payments, Partial: deductible > 0m, Recovery: recovery, Auto: details);
    }

    private Story PropertyStory(Policy policy, List<PolicyCoverage> coverages, bool storm)
    {
        var home = policy.InsuredProperty!;
        var renter = policy.ProductLine == ProductLine.Renters;
        var (type, label) = storm
            ? _dice.Weighted(((IncidentType.WeatherOrNaturalEvent, "Storm: roof damage"), 50), ((IncidentType.WeatherOrNaturalEvent, "Storm: fallen tree"), 30),
                ((IncidentType.WeatherOrNaturalEvent, "Storm: wind damage"), 20))
            : _dice.Weighted(((IncidentType.WeatherOrNaturalEvent, "Wind or hail damage"), 35), ((IncidentType.OtherOrNotSure, "Water damage from a burst pipe"), 25),
                ((IncidentType.Theft, "Burglary"), 15), ((IncidentType.Fire, "Fire or smoke damage"), 12), ((IncidentType.Vandalism, "Vandalism"), 5),
                ((IncidentType.OtherOrNotSure, "Other damage"), 8));
        var belongingsOnly = renter || type == IncidentType.Theft;
        var coverage = Find(coverages, belongingsOnly ? CoverageType.PersonalProperty : CoverageType.Dwelling) ?? Find(coverages, CoverageType.PersonalProperty);
        var loss = storm ? Amount((4000m, 12000m, 50), (12000m, 30000m, 40), (30000m, 70000m, 10))
            : Amount((2000m, 10000m, 55), (10000m, 30000m, 30), (30000m, 80000m, 12), (80000m, 200000m, 3));
        if (coverage?.Limit is { } limit && loss > limit) loss = limit;
        var claimed = Dice.Round(loss * _dice.Between(0.95m, 1.35m), 10m);
        var deductible = Find(coverages, CoverageType.Dwelling)?.Deductible ?? coverage?.Deductible ?? 500m;
        var details = new PropertyClaimDetails
        {
            InsuredProperty = home, HouseDamaged = !belongingsOnly, BelongingsDamaged = belongingsOnly || _dice.Chance(0.3),
            OtherStructuresDamaged = label.Contains("tree") && _dice.Chance(0.5), StayedElsewhere = loss > 30000m && !belongingsOnly,
            SafeToLiveIn = loss < 30000m, FireDepartmentCalled = type == IncidentType.Fire,
        };
        var first = new List<(ReserveBucket, decimal)> { (ReserveBucket.Loss, Dice.Round(claimed * 0.9m, 10m)) };
        var description = $"{label} at the insured {(renter ? "apartment" : "home")}.";
        var location = $"{home.Street}, {home.City}, {home.State} {home.Zip}";
        if (_dice.Chance(storm ? 0.03 : 0.08))
            return new(type, label, description, location, first[0].Item2, claimed, 0m, false, coverage, first, new(),
                Denied: label.Contains("Water") ? "Gradual leak over time isn't covered." : "The damage isn't covered by the policy.", Property: details);
        // Paid now at actual cash value; the held-back depreciation once the repair is done (most do it within months).
        var paid = Math.Max(0m, loss - deductible);
        var depreciation = Dice.Round(paid * _dice.Between(0.10m, 0.30m), 10m);
        var payments = new List<(ReserveBucket, decimal, int, string)>();
        if (paid > 0m) payments.Add((ReserveBucket.ACV, paid - depreciation, _dice.Between(1, 10), "Actual cash value"));
        if (paid > 0m && _dice.Chance(0.75)) payments.Add((ReserveBucket.RecoverableDepreciation, depreciation, _dice.Between(40, 160), "Held-back depreciation after repair"));
        return new(type, label, description, location, first[0].Item2, claimed, paid, type is IncidentType.Theft or IncidentType.Vandalism, coverage, first, payments,
            Partial: true, Property: details);
    }

    private Story LiabilityStory(Policy policy, List<PolicyCoverage> coverages)
    {
        var (type, label, allegation, coverageType) = policy.ProductLine switch
        {
            ProductLine.GeneralLiability => _dice.Weighted(
                ((IncidentType.PremisesInjury, "Customer slipped and fell", LiabilityAllegation.BodilyInjury, CoverageType.BodilyInjuryAndPropertyDamage), 60),
                ((IncidentType.DamageToAnothersProperty, "Damaged a customer's property", LiabilityAllegation.PropertyDamage, CoverageType.BodilyInjuryAndPropertyDamage), 25),
                ((IncidentType.ProductDefect, "Product caused an injury", LiabilityAllegation.BodilyInjury, CoverageType.BodilyInjuryAndPropertyDamage), 10),
                ((IncidentType.OtherOrNotSure, "Advertising complaint", LiabilityAllegation.AdvertisingInjury, CoverageType.PersonalAndAdvertisingInjury), 5)),
            ProductLine.ProfessionalLiability => (IncidentType.ProfessionalError, "Client says advice was wrong", LiabilityAllegation.ProfessionalError, CoverageType.ProfessionalLiability),
            ProductLine.Cyber => (IncidentType.DataBreach, "Customer data exposed", LiabilityAllegation.DataBreach, CoverageType.NetworkSecurityAndPrivacyLiability),
            ProductLine.EmploymentPractices => _dice.Weighted(
                ((IncidentType.EmploymentAction, "Former employee claims wrongful termination", LiabilityAllegation.WrongfulTermination, CoverageType.EmploymentPracticesLiability), 60),
                ((IncidentType.EmploymentAction, "Discrimination complaint", LiabilityAllegation.DiscriminationOrHarassment, CoverageType.EmploymentPracticesLiability), 40)),
            ProductLine.DirectorsAndOfficers => (IncidentType.ManagementDecision, "Investors challenge a board decision", LiabilityAllegation.ManagementDecision, CoverageType.DirectorsAndOfficersSideC),
            _ => (IncidentType.MedicalTreatment, "Patient alleges a treatment error", LiabilityAllegation.MedicalTreatment, CoverageType.MedicalProfessionalLiability),
        };
        var coverage = Find(coverages, coverageType);
        var big = policy.ProductLine != ProductLine.GeneralLiability;
        var loss = big ? Amount((10000m, 75000m, 55), (75000m, 250000m, 35), (250000m, 600000m, 10))
            : Amount((3000m, 25000m, 65), (25000m, 100000m, 27), (100000m, 350000m, 8));
        var lawsuit = loss > 40000m && _dice.Chance(0.6);
        var defence = Dice.Round(loss * _dice.Between(lawsuit ? 0.25m : 0.10m, lawsuit ? 0.50m : 0.25m), 10m);
        var demand = Dice.Round(loss * _dice.Between(1.3m, 2.5m), 1000m);
        var claimant = new ThirdPartyClaimant
        {
            Name = $"{_dice.Pick(Places.FirstNames)} {_dice.Pick(Places.LastNames)}", DemandAmount = demand,
            RepresentedByAttorney = lawsuit || _dice.Chance(0.3),
        };
        claimant.AttorneyName = claimant.RepresentedByAttorney ? $"{_dice.Pick(Places.LastNames)} & {_dice.Pick(Places.LastNames)} LLP" : null;
        var details = new LiabilityClaimDetails
        {
            Allegation = allegation, LawsuitFiled = lawsuit, DefenseCounsel = lawsuit ? $"{_dice.Pick(Places.LastNames)} Law Group" : null,
        };
        var first = new List<(ReserveBucket, decimal)> { (ReserveBucket.Loss, Dice.Round(loss * _dice.Between(0.8m, 1.2m), 100m)), (ReserveBucket.ALAE, Dice.Round(defence * 0.8m, 100m)) };
        var description = $"{label}. {(lawsuit ? "A lawsuit was filed." : "Handled without a lawsuit.")}";
        // Defence bills come in over the months; about a quarter end with no payment to the claimant (dismissed).
        var dismissed = _dice.Chance(0.25);
        var payments = new List<(ReserveBucket, decimal, int, string)>();
        var bills = lawsuit ? 4 : 2;
        for (var i = 0; i < bills; i++) payments.Add((ReserveBucket.ALAE, Dice.Round(defence / bills, 10m), _dice.Between(10, 60) * (i + 1), "Defence invoice"));
        if (!dismissed) payments.Add((ReserveBucket.Loss, loss, _dice.Between(lawsuit ? 90 : 20, lawsuit ? 420 : 120), "Settlement with the claimant"));
        var story = new Story(type, label, description, Town(policy), first[0].Item2, demand, loss + defence, false, coverage, first, payments,
            Partial: false, Liability: details, Claimant: claimant);
        return story;
    }

    private Story WorkersCompStory(Policy policy, List<PolicyCoverage> coverages)
    {
        var business = policy.InsuredBusiness;
        var lostTime = _dice.Chance(0.3);
        var (injury, label, body) = _dice.Weighted(
            ((WorkInjuryType.StrainOrSprain, "Strain lifting at work", "Lower back"), 35), ((WorkInjuryType.Cut, "Cut at work", "Hand"), 20),
            ((WorkInjuryType.Fracture, "Fall at work", "Wrist"), 12), ((WorkInjuryType.Bruise, "Struck by an object", "Shoulder"), 13),
            ((WorkInjuryType.Burn, "Burn at work", "Arm"), 8), ((WorkInjuryType.RepetitiveMotion, "Repetitive strain", "Wrist"), 12));
        var medical = lostTime ? Amount((5000m, 15000m, 60), (15000m, 45000m, 35), (45000m, 90000m, 5)) : Amount((500m, 3000m, 70), (3000m, 9000m, 30));
        var days = lostTime ? _dice.Between(5, 120) : 0;
        var wages = Dice.Round(days * _dice.Between(100m, 160m), 10m);
        var details = new WorkersCompClaimDetails
        {
            InjuredEmployeeName = $"{_dice.Pick(Places.FirstNames)} {_dice.Pick(Places.LastNames)}", Injury = injury, BodyPart = body,
            JobTitle = business?.Industry switch { "Restaurant" => "Line cook", "Construction" => "Carpenter", "Landscaping" => "Crew member", "Retail store" => "Sales associate", _ => "Staff member" },
            LostTime = lostTime, LostTimeDays = lostTime ? days : null,
        };
        var first = new List<(ReserveBucket, decimal)> { (ReserveBucket.Medical, Dice.Round(medical * 0.9m, 100m)) };
        if (lostTime) first.Add((ReserveBucket.Indemnity, Dice.Round(wages * 0.9m, 100m)));
        var payments = new List<(ReserveBucket, decimal, int, string)> { (ReserveBucket.Medical, medical, _dice.Between(5, 40), "Medical bills") };
        if (lostTime)
        {
            var parts = Math.Max(1, days / 14);
            for (var i = 0; i < parts; i++) payments.Add((ReserveBucket.Indemnity, Dice.Round(wages / parts, 10m), 14 * (i + 1), "Wage benefits"));
        }
        var location = business is null ? Town(policy) : $"{business.LegalName}, {policy.State}";
        var story = new Story(lostTime ? IncidentType.WorkplaceInjury : IncidentType.WorkplaceInjury, label, $"{label}: {body.ToLowerInvariant()}{(lostTime ? $", off work {days} days" : ", medical only")}.",
            location, first.Sum(f => f.Item2), medical + wages, medical + wages, false, Find(coverages, CoverageType.WorkersCompensation), first, payments, WorkersComp: details);
        return _dice.Chance(0.06) ? story with { Denied = "The injury didn't happen at work.", Payments = new() } : story;
    }
}
