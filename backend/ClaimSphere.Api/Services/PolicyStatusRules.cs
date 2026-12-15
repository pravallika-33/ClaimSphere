using System.Globalization;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Stage 6: a policy's status and what it means for claims. A policy is Active while in force; it becomes
// Expired when its last term ends without a renewal, Not renewed when the customer or insurer decides so at
// the end of a term, or Cancelled before its term is over. A cancelled policy covers nothing from its
// cancellation date (12:01 AM) on. IsActive follows Status for the older code that reads it.
public static class PolicyStatusRules
{
    // How long after a policy ends its customer can still report something that happened while it was in force.
    public const int ReportMonthsAfterEnd = 12;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    // The day the policy stopped: its cancellation date, else the end of its last term.
    public static DateOnly EndedOn(Policy policy) => policy.CancelledOn ?? policy.ExpirationDate;

    public static bool CanReport(Policy policy, DateOnly today) =>
        policy.Status == PolicyStatus.Active || EndedOn(policy) >= today.AddMonths(-ReportMonthsAfterEnd);

    public static string? CannotReportError(Policy policy, DateOnly today) =>
        CanReport(policy, today) ? null
            : $"Policy {policy.PolicyNumber} ended on {Day(EndedOn(policy))}. Claims can be reported up to {ReportMonthsAfterEnd} months after a policy ends.";

    // An incident on or after the cancellation date isn't covered.
    public static string? CancelledError(Policy policy, DateOnly incidentDate) =>
        policy.CancelledOn is { } cancelled && incidentDate >= cancelled
            ? $"Policy {policy.PolicyNumber} was cancelled on {Day(cancelled)}, so it doesn't cover anything that happened from that day on."
            : null;

    public static void Cancel(Policy policy, DateOnly on, PolicyEndReason reason)
    {
        policy.Status = PolicyStatus.Cancelled;
        policy.CancelledOn = on;
        policy.EndReason = reason;
        policy.IsActive = false;
    }

    // Set when the last term ends and it isn't renewed.
    public static void MarkNotRenewed(Policy policy, PolicyEndReason reason)
    {
        policy.Status = PolicyStatus.NotRenewed;
        policy.EndReason = reason;
        policy.IsActive = false;
    }

    // Active policies whose last term has ended become Expired. Returns how many changed.
    public static async Task<int> ExpireEndedAsync(ApplicationDbContext context, DateOnly today, CancellationToken cancellationToken = default)
    {
        var ended = await context.Policies
            .Where(p => p.Status == PolicyStatus.Active && p.ExpirationDate < today)
            .ToListAsync(cancellationToken);
        foreach (var policy in ended)
        {
            policy.Status = PolicyStatus.Expired;
            policy.IsActive = false;
        }
        if (ended.Count > 0) await context.SaveChangesAsync(cancellationToken);
        return ended.Count;
    }

    private static string Day(DateOnly date) => date.ToString("MMM d, yyyy", Us);
}

// Marks ended policies as Expired at start-up and then every hour, so lists and reports can filter on it.
public class PolicyExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PolicyExpiryService> _logger;

    public PolicyExpiryService(IServiceScopeFactory scopes, ILogger<PolicyExpiryService> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var expired = await PolicyStatusRules.ExpireEndedAsync(context, BusinessClock.Today, stoppingToken);
                if (expired > 0) _logger.LogInformation("Marked {Count} ended policy(ies) as expired.", expired);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't update expired policies; trying again in an hour.");
            }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}
