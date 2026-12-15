using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// The admin enters a policy as the insurer issued it: a stand-in for the insurer's policy system,
// which ClaimSphere doesn't run (no quotes, prices or payments). The policyholder record waits
// for its holder to sign up and add the policy with its number and date of birth (C1).
public class PolicyIssueService
{
    public const int MaxDaysBack = 60;
    public const int MinAge = 16;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;
    private readonly INumberGenerator _numbers;
    private readonly IVinDecoder? _decoder;
    private readonly CustomerNotifier? _notifier;

    public PolicyIssueService(ApplicationDbContext context, IActivityLogger activityLogger, INumberGenerator numbers,
        IVinDecoder? decoder = null, CustomerNotifier? notifier = null)
    {
        _context = context;
        _activityLogger = activityLogger;
        _numbers = numbers;
        _decoder = decoder;
        _notifier = notifier;
    }

    private static DateOnly Today => BusinessClock.Today;   // US Eastern (stage 6)

    // Stage 8d: "Waiting for sign-up" = no online account yet and issued in the app. Policies from the generated
    // history never had online accounts; they show "No online account" instead.
    public static readonly Expression<Func<Policy, bool>> WaitingForSignUp =
        p => p.Customer.AwaitingSignUp && p.GenerationRunId == null;

    public static readonly int[] PageSizes = [25, 50, 100];

    // Stage 8d: the admin Policies page, one page at a time. Search, filters, sorting and paging run in SQL; the
    // stats are for all policies, so they don't change while the admin filters (as before).
    public async Task<AdminPolicyPage> ListAsync(AdminPolicyQuery? query = null)
    {
        query ??= new AdminPolicyQuery();
        var pageSize = PageSizes.Contains(query.PageSize) ? query.PageSize : PageSizes[0];
        var page = Math.Max(1, query.Page);
        var today = Today;

        var policies = _context.Policies.AsNoTracking();
        if (query.Status is { } status) policies = policies.Where(p => p.Status == status);
        if (query.Product is { } product) policies = policies.Where(p => p.ProductLine == product);
        if (query.Waiting) policies = policies.Where(WaitingForSignUp);

        // Every word must match the number, the holder, the business, a car on the policy now or the home address.
        var search = (query.Q ?? string.Empty).Trim().ToLower();
        foreach (var word in search.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var matching = PoliciesMatching(word, today);
            policies = policies.Where(p => matching.Contains(p.Id));
        }

        var total = await policies.CountAsync();
        var ids = await Sorted(policies, query.Sort, string.Equals(query.Dir, "desc", StringComparison.OrdinalIgnoreCase), search)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => p.Id).ToListAsync();

