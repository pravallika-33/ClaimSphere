using ClaimSphere.Api.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ClaimSphere.Api.Services.Security;

// /health: can the app open its database? The answer shows only "Healthy" or "Unhealthy"; the reason stays in the log.
public class DatabaseHealthCheck(ApplicationDbContext context) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext healthContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await context.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The database can't be reached.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("The database can't be reached.", ex);
        }
    }
}
