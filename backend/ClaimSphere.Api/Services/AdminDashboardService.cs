using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Stage 8d: the admin Dashboard's numbers, counted in SQL instead of downloading every customer, claim and policy.
public class AdminDashboardService
{
    // Open = not yet decided and paid: the same list the Dashboard used before.
    private static readonly ClaimStatus[] OpenStatuses =
    {
        ClaimStatus.WaitingForDocuments,
        ClaimStatus.New,
        ClaimStatus.UnderReview,
        ClaimStatus.MoreInfoRequired,
        ClaimStatus.SettlementInProgress,
    };

    private readonly ApplicationDbContext _context;
    private readonly AssignmentService _assignment;

    public AdminDashboardService(ApplicationDbContext context, AssignmentService assignment)
    {
        _context = context;
        _assignment = assignment;
    }

    public async Task<AdminDashboard> GetAsync()
    {
        // Records merged into another (stage 6) aren't separate people.
        var customers = _context.Customers.AsNoTracking().Where(c => c.MergedIntoCustomerId == null);
        var claims = _context.Claims.AsNoTracking();
        var policies = _context.Policies.AsNoTracking();

        var adjusters = await _context.Employees.AsNoTracking()
            .Where(e => e.Role == EmployeeRole.Adjuster && e.IsActive)
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.FirstName, e.LastName, e.AdjusterLevel, e.DailyCapacity })
            .ToListAsync();
        var work = await _assignment.WorkAsync(adjusters.Select(a => a.Id));

        return new AdminDashboard(
            Customers: await customers.CountAsync(),
            CustomersOnline: await customers.CountAsync(c => !c.AwaitingSignUp),
            ActiveAdjusters: adjusters.Count,
            OpenClaims: await claims.CountAsync(c => OpenStatuses.Contains(c.Status)),
            OpenHighSeverity: await claims.CountAsync(c => OpenStatuses.Contains(c.Status) && c.Severity == ClaimSeverity.High),
            WaitingForAdjuster: await _assignment.WorkClaims().CountAsync(c => c.AssignedEmployeeId == null),
            Policies: await policies.CountAsync(),
            WaitingForSignUp: await policies.CountAsync(PolicyIssueService.WaitingForSignUp),
            Workload: adjusters.Select(a =>
            {
                var (count, points) = work.GetValueOrDefault(a.Id);
                return new AdjusterWorkload(a.Id, $"{a.FirstName} {a.LastName}", a.AdjusterLevel, count, points, a.DailyCapacity);
            }).ToList());
    }
}

public record AdminDashboard(int Customers, int CustomersOnline, int ActiveAdjusters, int OpenClaims, int OpenHighSeverity,
    int WaitingForAdjuster, int Policies, int WaitingForSignUp, List<AdjusterWorkload> Workload);

public record AdjusterWorkload(int EmployeeId, string Name, AdjusterLevel? Level, int OpenClaims, decimal Points, int Capacity);
