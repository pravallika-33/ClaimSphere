using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// The claim's risk level (B2b): the risk signals and the open evidence findings add up to
// points, and the points to Low / Medium / High, always with the reasons. It routes a High-risk
// New claim to a senior adjuster and keeps automatic approval (B3) away from risky claims; it
// never decides a claim. Also referrals for investigation.
public class RiskLevelService
{
    public const int HighSignalPoints = 3;
    public const int MediumSignalPoints = 2;
    public const int LowSignalPoints = 1;
    public const int LowSignalsCap = 2;
    public const int FindingPoints = 2;
    public const int MoneyAtStakePoints = 3;
    public const int MediumFrom = 3;
    public const int HighFrom = 6;
    public const int MinimumTextLength = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly EvidenceCheckService _evidence;
    private readonly RiskSignalService _signals;
    private readonly AssignmentService _assignment;
    private readonly IActivityLogger _activityLogger;

    public RiskLevelService(ApplicationDbContext context, EvidenceCheckService evidence, RiskSignalService signals,
        AssignmentService assignment, IActivityLogger activityLogger)
    {
        _context = context;
        _evidence = evidence;
        _signals = signals;
        _assignment = assignment;
        _activityLogger = activityLogger;
    }

    // The points and reasons, from what the checks found.
    public static (RiskLevel Level, int Score, List<RiskReason> Reasons) Score(List<RiskSignal> signals, List<EvidenceFinding> findings)
    {
        var reasons = new List<RiskReason>();
        foreach (var s in signals.Where(s => s.Strength == RiskStrength.High))
            reasons.Add(new RiskReason("High signal", s.Title, HighSignalPoints));
        foreach (var f in findings.Where(f => f.Current && !f.Minor && f.Resolution is null))
            reasons.Add(new RiskReason("Evidence check", f.MoneyAtStake is null ? f.Title : $"{f.Title} · money at stake",
                f.MoneyAtStake is null ? FindingPoints : MoneyAtStakePoints));
        foreach (var s in signals.Where(s => s.Strength == RiskStrength.Medium))
            reasons.Add(new RiskReason("Medium signal", s.Title, MediumSignalPoints));
        var low = signals.Where(s => s.Strength == RiskStrength.Low).ToList();
        if (low.Count > 0)
            reasons.Add(new RiskReason("Low signals", $"{low.Count} for context ({string.Join("; ", low.Select(s => s.Title.ToLowerInvariant()))})",
                Math.Min(low.Count * LowSignalPoints, LowSignalsCap)));

        var score = reasons.Sum(r => r.Points);
        var level = score >= HighFrom ? RiskLevel.High : score >= MediumFrom ? RiskLevel.Medium : RiskLevel.Low;
        return (level, score, reasons.OrderByDescending(r => r.Points).ToList());
    }

