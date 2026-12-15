using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimMoney;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Read-only views for staff (stage 5): a policy with its terms, premiums, coverages and claims, and a claim
// with its facts, money record (per pot and each dated row) and status history. These are the numbers a
// loss run adds up. Never shown to customers.
public class ClaimRecordService
{
    private readonly ApplicationDbContext _context;

    public ClaimRecordService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ClaimRecordDto?> GetClaimAsync(int claimId)
    {
        var claim = await _context.Claims.AsNoTracking()
            .Include(c => c.Customer)
            .Include(c => c.Policy).ThenInclude(p => p.InsuredBusiness)
            .Include(c => c.Policy).ThenInclude(p => p.Terms)
            .Include(c => c.Auto!.Vehicle)
            .Include(c => c.Property!.InsuredProperty)
            .Include(c => c.ThirdPartyClaimant)
            .Include(c => c.AssignedEmployee)
            .Include(c => c.ClaimCoverages).ThenInclude(cc => cc.PolicyCoverage)
            .FirstOrDefaultAsync(c => c.Id == claimId);
        if (claim is null) return null;

        var names = await CoverageNamesAsync(claim.Policy.ProductLine);
        var rows = await _context.ClaimTransactions.AsNoTracking().Where(t => t.ClaimId == claimId)
            .OrderBy(t => t.EffectiveDate).ThenBy(t => t.Id).ToListAsync();
        var history = await _context.ClaimStatusHistory.AsNoTracking().Where(h => h.ClaimId == claimId)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new StatusChangeDto(h.ChangedAt, h.FromStatus, h.ToStatus, h.IsReconstructed))
            .ToListAsync();
        var totals = ClaimLedger.Totals(rows, DateOnly.MaxValue);

        return new ClaimRecordDto(
            claim.Id, claim.ClaimNumber, claim.Status, claim.Policy.ProductLine, claim.PolicyId, claim.Policy.PolicyNumber,
            TermFor(claim, claim.Policy.Terms)?.TermNumber,
            claim.IncidentType, claim.IncidentTypeLabel, claim.IncidentDescription, claim.IncidentDate, claim.IncidentTime,
            claim.IncidentLocation, claim.CreatedAt, claim.ClosedAt, claim.Severity,
            $"{claim.Customer.FirstName} {claim.Customer.LastName}", claim.Policy.InsuredBusiness?.LegalName,
            Subject(claim),
            claim.AssignedEmployee is { } a ? $"{a.FirstName} {a.LastName}" : null,
            claim.ClaimCoverages.Select(cc => names.GetValueOrDefault(cc.PolicyCoverage.CoverageType, CoverageComponents.Label(cc.PolicyCoverage.CoverageType))).ToList(),
            claim.ClaimantType,
            claim.ThirdPartyClaimant is { } t ? new ClaimantDto(t.Name, t.RepresentedByAttorney, t.AttorneyName, t.DemandAmount) : null,
            claim.Liability, claim.WorkersComp,
            Pots(rows),
            rows.Select(r => new MoneyRowDto(r.EffectiveDate, r.TransactionType, r.ReserveBucket, r.Amount, r.Reason, r.IsReconstructed)).ToList(),
            totals.Paid, totals.Outstanding, totals.Incurred,
            history);
    }

    public async Task<AdminPolicyDetailDto?> GetPolicyAsync(int policyId)
    {
        var policy = await _context.Policies.AsNoTracking()
            .Include(p => p.Customer)
            .Include(p => p.Terms).ThenInclude(t => t.Coverages)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.InsuredProperty)
            .Include(p => p.InsuredBusiness)
            .FirstOrDefaultAsync(p => p.Id == policyId);
        if (policy is null) return null;

        var names = await CoverageNamesAsync(policy.ProductLine);
        var claims = await _context.Claims.AsNoTracking().Where(c => c.PolicyId == policyId).OrderBy(c => c.IncidentDate).ToListAsync();
        var money = await IncurredAsync(claims.Select(c => c.Id).ToList());
        var terms = policy.Terms.OrderByDescending(t => t.TermNumber).ToList();
        var claimRows = claims.Select(c =>
        {
            var m = money.GetValueOrDefault(c.Id, new LedgerTotals(0m, 0m, 0m));
            return new PolicyClaimRowDto(c.Id, c.ClaimNumber, TermFor(c, policy.Terms)?.TermNumber, c.IncidentDate, c.IncidentTypeLabel,
                c.Status, m.Paid, m.Outstanding, m.Incurred);
        }).ToList();

        return new AdminPolicyDetailDto(
            policy.Id, policy.PolicyNumber, policy.ProductLine, policy.Status == PolicyStatus.Active,
            $"{policy.Customer.FirstName} {policy.Customer.LastName}", policy.Customer.AwaitingSignUp ? null : policy.Customer.Email,
            policy.PolicyVehicles.Select(pv => new AdminPolicyCar(pv.Vehicle.DisplayName, pv.Vehicle.VIN)).ToList(),
            policy.InsuredProperty, policy.InsuredBusiness,
            terms.Select(t => new PolicyTermDto(t.TermNumber, t.TermType, t.EffectiveDate, t.ExpirationDate, t.WrittenPremium, t.RetroactiveDate,
                t.Coverages.OrderBy(c => c.CoverageType).Select(c => new PolicyCoverageDto(c.CoverageType,
                    names.GetValueOrDefault(c.CoverageType, CoverageComponents.Label(c.CoverageType)), c.IsIncluded, c.Limit, c.Deductible,
                    c.PerPersonLimit, c.PerAccidentLimit, c.AggregateLimit, c.ExtendedReplacementPercent, c.SettlementBasis, c.LimitMonths)).ToList()))
                .ToList(),
            claimRows,
            terms.Sum(t => t.WrittenPremium ?? 0m), terms.All(t => t.WrittenPremium is null),
            claimRows.Count, claimRows.Count(c => c.Status is not (ClaimStatus.Closed or ClaimStatus.Denied)), claimRows.Sum(c => c.Incurred),
            policy.State, policy.Status, policy.CancelledOn, policy.EndReason);
    }

    // Each claim's paid / still set aside / total cost today.
    public async Task<Dictionary<int, LedgerTotals>> IncurredAsync(List<int> claimIds)
    {
        var rows = await _context.ClaimTransactions.AsNoTracking().Where(t => claimIds.Contains(t.ClaimId)).ToListAsync();
        return rows.GroupBy(r => r.ClaimId).ToDictionary(g => g.Key, g => ClaimLedger.Totals(g, DateOnly.MaxValue));
    }

    // The term the claim was filed against (set when the claim is created).
    public static PolicyTerm? TermFor(Claim claim, IEnumerable<PolicyTerm> terms) => terms.FirstOrDefault(t => t.Id == claim.PolicyTermId);

    private async Task<Dictionary<CoverageType, string>> CoverageNamesAsync(ProductLine product) =>
        await _context.CoverageDefinitions.AsNoTracking().Where(d => d.ProductLine == product)
            .ToDictionaryAsync(d => d.CoverageType, d => d.DisplayName);

    private static string? Subject(Claim claim) =>
        claim.Auto?.Vehicle?.DisplayName
        ?? claim.Property?.InsuredProperty?.DisplayAddress
        ?? (claim.WorkersComp is { } wc ? wc.InjuredEmployeeName : null)
        ?? claim.ThirdPartyClaimant?.Name;

    private static List<MoneyPotDto> Pots(List<ClaimTransaction> rows) =>
        rows.GroupBy(r => r.ReserveBucket).OrderBy(g => g.Key).Select(g =>
        {
            var setAside = g.Where(r => r.TransactionType is TransactionType.ReserveSet or TransactionType.ReserveChange).Sum(r => r.Amount);
            var paid = g.Where(r => r.TransactionType == TransactionType.Payment).Sum(r => r.Amount);
            var recovered = g.Where(r => r.TransactionType == TransactionType.Recovery).Sum(r => r.Amount);
            return new MoneyPotDto(g.Key, setAside, paid, recovered, setAside - paid);
        }).ToList();
}