        var rows = await _context.Policies.AsNoTracking().AsSplitQuery()
            .Include(p => p.Customer)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.InsuredProperty)
            .Include(p => p.InsuredBusiness)
            .Where(p => ids.Contains(p.Id))
            .ToListAsync();
        // Each policy's latest premium and claim count (stage 5), for this page only.
        var premiums = await _context.PolicyTerms.AsNoTracking().Where(t => ids.Contains(t.PolicyId))
            .GroupBy(t => t.PolicyId)
            .Select(g => new { PolicyId = g.Key, Premium = g.OrderByDescending(t => t.TermNumber).Select(t => t.WrittenPremium).First() })
            .ToDictionaryAsync(x => x.PolicyId, x => x.Premium);
        var claimCounts = await _context.Claims.AsNoTracking().Where(c => ids.Contains(c.PolicyId)).GroupBy(c => c.PolicyId)
            .Select(g => new { PolicyId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.PolicyId, x => x.Count);

        var byId = rows.ToDictionary(p => p.Id);
        var items = ids.Select(id => byId[id]).Select(p => new AdminPolicyRow(
            p.Id, p.PolicyNumber, $"{p.Customer.FirstName} {p.Customer.LastName}", p.Customer.DateOfBirth,
            p.EffectiveDate, p.ExpirationDate, p.Status == PolicyStatus.Active,
            p.PolicyVehicles.Where(pv => pv.CoveredUntil is null || pv.CoveredUntil >= today)
                .Select(pv => new AdminPolicyCar(pv.Vehicle.DisplayName, pv.Vehicle.VIN)).ToList(),
            p.Customer.AwaitingSignUp ? null : p.Customer.Email,
            p.ProductLine, p.InsuredProperty?.DisplayAddress,
            premiums.GetValueOrDefault(p.Id), claimCounts.GetValueOrDefault(p.Id), p.InsuredBusiness?.LegalName,
            p.State, p.Status, p.CancelledOn, p.EndReason, FromHistory: p.GenerationRunId != null)).ToList();

        var all = _context.Policies.AsNoTracking();
        var stats = new AdminPolicyStats(
            await all.CountAsync(),
            await all.CountAsync(p => p.Status == PolicyStatus.Active),
            await all.CountAsync(WaitingForSignUp),
            await all.Select(p => p.ProductLine).Distinct().CountAsync());
        return new AdminPolicyPage(items, total, page, pageSize, stats);
    }

    // The policies one search word finds. Each place is searched on its own and the answers are combined (UNION),
    // inside the same SQL statement: one condition with OR across five joined tables took about 2 seconds on Azure
    // SQL Basic.
    private IQueryable<int> PoliciesMatching(string word, DateOnly today) =>
        _context.Policies.Where(p => p.PolicyNumber.ToLower().Contains(word)).Select(p => p.Id)
            .Union(_context.Policies.Where(p => p.Customer.FirstName.ToLower().Contains(word)
                || p.Customer.LastName.ToLower().Contains(word)).Select(p => p.Id))
            .Union(_context.InsuredBusinesses.Where(b => b.LegalName.ToLower().Contains(word)).Select(b => b.PolicyId))
            .Union(_context.InsuredProperties.Where(h => h.Street.ToLower().Contains(word) || h.City.ToLower().Contains(word)
                || h.State.ToLower().Contains(word) || h.Zip.Contains(word)).Select(h => h.PolicyId))
            .Union(_context.PolicyVehicles.Where(pv => (pv.CoveredUntil == null || pv.CoveredUntil >= today)
                && (pv.Vehicle.VIN.ToLower().Contains(word) || pv.Vehicle.Make.ToLower().Contains(word)
                    || pv.Vehicle.Model.ToLower().Contains(word) || pv.Vehicle.Year.ToString().Contains(word)))
                .Select(pv => pv.PolicyId));

    // The order for a column heading. An exact policy number comes first; ties go by policy number in natural order
    // (PA2 before PA10, PA99 before PA100).
    private static IQueryable<Policy> Sorted(IQueryable<Policy> policies, string? sort, bool descending, string search)
    {
        IOrderedQueryable<Policy>? ordered = search.Length > 0
            ? policies.OrderByDescending(p => p.PolicyNumber.ToLower() == search)
            : null;
        IOrderedQueryable<Policy>? byColumn = sort?.ToLowerInvariant() switch
        {
            "product" => By(policies, ordered, p => p.ProductLine, descending),
            "holder" => By(policies, By(policies, ordered, p => p.Customer.LastName, descending), p => p.Customer.FirstName, descending),
            "start" => By(policies, ordered, p => p.EffectiveDate, descending),
            "premium" => By(policies, ordered,
                p => p.Terms.OrderByDescending(t => t.TermNumber).Select(t => (decimal?)t.WrittenPremium).FirstOrDefault(), descending),
            "claims" => By(policies, ordered, p => p.Claims.Count, descending),
            "status" => By(policies, ordered, p => p.Status, descending),
            _ => null,
        };
        return byColumn is null ? ByNumber(policies, ordered, descending) : ByNumber(policies, byColumn, false);
    }

    private static IOrderedQueryable<Policy> By<TKey>(IQueryable<Policy> policies, IOrderedQueryable<Policy>? ordered,
        Expression<Func<Policy, TKey>> key, bool descending) =>
        ordered is null
            ? descending ? policies.OrderByDescending(key) : policies.OrderBy(key)
            : descending ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

    private static IOrderedQueryable<Policy> ByNumber(IQueryable<Policy> policies, IOrderedQueryable<Policy>? ordered, bool descending) =>
        By(policies, By(policies, By(policies, ordered, p => p.PolicyNumber.Substring(0, 2), descending),
            p => p.PolicyNumber.Length, descending), p => p.PolicyNumber, descending);

    // The New policy form's coverage section for a product: the coverages it offers on that date, in order,
    // with the amounts to ask for and the standard values (CoverageForms).
    public async Task<List<CoverageFormItem>> CoverageFormAsync(ProductLine product, DateOnly? from)
    {
        var day = from ?? Today;
        var offered = await _context.CoverageDefinitions.AsNoTracking()
            .Where(d => d.ProductLine == product && d.IsActive && d.EffectiveDate <= day)
            .Select(d => d.CoverageType)
            .ToListAsync();
        return offered.Order().Select(CoverageForms.For).ToList();
    }

    // The policy a VIN is on now, as "PA01 (Jordan Rivera)", or null.
    public async Task<string?> InsuredOnAsync(string vin, DateOnly from)
    {
        var link = await _context.PolicyVehicles.AsNoTracking().Include(pv => pv.Policy).ThenInclude(p => p.Customer)
            .Where(pv => pv.Vehicle.VIN == vin && pv.Policy.IsActive && pv.Policy.ExpirationDate >= from
                && (pv.CoveredUntil == null || pv.CoveredUntil >= from))
            .FirstOrDefaultAsync();
        return link is null ? null : $"{link.Policy.PolicyNumber} ({link.Policy.Customer.FirstName} {link.Policy.Customer.LastName})";
    }

    // Stage 6: the person a new policy is for, if ClaimSphere already knows their email. A record with a login
    // wins over one still waiting for sign-up; merged records are left out. The date of birth must match too:
    // one email belongs to one person.
    public async Task<HolderMatch> FindHolderAsync(string? email, DateOnly? dateOfBirth)
    {
        var address = email?.Trim().ToLower();
        if (string.IsNullOrEmpty(address) || dateOfBirth is null) return new HolderMatch(null, null);
        var records = await _context.Customers
            .Where(c => c.MergedIntoCustomerId == null && c.Email.ToLower() == address)
            .OrderBy(c => c.AwaitingSignUp).ThenBy(c => c.Id)
            .ToListAsync();
        if (records.FirstOrDefault(c => c.DateOfBirth == dateOfBirth) is { } same) return new HolderMatch(same, null);
        if (records.FirstOrDefault(c => c.DateOfBirth is not null) is { DateOfBirth: { } born } other)
        {
            return new HolderMatch(null,
                $"This email belongs to {other.FirstName} {other.LastName}, born {born.ToString("MMM d, yyyy", Us)}. Check the date of birth. " +
                "If this is a different person, use their own email: one email belongs to one person.");
        }
        // Known only without a date of birth: they confirm it themselves when they add the policy (as before).
        return new HolderMatch(null, null);
    }

    // For the New policy form: who an email and date of birth belong to, and their policies.
    public async Task<HolderLookup> LookupHolderAsync(string? email, DateOnly? dateOfBirth)
    {
        var (known, clash) = await FindHolderAsync(email, dateOfBirth);
        if (clash is not null) return new HolderLookup("clash", null, false, new(), clash);
        if (known is null) return new HolderLookup("new", null, false, new(), null);
        var policies = await _context.Policies.AsNoTracking().Where(p => p.CustomerId == known.Id)
            .OrderBy(p => p.PolicyNumber).Select(p => p.PolicyNumber).ToListAsync();
        return new HolderLookup("existing", $"{known.FirstName} {known.LastName}", !known.AwaitingSignUp, policies, null);
    }

    // The car a VIN belongs to, if ClaimSphere has seen it before, and the last policy it was on.
    public async Task<string?> KnownVehicleAsync(string vin)
    {
        var vehicle = await _context.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.VIN == vin);
        if (vehicle is null) return null;
        var last = await _context.PolicyVehicles.AsNoTracking().Include(pv => pv.Policy)
            .Where(pv => pv.VehicleId == vehicle.Id)
            .OrderByDescending(pv => pv.Policy.ExpirationDate).FirstOrDefaultAsync();
        if (last is null) return vehicle.DisplayName;
        var until = last.CoveredUntil ?? last.Policy.CancelledOn ?? last.Policy.ExpirationDate;
        return $"{vehicle.DisplayName}, on {last.Policy.PolicyNumber} until {until.ToString("MMM d, yyyy", Us)}";
    }

    // The policy a home is on from a date, as "PH01 (Jordan Rivera, until Dec 31, 2026)", or null (stage 6).
    public async Task<string?> HomeInsuredOnAsync(string? street, string? zip, DateOnly from)
    {
        var key = HomeDetails.StreetKey(street);
        if (key.Length == 0 || string.IsNullOrWhiteSpace(zip)) return null;
        var zipCode = zip.Trim();
        var candidates = await _context.Policies.AsNoTracking().Include(p => p.Customer).Include(p => p.InsuredProperty)
            .Where(p => p.InsuredProperty != null && p.InsuredProperty.Zip == zipCode && p.IsActive && p.ExpirationDate >= from)
            .ToListAsync();
        var hit = candidates.FirstOrDefault(p => HomeDetails.StreetKey(p.InsuredProperty!.Street) == key);
        return hit is null ? null
            : $"{hit.PolicyNumber} ({hit.Customer.FirstName} {hit.Customer.LastName}, until {hit.ExpirationDate.ToString("MMM d, yyyy", Us)})";
    }

    public async Task<(Policy? Policy, Dictionary<string, string> Errors)> IssueAsync(IssuePolicyInput input)
    {
        // Stage 6: the policy, its holder, cars or home, and its activity-log row are saved together or not at all.
        var result = await _context.AllOrNothingAsync(() => IssueCoreAsync(input), r => r.Policy is not null);
        if (result.Policy is not null && _notifier is not null) await _notifier.PolicyIssuedAsync(result.Policy.Id);
        return result;
    }

    private async Task<(Policy? Policy, Dictionary<string, string> Errors)> IssueCoreAsync(IssuePolicyInput input)
    {
        var errors = new Dictionary<string, string>();
        var first = input.FirstName?.Trim();
        var last = input.LastName?.Trim();
        if (string.IsNullOrEmpty(first)) errors["firstName"] = "Enter the holder's first name.";
        if (string.IsNullOrEmpty(last)) errors["lastName"] = "Enter the holder's last name.";
        var email = input.Email?.Trim();
        if (string.IsNullOrEmpty(email)) errors["email"] = "Enter the holder's email address. The policy number is sent there.";
        else if (!System.Net.Mail.MailAddress.TryCreate(email, out _) || !email.Contains('.')) errors["email"] = "Enter a valid email address.";
        if (input.DateOfBirth is not { } dob) errors["dateOfBirth"] = "Enter the holder's date of birth.";
        else if (dob.AddYears(MinAge) > (input.StartDate ?? Today)) errors["dateOfBirth"] = $"The policyholder must be at least {MinAge}.";

        if (input.StartDate is not { } start) errors["startDate"] = "Enter the start date.";
        else if (start < Today.AddDays(-MaxDaysBack)) errors["startDate"] = $"A policy can't start more than {MaxDaysBack} days back.";
        if (input.EndDate is not { } end) errors["endDate"] = "Enter the end date.";
        else if (input.StartDate is { } s && (end <= s || end > s.AddYears(2))) errors["endDate"] = "The end date must be after the start, within two years.";

        // The form issues Personal Auto and Homeowners; the other products' policies come from the data
        // generator (stage 5).
        if (input.ProductLine is not (ProductLine.Auto or ProductLine.Homeowners))
        {
            errors["productLine"] = "The New policy form issues Personal Auto and Homeowners policies.";
            return (null, errors);
        }
        if (input.Premium is < 0m) errors["premium"] = "The premium can't be negative.";
        var coverages = await BuildCoveragesAsync(input.ProductLine, input.StartDate ?? Today, input.Coverages ?? new(), errors);

        // What the policy insures depends on the product's family: cars (Auto), the home (Property).
        var family = BusinessNumbers.FamilyOf(input.ProductLine);
        var cars = new List<(Vehicle Vehicle, string Vin)>();
        var carInputs = input.Cars ?? new();
        InsuredProperty? home = null;
        if (family == ProductFamily.Auto)
        {
            if (carInputs.Count == 0) errors["cars"] = "Add at least one car.";
            if (input.Home is not null) errors["home"] = "An auto policy doesn't insure a home.";
            for (var i = 0; i < carInputs.Count; i++)
            {
                var (car, error) = await BuildCarAsync(carInputs[i], input.StartDate ?? Today, cars.Select(c => c.Vin));
                if (error is not null) errors[$"car{i}"] = error;
                else cars.Add((car!, car!.VIN));
            }
        }
        else if (family == ProductFamily.Property)
        {
            if (carInputs.Count > 0) errors["cars"] = "A homeowners policy doesn't insure cars.";
            home = HomeDetails.Build(input.Home, Today.Year, errors);
            if (home is not null && await HomeInsuredOnAsync(home.Street, home.Zip, input.StartDate ?? Today) is { } homeOn)
            {
                errors["homeStreet"] = $"This home is already insured on {homeOn}. A home can be on one active policy at a time.";
            }
        }
        // Stage 6: the state the policy is written in; a home policy's is the home's own state.
        var state = family == ProductFamily.Property ? home?.State : Intake.UsStates.ToCode(input.State);
        if (family == ProductFamily.Auto && state is null) errors["state"] = "Choose the state the policy is written in.";
        // Stage 6: a person ClaimSphere already knows keeps one record; with a login, the policy goes straight
        // into their account.
        var (known, clash) = errors.ContainsKey("email") || errors.ContainsKey("dateOfBirth")
            ? new HolderMatch(null, null) : await FindHolderAsync(email, input.DateOfBirth);
        if (clash is not null) errors["email"] = clash;
        if (errors.Count > 0) return (null, errors);

        var holder = known ?? new Customer
        {
            FirstName = first!, LastName = last!, Email = email!, DateOfBirth = input.DateOfBirth,
            Gender = input.Gender, AwaitingSignUp = true,
        };
        holder.DateOfBirth ??= input.DateOfBirth;
        // Legacy single-value fields some older pages still read: Collision's (Auto) or Dwelling's (Homeowners).
        var main = coverages.FirstOrDefault(c => c.CoverageType is CoverageType.Collision or CoverageType.Dwelling && c.IsIncluded);
        var policy = new Policy
        {
            PolicyNumber = await _numbers.NextPolicyNumberAsync(input.ProductLine), ProductLine = input.ProductLine, Customer = holder,
            EffectiveDate = input.StartDate!.Value, ExpirationDate = input.EndDate!.Value, IsActive = true,
            State = state!, Status = PolicyStatus.Active,
            CoverageLimit = main?.Limit ?? 0m, Deductible = main?.Deductible ?? 0m,
            InsuredProperty = home,
        };
        // Term 1: the policy as issued. Its coverage rows belong to it; a renewal gets its own.
        var term = new PolicyTerm { TermNumber = 1, TermType = TermType.New, EffectiveDate = policy.EffectiveDate,
            ExpirationDate = policy.ExpirationDate, WrittenPremium = input.Premium };
        policy.Terms.Add(term);
        foreach (var c in coverages)
        {
            c.PolicyTerm = term;
            policy.Coverages.Add(c);
        }
        foreach (var (vehicle, _) in cars)
        {
            vehicle.Customer = holder;
            policy.PolicyVehicles.Add(new PolicyVehicle { Vehicle = vehicle, CoveredFrom = policy.EffectiveDate });
        }
        _context.Policies.Add(policy);
        await _context.SaveChangesAsync();
        _activityLogger.Log(ActivityAction.PolicyIssued, null, nameof(Policy), policy.Id,
            newState: $"{policy.PolicyNumber} issued for {first} {last}: {(home is not null ? home.DisplayAddress : string.Join(", ", cars.Select(c => c.Vehicle.DisplayName)))}");
        await _context.SaveChangesAsync();
        return (policy, errors);
    }

    // A policy carries one row per coverage its product offers on the start date (CoverageDefinitions);
    // the ones not bought are marked not included. A product without definitions can't be issued yet.
    private async Task<List<PolicyCoverage>> BuildCoveragesAsync(ProductLine product, DateOnly start,
        List<IssueCoverageInput> inputs, Dictionary<string, string> errors)
    {
        var list = new List<PolicyCoverage>();
        var offered = await _context.CoverageDefinitions.AsNoTracking()
            .Where(d => d.ProductLine == product && d.IsActive && d.EffectiveDate <= start)
            .Select(d => d.CoverageType)
            .ToListAsync();
        if (offered.Count == 0)
        {
            errors["productLine"] = "This product can't be issued yet.";
            return list;
        }
        foreach (var type in offered.Order())
        {
            var c = inputs.FirstOrDefault(x => x.Type == type);
            var row = new PolicyCoverage { CoverageType = type, IsIncluded = c?.Included ?? false };
            if (row.IsIncluded)
            {
                switch (type)
                {
                    case CoverageType.Collision or CoverageType.Comprehensive:
                        row.Limit = c!.Limit; row.Deductible = c.Deductible;
                        if (row.Limit is not > 0 || row.Deductible is not >= 0) errors[$"cov{type}"] = "Enter the deductible and limit.";
                        break;
                    case CoverageType.PropertyDamageLiability:
                        row.PerAccidentLimit = c!.PerAccidentLimit;
                        if (row.PerAccidentLimit is not > 0) errors[$"cov{type}"] = "Enter the limit.";
                        break;
                    case CoverageType.BodilyInjuryLiability:
                        row.PerPersonLimit = c!.PerPersonLimit; row.PerAccidentLimit = c.PerAccidentLimit;
                        if (row.PerPersonLimit is not > 0 || row.PerAccidentLimit is not > 0 || row.PerPersonLimit > row.PerAccidentLimit)
                            errors[$"cov{type}"] = "Enter the per-person and per-accident limits (per person can't be more).";
                        break;
                    case CoverageType.RoadsideMobility:
                        row.Limit = c!.Limit;
                        if (row.Limit is not > 0) errors[$"cov{type}"] = "Enter the benefit cap.";
                        break;
                    // Homeowners (LOB Phase 4a). The policy has one deductible, on Dwelling.
                    case CoverageType.Dwelling:
                        row.Limit = c!.Limit; row.Deductible = c.Deductible;
                        row.ExtendedReplacementPercent = c.ExtendedReplacementPercent is 25 or 50 ? c.ExtendedReplacementPercent : null;
                        if (row.Limit is not > 0 || row.Deductible is not >= 0) errors[$"cov{type}"] = "Enter the limit and the deductible.";
                        else if (c.ExtendedReplacementPercent is not (null or 0 or 25 or 50)) errors[$"cov{type}"] = "Extended replacement cost is none, 25% or 50%.";
                        break;
                    case CoverageType.OtherStructures:
                        row.Limit = c!.Limit;
                        if (row.Limit is not > 0) errors[$"cov{type}"] = "Enter the limit.";
                        break;
                    case CoverageType.PersonalProperty:
                        row.Limit = c!.Limit; row.SettlementBasis = c.SettlementBasis ?? SettlementBasis.ReplacementCost;
                        if (row.Limit is not > 0) errors[$"cov{type}"] = "Enter the limit.";
                        break;
                    case CoverageType.LossOfUse:
                        row.Limit = c!.Limit; row.LimitMonths = c.LimitMonths;
                        if (row.Limit is not > 0 || row.LimitMonths is not (>= 1 and <= 36)) errors[$"cov{type}"] = "Enter the limit and how many months (1 to 36).";
                        break;
                    case CoverageType.PersonalLiability:
                        row.PerAccidentLimit = c!.PerAccidentLimit;
                        if (row.PerAccidentLimit is not > 0) errors[$"cov{type}"] = "Enter the limit per occurrence.";
                        break;
                    case CoverageType.MedicalPayments:
                        row.PerPersonLimit = c!.PerPersonLimit;
                        if (row.PerPersonLimit is not > 0) errors[$"cov{type}"] = "Enter the limit per person.";
                        break;
                }
            }
            list.Add(row);
        }
        if (!list.Any(r => r.IsIncluded)) errors["coverages"] = "Include at least one coverage.";
        else if (product == ProductLine.Homeowners && !list.Any(r => r.CoverageType == CoverageType.Dwelling && r.IsIncluded))
            errors["coverages"] = "A homeowners policy must include Dwelling (the house itself).";
        return list;
    }

    private async Task<(Vehicle? Vehicle, string? Error)> BuildCarAsync(IssueCarInput input, DateOnly start, IEnumerable<string> earlierVins)
    {
        var vin = VinRules.Normalize(input.Vin);
        if (!VinRules.IsWellFormed(vin)) return (null, "A VIN has 17 letters and numbers, without I, O or Q.");
        if (earlierVins.Contains(vin)) return (null, "This car is already on the form.");
        if (await InsuredOnAsync(vin, start) is { } on) return (null, $"This car is already insured on {on}. A car can be on one active policy at a time.");
        if (!VinRules.CheckDigitIsRight(vin)) return (null, "The VIN's check digit doesn't match: check it for typos.");
        if (string.IsNullOrWhiteSpace(input.LicensePlate)) return (null, "Enter the license plate.");
        if (input.Value is not { } value || value < PolicyAccountService.MinValue || value > PolicyAccountService.MaxValue)
            return (null, $"Enter a value between {PolicyAccountService.MinValue.ToString("C0", Us)} and {PolicyAccountService.MaxValue.ToString("C0", Us)}.");

        // Stage 6: a car ClaimSphere has seen before (an earlier policy) keeps its record: its history stays in one
        // place and the VIN stays unique. Plate and value are brought up to date.
        var known = await _context.Vehicles.FirstOrDefaultAsync(v => v.VIN == vin);
        if (known is not null)
        {
            known.LicensePlate = input.LicensePlate.Trim().ToUpperInvariant();
            known.VehicleValue = value;
            return (known, null);
        }

        var decoded = _decoder is null ? null : await _decoder.DecodeAsync(vin);
        var year = decoded?.Year ?? input.Year;
        var make = decoded?.Make ?? input.Make?.Trim();
        var model = decoded?.Model ?? input.Model?.Trim();
        if (year is null || string.IsNullOrEmpty(make) || string.IsNullOrEmpty(model))
            return (null, "We couldn't read the car from its VIN: enter the year, make and model.");

        return (new Vehicle
        {
            VIN = vin, LicensePlate = input.LicensePlate.Trim().ToUpperInvariant(), Year = year.Value, Make = make, Model = model,
            VehicleClass = decoded?.VehicleClass ?? input.VehicleClass ?? VehicleClass.Standard, VehicleValue = value,
        }, null);
    }

}