    // Works the level out again, keeps it on the claim, and routes a High-risk New claim to a
    // senior adjuster.
    public async Task<RiskLevelDto> UpdateAsync(int claimId, CancellationToken cancellationToken = default, bool route = true)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claimId, CarOnlyFeatures.RiskChecks, cancellationToken);
        var signals = await _signals.GetAsync(claimId, cancellationToken);
        var evidence = await _evidence.GetAsync(claimId, cancellationToken);
        var (level, score, reasons) = Score(signals.Signals, evidence.Findings);

        var claim = await _context.Claims.Include(c => c.AssignedEmployee).FirstAsync(c => c.Id == claimId, cancellationToken);
        var json = JsonSerializer.Serialize(reasons, Json);
        if (claim.RiskUpdatedAt is null || claim.RiskLevel != level || claim.RiskScore != score || claim.RiskReasonsJson != json)
        {
            if (claim.RiskUpdatedAt is not null && claim.RiskLevel != level)
            {
                _activityLogger.Log(ActivityAction.RiskLevelChanged, claim.Id, nameof(Claim), claim.Id,
                    previousState: claim.RiskLevel.ToString(), newState: level.ToString(), reason: reasons.FirstOrDefault()?.Text);
            }
            (claim.RiskLevel, claim.RiskScore, claim.RiskReasonsJson, claim.RiskUpdatedAt) = (level, score, json, DateTime.UtcNow);
        }

        if (route && level == RiskLevel.High && claim.Status == ClaimStatus.New
            && claim.AssignedEmployee is { } current && current.AdjusterLevel != AdjusterLevel.Senior
            && await _assignment.AssignAsync(claim, requireSenior: true) is { } senior && senior.Id != current.Id)
        {
            claim.AssignedEmployeeId = senior.Id;
            _activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), senior.Id,
                previousState: $"{current.FirstName} {current.LastName}", newState: $"{senior.FirstName} {senior.LastName}",
                reason: "High risk; high-risk claims go to a senior adjuster");
        }

        if (_context.ChangeTracker.HasChanges())
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        return await DtoAsync(claim, reasons, cancellationToken);
    }

    // Open claims whose level was never worked out (e.g. from before risk levels existed), so the
    // Claims list tags them without anyone opening each claim. Doesn't move claims between
    // adjusters: that only happens when something new arrives.
    public async Task BackfillAsync(CancellationToken cancellationToken = default)
    {
        var ids = await _context.Claims
            .Where(c => c.RiskUpdatedAt == null && CarOnlyFeatures.AutoProducts.Contains(c.Policy.ProductLine)
                && (c.Status == ClaimStatus.New || c.Status == ClaimStatus.UnderReview || c.Status == ClaimStatus.MoreInfoRequired))
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            await UpdateAsync(id, cancellationToken, route: false);
        }
    }

    // Investigations ---------------------------------------------------------------------------

    public async Task<string?> OpenInvestigationAsync(int claimId, string? reason, int employeeId)
    {
        var claim = await _context.Claims.FirstAsync(c => c.Id == claimId);
        if (claim.Status is not (ClaimStatus.New or ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired))
        {
            return "Only an open claim can be referred for investigation.";
        }
        if (claim.UnderInvestigation)
        {
            return "This claim is already under investigation.";
        }
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < MinimumTextLength)
        {
            return $"Write why it needs investigating (at least {MinimumTextLength} characters).";
        }

        var investigation = new ClaimInvestigation { ClaimId = claimId, Reason = Cut(text, 500), OpenedByEmployeeId = employeeId };
        _context.ClaimInvestigations.Add(investigation);
        claim.UnderInvestigation = true;
        await _context.SaveChangesAsync();
        _activityLogger.Log(ActivityAction.InvestigationOpened, claimId, nameof(ClaimInvestigation), investigation.Id,
            newState: "Under investigation", reason: investigation.Reason);
        await _context.SaveChangesAsync();
        return null;
    }

    public async Task<string?> CloseInvestigationAsync(int claimId, InvestigationOutcome outcome, string? findings, int employeeId)
    {
        var investigation = await _context.ClaimInvestigations.Include(i => i.Claim)
            .FirstOrDefaultAsync(i => i.ClaimId == claimId && i.ClosedAt == null);
        if (investigation is null)
        {
            return "This claim isn't under investigation.";
        }
        if (!Enum.IsDefined(outcome))
        {
            return "Choose Cleared or Fraud confirmed.";
        }
        var text = findings?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < MinimumTextLength)
        {
            return $"Write what the investigation found (at least {MinimumTextLength} characters).";
        }

        (investigation.ClosedAt, investigation.Outcome, investigation.Findings, investigation.ClosedByEmployeeId) =
            (DateTime.UtcNow, outcome, Cut(text, 1000), employeeId);
        investigation.Claim.UnderInvestigation = false;
        _activityLogger.Log(ActivityAction.InvestigationClosed, claimId, nameof(ClaimInvestigation), investigation.Id,
            previousState: "Under investigation", newState: outcome == InvestigationOutcome.Cleared ? "Cleared" : "Fraud confirmed",
            reason: investigation.Findings);
        await _context.SaveChangesAsync();
        return null;
    }

    private async Task<RiskLevelDto> DtoAsync(Claim claim, List<RiskReason> reasons, CancellationToken cancellationToken)
    {
        var open = await _context.ClaimInvestigations.AsNoTracking()
            .Where(i => i.ClaimId == claim.Id)
            .OrderByDescending(i => i.OpenedAt)
            .Select(i => new InvestigationDto(i.Reason, DateTime.SpecifyKind(i.OpenedAt, DateTimeKind.Utc),
                i.OpenedByEmployee.FirstName + " " + i.OpenedByEmployee.LastName, i.ClosedAt == null ? null : DateTime.SpecifyKind(i.ClosedAt.Value, DateTimeKind.Utc),
                i.Outcome, i.Findings))
            .ToListAsync(cancellationToken);
        return new RiskLevelDto(claim.RiskLevel, claim.RiskScore, reasons, claim.UnderInvestigation, open.FirstOrDefault(i => i.ClosedAt == null), open);
    }

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;
}

public record RiskReason(string Kind, string Text, int Points);

public record InvestigationDto(string Reason, DateTime OpenedAt, string OpenedByName, DateTime? ClosedAt, InvestigationOutcome? Outcome, string? Findings);

public record RiskLevelDto(RiskLevel Level, int Score, List<RiskReason> Reasons, bool UnderInvestigation, InvestigationDto? OpenInvestigation,
    List<InvestigationDto> History);
