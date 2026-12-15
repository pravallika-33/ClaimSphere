using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Who works on a claim (C3):
// - A claim gets an adjuster after automatic approval has been tried, so a claim approved
//   automatically never takes anyone's time.
// - High severity ($10,000 or more) or High risk goes to a senior adjuster.
// - The least busy eligible adjuster gets it, counting work in points: Low 1, Medium 2, High 3,
//   and half for a claim waiting on the customer. Capacity is in the same points.
// - A claim approved automatically still needs someone to pay it: it goes to the least busy
//   adjuster (any level) for the settlement and counts half a point.
// - When an adjuster is set inactive, their open claims go to someone else.
public class AssignmentService
{
    public const decimal PaymentPoints = 0.5m;

    private static readonly ClaimStatus[] OpenStatuses =
    {
        ClaimStatus.New,
        ClaimStatus.UnderReview,
        ClaimStatus.MoreInfoRequired
    };

    // Approved and being paid: the adjuster still has the settlement to do.
    private static readonly ClaimStatus[] PaymentStatuses =
    {
        ClaimStatus.Approved,
        ClaimStatus.SettlementInProgress
    };

    private readonly ApplicationDbContext _context;

    public AssignmentService(ApplicationDbContext context)
    {
        _context = context;
    }

    // How much work a claim is, in points.
    public static decimal Points(ClaimSeverity severity, ClaimStatus status) =>
        (severity switch { ClaimSeverity.High => 3m, ClaimSeverity.Medium => 2m, _ => 1m })
        * (status == ClaimStatus.MoreInfoRequired ? 0.5m : 1m);

    public static bool NeedsSenior(Claim claim) =>
        claim.Severity == ClaimSeverity.High || claim.RiskLevel == RiskLevel.High;

    // A claim approved automatically, waiting for its payment.
    private static bool IsAutoPayment(ClaimStatus status, DateTime? autoApprovedAt) =>
        autoApprovedAt != null && PaymentStatuses.Contains(status);

    // Claims that are an adjuster's work: to review, or approved automatically and waiting to be paid. The admin
    // Dashboard (stage 8d) counts with this too, so it always agrees with the assignment.
    public IQueryable<Claim> WorkClaims() =>
        _context.Claims.Where(c => OpenStatuses.Contains(c.Status) || (c.AutoApprovedAt != null && PaymentStatuses.Contains(c.Status)));

    // Each adjuster's open work: how many claims, and their points (automatically approved claims to pay are half a
    // point each).
    public async Task<Dictionary<int, (int Claims, decimal Points)>> WorkAsync(IEnumerable<int>? employeeIds = null)
    {
        var query = WorkClaims().Where(c => c.AssignedEmployeeId != null);
        if (employeeIds is not null)
        {
            var ids = employeeIds.ToList();
            query = query.Where(c => ids.Contains(c.AssignedEmployeeId!.Value));
        }
        var open = await query.Select(c => new { EmployeeId = c.AssignedEmployeeId!.Value, c.Severity, c.Status, c.AutoApprovedAt }).ToListAsync();
        return open.GroupBy(c => c.EmployeeId).ToDictionary(g => g.Key,
            g => (g.Count(), g.Sum(c => IsAutoPayment(c.Status, c.AutoApprovedAt) ? PaymentPoints : Points(c.Severity, c.Status))));
    }

    // Each adjuster's open work in points.
    public async Task<Dictionary<int, decimal>> WorkloadsAsync(IEnumerable<int>? employeeIds = null) =>
        (await WorkAsync(employeeIds)).ToDictionary(w => w.Key, w => w.Value.Points);

