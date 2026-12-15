using System.Security.Claims;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

public class ActivityLogger : IActivityLogger
{
    private readonly ApplicationDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public ActivityLogger(ApplicationDbContext context, IHttpContextAccessor httpContextAccessor)
    {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
    }

    public void Log(
        ActivityAction action,
        int? claimId,
        string? entityType = null,
        int? entityId = null,
        string? previousState = null,
        string? newState = null,
        string? reason = null)
    {
        var user = _httpContextAccessor.HttpContext?.User;

        var entry = new ActivityLog
        {
            ActorUserId = _systemName is null ? ParseUserId(user) : 0,
            ActorRole = _systemName is null ? user?.FindFirstValue(ClaimTypes.Role) ?? string.Empty : "System",
            ActorDisplayName = _systemName ?? ResolveDisplayName(user),
            Action = action,
            ClaimId = claimId,
            EntityType = entityType,
            EntityId = entityId,
            PreviousState = previousState,
            NewState = newState,
            Reason = reason
        };

        _context.ActivityLogs.Add(entry);
    }

    private string? _systemName;

    public IDisposable ActAsSystem(string displayName)
    {
        var previous = _systemName;
        _systemName = displayName;
        return new Scope(() => _systemName = previous);
    }

    private sealed class Scope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private static int ParseUserId(ClaimsPrincipal? user) =>
        int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private string ResolveDisplayName(ClaimsPrincipal? user)
    {
        if (user is null)
        {
            return string.Empty;
        }

        var customerId = user.GetCustomerId();
        if (customerId is not null)
        {
            var customer = _context.Customers.Find(customerId.Value);
            return customer is not null ? $"{customer.FirstName} {customer.LastName}" : string.Empty;
        }

        var employeeId = user.GetEmployeeId();
        if (employeeId is not null)
        {
            var employee = _context.Employees.Find(employeeId.Value);
            return employee is not null ? $"{employee.FirstName} {employee.LastName}" : string.Empty;
        }

        return string.Empty;
    }
}
