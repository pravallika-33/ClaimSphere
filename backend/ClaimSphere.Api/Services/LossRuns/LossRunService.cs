using System.Globalization;
using System.Text;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.LossRuns;

// Stage 7: a loss run, a policy's or customer's claims history as it stood on a valuation date ("as of"). For each
// policy term: written and earned premium, and every claim reported by that date with what was paid, recovered and
// still set aside, and its total cost (incurred). Worked out only from the money record (ClaimTransactions) and the
// status history (ClaimStatusHistory), so a loss run as of a past date never changes and Fabric can repeat it.
//   Paid = payments; Total cost = payments − recoveries + still set aside; Still set aside = reserves − payments.
//   Earned premium = written premium × days in force up to the valuation (or cancellation) date ÷ days in the term.
//   Loss ratio = total cost ÷ earned premium (decision 7.4). Liability includes defence costs (ALAE; decision 7.5).
public class LossRunService
{
    public const int DefaultYears = 5;
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;

    public LossRunService(ApplicationDbContext context)
    {
        _context = context;
    }

    public const int SearchLimit = 8;

    // The search box: the best matches for what the admin typed, a policy (number, holder or business name) or a
    // customer (name, email or one of their policy numbers). Every word must match; those starting with the text
    // come first. Merged records and customers without a policy are left out.
    public async Task<List<LossRunMatch>> SearchAsync(bool customers, string? text)
    {
        var q = (text ?? "").Trim().ToLower();
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!customers)
        {
            var policies = _context.Policies.AsNoTracking();
            foreach (var w in words)
            {
                policies = policies.Where(p => p.PolicyNumber.ToLower().Contains(w) || p.Customer.FirstName.ToLower().Contains(w)
                    || p.Customer.LastName.ToLower().Contains(w) || (p.InsuredBusiness != null && p.InsuredBusiness.LegalName.ToLower().Contains(w)));
            }
            var found = await policies
                .OrderBy(p => p.PolicyNumber.ToLower().StartsWith(q) ? 0 : 1).ThenBy(p => p.PolicyNumber.Length).ThenBy(p => p.PolicyNumber)
                .Take(SearchLimit)
                .Select(p => new { p.Id, p.PolicyNumber, p.Customer.FirstName, p.Customer.LastName, Business = p.InsuredBusiness == null ? null : p.InsuredBusiness.LegalName,
                    p.ProductLine, p.State, p.Status })
                .ToListAsync();
            return found.Select(p => new LossRunMatch(p.Id,
                $"{p.PolicyNumber} · {p.FirstName} {p.LastName}" + (p.Business is null ? "" : $" · {p.Business}"),
                $"{ProductLabel(p.ProductLine)} · {p.State} · {PolicyStatusLabel(p.Status)}")).ToList();
        }