public record ClaimantDto(string Name, bool RepresentedByAttorney, string? AttorneyName, decimal? DemandAmount);

public record MoneyPotDto(ReserveBucket Bucket, decimal SetAside, decimal Paid, decimal Recovered, decimal Outstanding);

public record MoneyRowDto(DateOnly EffectiveDate, TransactionType Type, ReserveBucket Bucket, decimal Amount, string Reason, bool IsReconstructed);

public record StatusChangeDto(DateTime ChangedAt, ClaimStatus? From, ClaimStatus To, bool IsReconstructed);

public record ClaimRecordDto(
    int Id, string ClaimNumber, ClaimStatus Status, ProductLine ProductLine, int PolicyId, string PolicyNumber, int? TermNumber,
    IncidentType IncidentType, string IncidentTypeLabel, string IncidentDescription, DateOnly IncidentDate, TimeOnly IncidentTime,
    string IncidentLocation, DateTime ReportedAt, DateTime? ClosedAt, ClaimSeverity Severity,
    string CustomerName, string? BusinessName, string? Subject, string? AdjusterName, List<string> Coverages,
    ClaimantType ClaimantType, ClaimantDto? Claimant, LiabilityClaimDetails? Liability, WorkersCompClaimDetails? WorkersComp,
    List<MoneyPotDto> Pots, List<MoneyRowDto> Money, decimal Paid, decimal Outstanding, decimal Incurred,
    List<StatusChangeDto> StatusHistory);

public record PolicyCoverageDto(CoverageType CoverageType, string DisplayName, bool IsIncluded, decimal? Limit, decimal? Deductible,
    decimal? PerPersonLimit, decimal? PerAccidentLimit, decimal? AggregateLimit, int? ExtendedReplacementPercent,
    SettlementBasis? SettlementBasis, int? LimitMonths);

public record PolicyTermDto(int TermNumber, TermType TermType, DateOnly EffectiveDate, DateOnly ExpirationDate, decimal? WrittenPremium,
    DateOnly? RetroactiveDate, List<PolicyCoverageDto> Coverages);

public record PolicyClaimRowDto(int Id, string ClaimNumber, int? TermNumber, DateOnly IncidentDate, string IncidentTypeLabel,
    ClaimStatus Status, decimal Paid, decimal Outstanding, decimal Incurred);

public record AdminPolicyDetailDto(
    int Id, string PolicyNumber, ProductLine ProductLine, bool IsActive, string HolderName, string? AccountEmail,
    List<AdminPolicyCar> Cars, InsuredProperty? Home, InsuredBusiness? Business, List<PolicyTermDto> Terms,
    List<PolicyClaimRowDto> Claims, decimal PremiumTotal, bool PremiumNotRecorded, int ClaimCount, int OpenClaimCount, decimal Incurred,
    string State, PolicyStatus Status, DateOnly? CancelledOn, PolicyEndReason? EndReason);