    // The adjuster who should take this claim, or null if everyone eligible is at capacity.
    public async Task<Employee?> AssignAsync(Claim claim, bool requireSenior = false, int? exceptEmployeeId = null)
    {
        if (IsAutoPayment(claim.Status, claim.AutoApprovedAt))
        {
            return await PaymentAdjusterAsync(claim, exceptEmployeeId);
        }

        // Only adjusters who handle this kind of claim (LOB Phase 4b); the department is the team the
        // claim belongs to, not a routing rule (LOB_EXPANSION_PLAN.md §9.3).
        var family = await FamilyOfAsync(claim);
        var candidates = (await _context.Employees.Include(e => e.Specialties)
            .Where(e => e.IsActive
                        && e.Role == EmployeeRole.Adjuster
                        && e.Id != exceptEmployeeId)
            .ToListAsync())
            .Where(e => Handles(e, family))
            .ToList();

        if (requireSenior || NeedsSenior(claim))
        {
            candidates = candidates.Where(e => e.AdjusterLevel == AdjusterLevel.Senior).ToList();
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var workloads = await WorkloadsAsync(candidates.Select(c => c.Id));
        return candidates
            .Select(e => new { Employee = e, Workload = workloads.GetValueOrDefault(e.Id, 0m) })
            .Where(x => x.Workload < x.Employee.DailyCapacity)
            .OrderBy(x => x.Workload)
            .ThenBy(x => x.Employee.Id)
            .Select(x => x.Employee)
            .FirstOrDefault();
    }

    // Who pays an automatically approved claim: the least busy active adjuster of any level, with
    // room if possible. A payment never waits, so when everyone is full the least busy takes it.
    private async Task<Employee?> PaymentAdjusterAsync(Claim claim, int? exceptEmployeeId)
    {
        var family = await FamilyOfAsync(claim);
        var candidates = (await _context.Employees.Include(e => e.Specialties)
            .Where(e => e.IsActive && e.Role == EmployeeRole.Adjuster && e.Id != exceptEmployeeId)
            .ToListAsync())
            .Where(e => Handles(e, family))
            .ToList();
        var workloads = await WorkloadsAsync(candidates.Select(c => c.Id));
        return candidates
            .Select(e => new { Employee = e, Workload = workloads.GetValueOrDefault(e.Id, 0m) })
            .OrderBy(x => x.Workload + PaymentPoints > x.Employee.DailyCapacity)
            .ThenBy(x => x.Workload)
            .ThenBy(x => x.Employee.Id)
            .Select(x => x.Employee)
            .FirstOrDefault();
    }

    // The kinds of claim an adjuster handles; one with none recorded handles Auto, as every adjuster
    // did before specialties existed.
    public static IReadOnlyList<ProductFamily> SpecialtiesOf(Employee employee) =>
        employee.Specialties.Count == 0 ? new[] { ProductFamily.Auto } : employee.Specialties.Select(s => s.Family).Order().ToList();

    public static bool Handles(Employee employee, ProductFamily family) => SpecialtiesOf(employee).Contains(family);

    private async Task<ProductFamily> FamilyOfAsync(Claim claim)
    {
        var product = claim.Policy?.ProductLine
            ?? await _context.Policies.Where(p => p.Id == claim.PolicyId).Select(p => p.ProductLine).FirstOrDefaultAsync();
        return BusinessNumbers.FamilyOf(product);
    }

    // Needs an adjuster: open for review, or approved automatically and waiting for its payment.
    private static bool NeedsAdjuster(Claim claim) =>
        OpenStatuses.Contains(claim.Status) || IsAutoPayment(claim.Status, claim.AutoApprovedAt);

    // Right after submit, once automatic approval has been tried: a claim without an adjuster gets
    // one now, to review it or, if it was approved automatically, to pay it. (A review that finds
    // nobody with room waits, and RetryUnassignedAsync picks it up later.)
    public async Task<Employee?> AssignNewClaimAsync(int claimId, IActivityLogger activityLogger)
    {
        var claim = await _context.Claims.FirstAsync(c => c.Id == claimId);
        if (claim.AssignedEmployeeId is not null || !NeedsAdjuster(claim))
        {
            return null;
        }
        var employee = await AssignAsync(claim);
        if (employee is null)
        {
            return null;
        }
        claim.AssignedEmployeeId = employee.Id;
        activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), employee.Id,
            reason: IsAutoPayment(claim.Status, claim.AutoApprovedAt) ? "Approved automatically: assigned to arrange the payment"
                : NeedsSenior(claim) ? "High severity or High risk: a senior adjuster" : null);
        await _context.SaveChangesAsync();
        return employee;
    }

    // Open claims left without an adjuster (everyone eligible was at capacity when they came
    // in) are retried, oldest first, with the same rules as AssignAsync. Runs when an adjuster
    // frees up capacity and at startup. Each assignment is saved before the next so the
    // workload counts stay current. Returns how many claims were assigned.
    public async Task<int> RetryUnassignedAsync(IActivityLogger activityLogger)
    {
        var waiting = await _context.Claims
            .Where(c => c.AssignedEmployeeId == null
                && (OpenStatuses.Contains(c.Status) || (c.AutoApprovedAt != null && PaymentStatuses.Contains(c.Status))))
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToListAsync();

        var assigned = 0;
        foreach (var claim in waiting)
        {
            var employee = await AssignAsync(claim);
            if (employee is null)
            {
                continue;
            }

            claim.AssignedEmployeeId = employee.Id;
            activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), employee.Id,
                reason: IsAutoPayment(claim.Status, claim.AutoApprovedAt) ? "Approved automatically: assigned to arrange the payment" : "Assigned on retry");
            await _context.SaveChangesAsync();
            assigned++;
        }

        return assigned;
    }

    // An adjuster was set inactive: each of their open claims goes to the least busy eligible
    // colleague, or waits unassigned (and is retried) if nobody has room. Returns how many moved.
    public async Task<int> ReassignFromAsync(int employeeId, IActivityLogger activityLogger)
    {
        var leaving = await _context.Employees.FirstAsync(e => e.Id == employeeId);
        // Claims to review, and approved claims still to be paid (any approval).
        var claims = await _context.Claims
            .Where(c => c.AssignedEmployeeId == employeeId && (OpenStatuses.Contains(c.Status) || PaymentStatuses.Contains(c.Status)))
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToListAsync();

        var moved = 0;
        foreach (var claim in claims)
        {
            // A claim already approved only needs paying, so anyone can take it.
            var next = PaymentStatuses.Contains(claim.Status)
                ? await PaymentAdjusterAsync(claim, employeeId)
                : await AssignAsync(claim, exceptEmployeeId: employeeId);
            claim.AssignedEmployeeId = next?.Id;
            activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), next?.Id,
                previousState: $"{leaving.FirstName} {leaving.LastName}",
                newState: next is null ? "Waiting for an adjuster" : $"{next.FirstName} {next.LastName}",
                reason: $"{leaving.FirstName} {leaving.LastName} is no longer active");
            await _context.SaveChangesAsync();
            if (next is not null) moved++;
        }

        return moved;
    }
}
