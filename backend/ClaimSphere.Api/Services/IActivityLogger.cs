using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

public interface IActivityLogger
{
    // Adds the entry to the current DbContext's change tracker only — it does not call
    // SaveChangesAsync. The caller's own SaveChangesAsync (for the entity it just mutated)
    // is what actually persists the log row, so a state change and its audit row always
    // succeed or fail together.
    void Log(
        ActivityAction action,
        int? claimId,
        string? entityType = null,
        int? entityId = null,
        string? previousState = null,
        string? newState = null,
        string? reason = null);

    // While the returned scope is open, entries are recorded as ClaimSphere itself (automatic
    // approval), not as the user whose request set it off.
    IDisposable ActAsSystem(string displayName) => NoScope.Instance;

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();
        public void Dispose() { }
    }
}