public record IssueCoverageInput(CoverageType Type, bool Included, decimal? Deductible = null, decimal? Limit = null,
    decimal? PerPersonLimit = null, decimal? PerAccidentLimit = null,
    int? ExtendedReplacementPercent = null, SettlementBasis? SettlementBasis = null, int? LimitMonths = null);

public record IssueCarInput(string? Vin, string? LicensePlate, decimal? Value, int? Year = null, string? Make = null,
    string? Model = null, VehicleClass? VehicleClass = null);

public record IssuePolicyInput(string? FirstName, string? LastName, DateOnly? DateOfBirth, Gender? Gender,
    DateOnly? StartDate, DateOnly? EndDate, List<IssueCoverageInput>? Coverages, List<IssueCarInput>? Cars, string? Email = null,
    ProductLine ProductLine = ProductLine.Auto, IssueHomeInput? Home = null, decimal? Premium = null, string? State = null);

public record AdminPolicyCar(string Name, string Vin);

// Stage 6: an existing record for the holder, or why the email can't be used for this person.
public record HolderMatch(Customer? Known, string? Clash);

// Status: "new", "existing" or "clash". HasAccount: the policy goes straight into their account.
public record HolderLookup(string Status, string? Name, bool HasAccount, List<string> Policies, string? Message);

public record AdminPolicyRow(int Id, string PolicyNumber, string HolderName, DateOnly? DateOfBirth, DateOnly EffectiveDate,
    DateOnly ExpirationDate, bool IsActive, List<AdminPolicyCar> Cars, string? AccountEmail,
    ProductLine ProductLine = ProductLine.Auto, string? HomeAddress = null,
    decimal? Premium = null, int ClaimCount = 0, string? BusinessName = null,
    string State = "", PolicyStatus Status = PolicyStatus.Active, DateOnly? CancelledOn = null, PolicyEndReason? EndReason = null,
    bool FromHistory = false);

// Stage 8d: what the admin Policies page asks for (all optional) and one page of the answer.
public record AdminPolicyQuery(string? Q = null, PolicyStatus? Status = null, bool Waiting = false, ProductLine? Product = null,
    string? Sort = null, string? Dir = null, int Page = 1, int PageSize = 25);

public record AdminPolicyStats(int Policies, int Active, int Waiting, int Products);

public record AdminPolicyPage(List<AdminPolicyRow> Items, int Total, int Page, int PageSize, AdminPolicyStats Stats);