        var people = _context.Customers.AsNoTracking().Where(c => c.MergedIntoCustomerId == null && c.Policies.Any());
        foreach (var w in words)
        {
            people = people.Where(c => c.FirstName.ToLower().Contains(w) || c.LastName.ToLower().Contains(w)
                || (!c.AwaitingSignUp && c.Email.ToLower().Contains(w)) || c.Policies.Any(p => p.PolicyNumber.ToLower().Contains(w)));
        }
        var matches = await people
            .OrderBy(c => (c.FirstName + " " + c.LastName).ToLower().StartsWith(q) ? 0 : 1).ThenBy(c => c.FirstName).ThenBy(c => c.LastName)
            .Take(SearchLimit)
            .Select(c => new { c.Id, c.FirstName, c.LastName, Email = c.AwaitingSignUp ? null : c.Email,
                Numbers = c.Policies.OrderBy(p => p.PolicyNumber).Select(p => p.PolicyNumber).ToList() })
            .ToListAsync();
        return matches.Select(c => new LossRunMatch(c.Id, $"{c.FirstName} {c.LastName}",
            (c.Email is null ? "" : $"{c.Email} · ") + (c.Numbers.Count == 1 ? "Policy " : "Policies ") + string.Join(", ", c.Numbers))).ToList();
    }

    public async Task<LossRun?> BuildAsync(LossRunQuery query)
    {
        var asOf = query.AsOf ?? BusinessClock.Today;
        var from = query.From ?? asOf.AddYears(-(query.Years is > 0 ? query.Years.Value : DefaultYears));
        var policyQuery = _context.Policies.AsNoTracking().Include(p => p.Customer).Include(p => p.Terms).ThenInclude(t => t.Coverages)
            .Include(p => p.InsuredBusiness).AsQueryable();
        string insured;
        if (query.PolicyId is { } policyId)
        {
            policyQuery = policyQuery.Where(p => p.Id == policyId);
            var holder = await _context.Policies.AsNoTracking().Where(p => p.Id == policyId)
                .Select(p => new { p.Customer.FirstName, p.Customer.LastName, Business = p.InsuredBusiness == null ? null : p.InsuredBusiness.LegalName })
                .FirstOrDefaultAsync();
            if (holder is null) return null;
            insured = holder.Business is null ? $"{holder.FirstName} {holder.LastName}" : $"{holder.FirstName} {holder.LastName} · {holder.Business}";
        }
        else if (query.CustomerId is { } customerId)
        {
            var customer = await _context.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer is null) return null;
            insured = $"{customer.FirstName} {customer.LastName}";
            policyQuery = policyQuery.Where(p => p.CustomerId == customerId);
        }
        else
        {
            return null;
        }
        if (query.Product is { } product) policyQuery = policyQuery.Where(p => p.ProductLine == product);

        var policies = (await policyQuery.ToListAsync())
            .OrderBy(p => p.ProductLine).ThenBy(p => p.PolicyNumber.Length).ThenBy(p => p.PolicyNumber).ToList();
        var policyIds = policies.Select(p => p.Id).ToList();
        var claims = await _context.Claims.AsNoTracking().Include(c => c.ThirdPartyClaimant).Include(c => c.WorkersComp)
            .Where(c => policyIds.Contains(c.PolicyId)).ToListAsync();
        var claimIds = claims.Select(c => c.Id).ToList();
        var names = (await _context.CoverageDefinitions.AsNoTracking().ToListAsync())
            .GroupBy(d => (d.CoverageType, d.ProductLine)).ToDictionary(g => g.Key, g => g.First().DisplayName);
        var claimCoverages = (await _context.ClaimCoverages.AsNoTracking().Include(c => c.PolicyCoverage)
            .Where(c => claimIds.Contains(c.ClaimId)).ToListAsync()).ToLookup(c => c.ClaimId, c => c.PolicyCoverage);
        var money = (await _context.ClaimTransactions.AsNoTracking().Where(t => claimIds.Contains(t.ClaimId) && t.EffectiveDate <= asOf).ToListAsync())
            .ToLookup(t => t.ClaimId);
        var history = (await _context.ClaimStatusHistory.AsNoTracking().Where(h => claimIds.Contains(h.ClaimId)).ToListAsync())
            .ToLookup(h => h.ClaimId);

        string Name(PolicyCoverage c, ProductLine product) =>
            names.GetValueOrDefault((c.CoverageType, product)) ?? CoverageComponents.Label(c.CoverageType);
        var built = policies
            .Select(p => BuildPolicy(p, claims.Where(c => c.PolicyId == p.Id).ToList(), money, history, claimCoverages,
                c => Name(c, p.ProductLine), asOf, from))
            .ToList();
        var runPolicies = built.Where(p => p.Terms.Count > 0).ToList();
        // Policies chosen but with no term in the period: not started yet, or ended before it.
        var leftOut = built.Where(p => p.Terms.Count == 0)
            .Select(p => new LossRunLeftOut(p.PolicyNumber,
                policies.Single(x => x.Id == p.Id).Terms.All(t => t.EffectiveDate > asOf) ? $"hadn't started by {Long(asOf)}" : $"had no term between {Long(from)} and {Long(asOf)}"))
            .ToList();
        var allTerms = runPolicies.SelectMany(p => p.Terms).ToList();
        return new LossRun(insured, asOf, from, BusinessClock.Today, policies.Select(p => p.PolicyNumber).ToList(), runPolicies, leftOut,
            Sum(allTerms.Select(t => t.Totals).ToList()), runPolicies.Any(p => p.IncludesDefence));
    }

    private static LossRunPolicy BuildPolicy(Policy policy, List<Claim> claims, ILookup<int, ClaimTransaction> money,
        ILookup<int, ClaimStatusChange> history, ILookup<int, PolicyCoverage> claimCoverages, Func<PolicyCoverage, string> name,
        DateOnly asOf, DateOnly from)
    {
        var family = BusinessNumbers.FamilyOf(policy.ProductLine);
        var columns = PaidColumns(family);
        var liability = family == ProductFamily.Liability;
        var terms = policy.Terms
            .Where(t => t.EffectiveDate <= asOf && t.ExpirationDate >= from)
            .OrderByDescending(t => t.TermNumber)
            .Select(t =>
            {
                var lines = claims
                    .Where(c => c.PolicyTermId == t.Id && BusinessClock.DateOn(c.CreatedAt) <= asOf)
                    .OrderBy(c => c.IncidentDate).ThenBy(c => c.Id)
                    .Select(c => BuildClaim(c, money[c.Id].ToList(), history[c.Id], columns, liability,
                        string.Join("; ", claimCoverages[c.Id].Select(v => $"{name(v)} · {LimitText(v)}")), asOf))
                    .ToList();
                var written = t.WrittenPremium;
                var earned = EarnedPremium(t, policy.CancelledOn, asOf);
                var cutShort = policy.CancelledOn is { } cancelled && cancelled >= t.EffectiveDate && cancelled <= t.ExpirationDate;
                var totals = Totals(lines, written, earned);
                var coverages = t.Coverages.OrderBy(c => c.CoverageType).Select(c => new LossRunCoverage(name(c), LimitText(c), c.IsIncluded)).ToList();
                return new LossRunTerm(t.TermNumber, t.TermType, t.EffectiveDate, t.ExpirationDate, written, earned, cutShort, coverages, lines, totals);
            })
            .ToList();
        return new LossRunPolicy(policy.Id, policy.PolicyNumber, policy.ProductLine, policy.State, policy.Status, policy.CancelledOn,
            liability ? "Loss & defence ratio" : "Loss ratio", liability,
            liability ? "Claimant demanded" : "Customer claimed",
            liability ? "Claimant" : family == ProductFamily.WorkersComp ? "Injured employee" : null,
            columns.Select(c => c.Label).ToList(), terms);
    }

    // What the customer reported when filing; on liability claims the claimant's demand.
    private static LossRunClaim BuildClaim(Claim claim, List<ClaimTransaction> rows, IEnumerable<ClaimStatusChange> changes,
        List<PaidColumn> columns, bool liability, string coverage, DateOnly asOf)
    {
        decimal Sum(TransactionType type, Func<ClaimTransaction, bool>? where = null) =>
            rows.Where(r => r.TransactionType == type && (where is null || where(r))).Sum(r => r.Amount);
        var reserved = Sum(TransactionType.ReserveSet) + Sum(TransactionType.ReserveChange);
        var payments = Sum(TransactionType.Payment);
        var recovered = Sum(TransactionType.Recovery);
        var outstanding = reserved - payments;
        var paid = columns.Select(c => Sum(TransactionType.Payment, r => c.Buckets is null || c.Buckets.Contains(r.ReserveBucket))).ToList();

        // The status on the valuation date: the last change on or before it (the claim's first status if none yet).
        var status = changes.Where(h => BusinessClock.DateOn(h.ChangedAt) <= asOf)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).LastOrDefault()?.ToStatus ?? ClaimStatus.New;
        DateOnly? closedOn = status == ClaimStatus.Closed && claim.ClosedAt is { } closedAt ? BusinessClock.DateOn(closedAt) : null;
        var note = status == ClaimStatus.Denied ? "Denied: no payment"
            : rows.Count == 0 && claim.EstimatedLossAmount is null && status is not ClaimStatus.Closed ? "Cost not known yet"
            : null;

        var person = claim.ThirdPartyClaimant?.Name ?? claim.WorkersComp?.InjuredEmployeeName;
        var claimed = liability ? claim.ThirdPartyClaimant?.DemandAmount : claim.ReportedLossAmount;

        return new LossRunClaim(claim.Id, claim.ClaimNumber, claim.IncidentDate, BusinessClock.DateOn(claim.CreatedAt), claim.IncidentTypeLabel,
            person, coverage.Length == 0 ? null : coverage, claimed, status, closedOn, note, paid, payments, recovered, outstanding,
            payments - recovered + outstanding);
    }

    // A coverage's limit in words, from whichever amounts it carries (see PolicyCoverage).
    public static string LimitText(PolicyCoverage c)
    {
        if (!c.IsIncluded) return "not included";
        if (c.PerPersonLimit is { } person && c.PerAccidentLimit is { } accident) return $"{Money(person)} per person / {Money(accident)} per accident";
        if (c.PerAccidentLimit is { } each) return $"{Money(each)} per {(c.CoverageType == CoverageType.PropertyDamageLiability ? "accident" : "occurrence")}";
        if (c.PerPersonLimit is { } perPerson) return $"{Money(perPerson)} per person";
        if (c.Limit is { } limit && c.AggregateLimit is { } aggregate) return $"{Money(limit)} each occurrence / {Money(aggregate)} aggregate";
        if (c.Limit is { } withDeductible && c.Deductible is { } deductible) return $"{Money(withDeductible)} (deductible {Money(deductible)})";
        if (c.Limit is { } forMonths && c.LimitMonths is { } months) return $"{Money(forMonths)} (up to {months} months)";
        return c.Limit is { } flat ? Money(flat) : "included";
    }

    private static string Money(decimal amount) => "$" + amount.ToString("#,0", Us);

    private static string Long(DateOnly date) => date.ToString("MMM d, yyyy", Us);

    // The share of the written premium for the days the term was in force up to the valuation date, or up to the day
    // before its cancellation (a cancelled policy covers nothing from its cancellation date). Null without a premium.
    public static decimal? EarnedPremium(PolicyTerm term, DateOnly? cancelledOn, DateOnly asOf)
    {
        if (term.WrittenPremium is not { } written) return null;
        var termDays = term.ExpirationDate.DayNumber - term.EffectiveDate.DayNumber + 1;
        var last = term.ExpirationDate;
        if (asOf < last) last = asOf;
        if (cancelledOn is { } cancelled && cancelled.AddDays(-1) < last) last = cancelled.AddDays(-1);
        var days = Math.Max(0, last.DayNumber - term.EffectiveDate.DayNumber + 1);
        return termDays <= 0 ? written : Math.Round(written * days / termDays, 2);
    }

    // The Paid columns each family shows (decision 7.5): one for cars and homes, claim and defence for liability,
    // medical and wages for workers' comp.
    private static List<PaidColumn> PaidColumns(ProductFamily family) => family switch
    {
        ProductFamily.Liability => new() { new("Paid to claimant", new[] { ReserveBucket.Loss }), new("Paid for defence", new[] { ReserveBucket.ALAE }) },
        ProductFamily.WorkersComp => new() { new("Paid for medical care", new[] { ReserveBucket.Medical }), new("Paid as wages", new[] { ReserveBucket.Indemnity }) },
        _ => new() { new("Paid by insurer", null) },
    };

    private static LossRunTotals Totals(List<LossRunClaim> lines, decimal? written, decimal? earned)
    {
        var open = lines.Count(l => l.Status is not (ClaimStatus.Closed or ClaimStatus.Denied));
        var closed = lines.Count - open;
        var withoutPayment = lines.Count(l => l.Status is ClaimStatus.Closed or ClaimStatus.Denied && l.PaidTotal - l.Recovered == 0);
        var total = lines.Sum(l => l.TotalCost);
        return new LossRunTotals(written, earned, lines.Count, open, closed, withoutPayment,
            lines.Sum(l => l.PaidTotal), lines.Sum(l => l.Recovered), lines.Sum(l => l.Outstanding), total, Ratio(total, earned));
    }

    private static LossRunTotals Sum(List<LossRunTotals> terms)
    {
        decimal? Add(Func<LossRunTotals, decimal?> pick) =>
            terms.Any(t => pick(t) is not null) ? terms.Sum(t => pick(t) ?? 0m) : null;
        var written = Add(t => t.WrittenPremium);
        var earned = Add(t => t.EarnedPremium);
        var total = terms.Sum(t => t.TotalCost);
        return new LossRunTotals(written, earned, terms.Sum(t => t.Claims), terms.Sum(t => t.Open), terms.Sum(t => t.Closed),
            terms.Sum(t => t.ClosedWithoutPayment), terms.Sum(t => t.Paid), terms.Sum(t => t.Recovered), terms.Sum(t => t.Outstanding),
            total, Ratio(total, earned));
    }

    private static decimal? Ratio(decimal totalCost, decimal? earned) =>
        earned is > 0 ? Math.Round(totalCost / earned.Value * 100m, 1) : null;

    // The CSV download: one row per claim (a term without claims gets one row for its premium), same numbers as the page.
    public static string Csv(LossRun run)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(string.Join(",", cells.Select(Cell)));
        Row("Insured", "Valued as of", "Policy", "Product", "State", "Term", "Term type", "Term start", "Term end",
            "Written premium", "Earned premium", "Claim", "Date of loss", "Reported", "What happened", "Claimant or injured employee",
            "Coverage and limit", "Customer claimed or claimant demanded", "Status", "Closed",
            "Paid by insurer", "Paid for defence (ALAE)", "Paid for medical care", "Paid as wages (indemnity)", "Recovered", "Still to pay", "Total cost");
        foreach (var policy in run.Policies)
        {
            foreach (var term in policy.Terms)
            {
                object?[] termCells = { run.Insured, Day(run.AsOf), policy.PolicyNumber, ProductLabel(policy.ProductLine), policy.State,
                    term.TermNumber, term.TermType == TermType.New ? "New" : "Renewal", Day(term.EffectiveDate), Day(term.ExpirationDate),
                    term.WrittenPremium, term.EarnedPremium };
                if (term.Claims.Count == 0)
                {
                    Row(termCells.Concat(new object?[16]).ToArray());
                    continue;
                }
                foreach (var c in term.Claims)
                {
                    decimal? Column(string label) => policy.PaidColumns.IndexOf(label) is var i and >= 0 ? c.Paid[i] : null;
                    Row(termCells.Concat(new object?[]
                    {
                        c.ClaimNumber, Day(c.IncidentDate), Day(c.ReportedOn), c.WhatHappened, c.Person, c.Coverage, c.Claimed, StatusLabel(c.Status),
                        c.ClosedOn is { } closed ? Day(closed) : null, c.PaidTotal, Column("Paid for defence"), Column("Paid for medical care"),
                        Column("Paid as wages"), c.Recovered, c.Outstanding, c.TotalCost,
                    }).ToArray());
                }
            }
        }
        return sb.ToString();
    }

    private static string Cell(object? value) => value switch
    {
        null => "",
        decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
        string s when s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 => $"\"{s.Replace("\"", "\"\"")}\"",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string StatusLabel(ClaimStatus status) => status switch
    {
        ClaimStatus.WaitingForDocuments => "Waiting for documents",
        ClaimStatus.New => "New",
        ClaimStatus.UnderReview => "Under review",
        ClaimStatus.MoreInfoRequired => "More info needed",
        ClaimStatus.Approved => "Approved",
        ClaimStatus.Denied => "Denied",
        ClaimStatus.SettlementInProgress => "Settlement in progress",
        ClaimStatus.Closed => "Closed",
        _ => status.ToString(),
    };

    public static string PolicyStatusLabel(PolicyStatus status) => status switch
    {
        PolicyStatus.NotRenewed => "Not renewed",
        _ => status.ToString(),
    };

    public static string ProductLabel(ProductLine product) => product switch
    {
        ProductLine.Auto => "Personal Auto",
        ProductLine.CommercialAuto => "Commercial Auto",
        ProductLine.DwellingFire => "Dwelling Fire",
        ProductLine.GeneralLiability => "General Liability",
        ProductLine.ProfessionalLiability => "Professional Liability (E&O)",
        ProductLine.EmploymentPractices => "Employment Practices (EPLI)",
        ProductLine.DirectorsAndOfficers => "Directors & Officers",
        ProductLine.MedicalMalpractice => "Medical Malpractice",
        ProductLine.WorkersComp => "Workers' Compensation",
        _ => product.ToString(),
    };

    // A file name like loss-run_PA02_2026-10-23.csv.
    public static string FileName(LossRun run) =>
        $"loss-run_{string.Join("-", run.PolicyNumbers.DefaultIfEmpty("none"))}_{Day(run.AsOf)}.csv";

    private sealed record PaidColumn(string Label, ReserveBucket[]? Buckets);
}

public record LossRunQuery(int? PolicyId = null, int? CustomerId = null, DateOnly? AsOf = null, int? Years = null,
    DateOnly? From = null, ProductLine? Product = null);

// PolicyNumbers: every policy chosen; Policies: those with a term in the period; LeftOut: the others, and why.
public record LossRun(string Insured, DateOnly AsOf, DateOnly From, DateOnly ProducedOn, List<string> PolicyNumbers, List<LossRunPolicy> Policies,
    List<LossRunLeftOut> LeftOut, LossRunTotals Totals, bool IncludesDefence);

public record LossRunLeftOut(string PolicyNumber, string Reason);

// ClaimedLabel: what the claimed amount is called; PersonLabel: who the claim's person is (claimant, injured employee).
public record LossRunPolicy(int Id, string PolicyNumber, ProductLine ProductLine, string State, PolicyStatus Status, DateOnly? CancelledOn,
    string RatioLabel, bool IncludesDefence, string ClaimedLabel, string? PersonLabel, List<string> PaidColumns, List<LossRunTerm> Terms);

public record LossRunTerm(int TermNumber, TermType TermType, DateOnly EffectiveDate, DateOnly ExpirationDate, decimal? WrittenPremium,
    decimal? EarnedPremium, bool CutShort, List<LossRunCoverage> Coverages, List<LossRunClaim> Claims, LossRunTotals Totals);

public record LossRunCoverage(string Name, string Limit, bool Included);

// Coverage: the coverage(s) the claim falls under, with the limit; Claimed: what the customer reported (or the claimant
// demanded). Paid: the amounts for the policy's Paid columns (in the same order); PaidTotal: every payment.
public record LossRunClaim(int Id, string ClaimNumber, DateOnly IncidentDate, DateOnly ReportedOn, string WhatHappened, string? Person,
    string? Coverage, decimal? Claimed, ClaimStatus Status, DateOnly? ClosedOn, string? Note, List<decimal> Paid, decimal PaidTotal,
    decimal Recovered, decimal Outstanding, decimal TotalCost);

public record LossRunTotals(decimal? WrittenPremium, decimal? EarnedPremium, int Claims, int Open, int Closed, int ClosedWithoutPayment,
    decimal Paid, decimal Recovered, decimal Outstanding, decimal TotalCost, decimal? LossRatio);

// One search result: the policy or customer id, the main line and a second line.
public record LossRunMatch(int Id, string Title, string Detail);
