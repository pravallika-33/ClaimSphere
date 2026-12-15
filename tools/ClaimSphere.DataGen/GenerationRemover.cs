using System.Linq.Expressions;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.DataGen;

// `datagen remove`: deletes one generation run's rows and everything hanging off them, and nothing else. That
// includes anything added in the app since (a note or a document on a generated claim, a claim filed on a generated
// policy, a login a generated customer created). Demo claims assigned to a generated adjuster go back to the
// unassigned queue; a generated adjuster whose name is on demo work (a note, a decision) is kept but deactivated.
// Live events about the removed claims and policies that haven't been sent yet are deleted too (stage 10), so the Live
// dashboard never shows something that no longer exists; events already sent are in Fabric and stay there.
public static class GenerationRemover
{
    public record Report(int RunId, Dictionary<string, int> Removed, int ClaimsUnassigned, List<string> AdjustersKept);

    public static async Task<Report> RemoveAsync(ApplicationDbContext db, int runId, CancellationToken ct = default)
    {
        var removed = new Dictionary<string, int>();

        async Task Delete<T>(string name, Expression<Func<T, bool>> which) where T : class
        {
            var rows = await db.Set<T>().Where(which).ToListAsync(ct);
            if (rows.Count == 0) return;
            db.Set<T>().RemoveRange(rows);
            await db.SaveChangesAsync(ct);
            removed[name] = removed.GetValueOrDefault(name) + rows.Count;
        }

        var customerIds = await db.Customers.Where(c => c.GenerationRunId == runId).Select(c => c.Id).ToListAsync(ct);
        var policyIds = await db.Policies.Where(p => p.GenerationRunId == runId || customerIds.Contains(p.CustomerId))
            .Select(p => p.Id).ToListAsync(ct);
        var claimIds = await db.Claims
            .Where(c => c.GenerationRunId == runId || policyIds.Contains(c.PolicyId) || customerIds.Contains(c.CustomerId))
            .Select(c => c.Id).ToListAsync(ct);
        var claimantIds = await db.Claims.Where(c => claimIds.Contains(c.Id) && c.ThirdPartyClaimantId != null)
            .Select(c => c.ThirdPartyClaimantId!.Value).ToListAsync(ct);
        var employeeIds = await db.Employees.Where(e => e.GenerationRunId == runId).Select(e => e.Id).ToListAsync(ct);

        // Live events not sent yet about what is removed (a claim by its number; a policy event by the policy's).
        var claimNumbers = (await db.Claims.Where(c => claimIds.Contains(c.Id)).Select(c => c.ClaimNumber).ToListAsync(ct)).ToHashSet();
        var policyNumbers = (await db.Policies.Where(p => policyIds.Contains(p.Id)).Select(p => p.PolicyNumber).ToListAsync(ct)).ToHashSet();
        var unsent = await db.OutboxEvents.Where(e => e.SentAt == null).Select(e => new { e.Id, e.Content }).ToListAsync(ct);
        var staleEvents = unsent.Where(e => IsAbout(e.Content, claimNumbers, policyNumbers)).Select(e => e.Id).ToList();
        await Delete<OutboxEvent>("OutboxEvents (not sent)", x => staleEvents.Contains(x.Id));

        // Claims: everything that points at them, then the claims and their third-party claimants.
        var evaluationIds = await db.ClaimEvaluations.Where(x => claimIds.Contains(x.ClaimId)).Select(x => x.Id).ToListAsync(ct);
        await Delete<EvaluationLineItem>("EvaluationLineItems", x => evaluationIds.Contains(x.ClaimEvaluationId));
        await Delete<ClaimEvaluation>("ClaimEvaluations", x => claimIds.Contains(x.ClaimId));
        await Delete<DocumentAnalysis>("DocumentAnalyses", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimEvidenceFinding>("ClaimEvidenceFindings", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimPendingDocument>("ClaimPendingDocuments", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimDocument>("ClaimDocuments", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimAiSummary>("ClaimAiSummaries", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimIncidentTypeCorrection>("ClaimIncidentTypeCorrections", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimInvestigation>("ClaimInvestigations", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimSettlement>("ClaimSettlements", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimNote>("ClaimNotes", x => claimIds.Contains(x.ClaimId));
        await Delete<InformationRequest>("InformationRequests", x => claimIds.Contains(x.ClaimId));
        await Delete<CustomerMessage>("CustomerMessages", x => x.ClaimId != null && claimIds.Contains(x.ClaimId.Value));
        await Delete<ActivityLog>("ActivityLogs", x => x.ClaimId != null && claimIds.Contains(x.ClaimId.Value));
        await Delete<ClaimCoverage>("ClaimCoverages", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimStatusChange>("ClaimStatusHistory", x => claimIds.Contains(x.ClaimId));
        await Delete<ClaimTransaction>("ClaimTransactions", x => claimIds.Contains(x.ClaimId));
        // A claim's car, home, liability and workers' comp details belong to it (owned) and go with it.
        await Delete<Claim>("Claims", x => claimIds.Contains(x.Id));
        await Delete<ThirdPartyClaimant>("ThirdPartyClaimants", x => claimantIds.Contains(x.Id));

        // Adjusters: demo claims they hold go back to the queue; one whose name is on demo work stays, inactive.
        var held = await db.Claims.Where(c => c.AssignedEmployeeId != null && employeeIds.Contains(c.AssignedEmployeeId.Value)).ToListAsync(ct);
        foreach (var claim in held) claim.AssignedEmployeeId = null;
        await db.SaveChangesAsync(ct);
        var kept = new List<string>();
        foreach (var id in employeeIds)
        {
            try
            {
                await Delete<AppUser>("Logins", u => u.EmployeeId == id);
                await Delete<EmployeeSpecialty>("EmployeeSpecialties", s => s.EmployeeId == id);
                await Delete<Employee>("Employees", e => e.Id == id);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var employee = await db.Employees.SingleAsync(e => e.Id == id, ct);
                employee.IsActive = false;
                employee.DailyCapacity = 0;
                await db.SaveChangesAsync(ct);
                kept.Add($"{employee.FirstName} {employee.LastName}");
            }
        }

        // Policies, then customers, with what hangs off them.
        await Delete<VehicleRequest>("VehicleRequests", x => policyIds.Contains(x.PolicyId) || customerIds.Contains(x.CustomerId));
        await Delete<ClaimDraft>("ClaimDrafts", x => customerIds.Contains(x.CustomerId) || (x.PolicyId != null && policyIds.Contains(x.PolicyId.Value)));
        await Delete<PolicyCoverage>("PolicyCoverages", x => policyIds.Contains(x.PolicyId));
        await Delete<PolicyVehicle>("PolicyVehicles", x => policyIds.Contains(x.PolicyId));
        await Delete<InsuredProperty>("InsuredProperties", x => policyIds.Contains(x.PolicyId));
        await Delete<InsuredBusiness>("InsuredBusinesses", x => policyIds.Contains(x.PolicyId));
        await Delete<PolicyTerm>("PolicyTerms", x => policyIds.Contains(x.PolicyId));
        await Delete<Policy>("Policies", x => policyIds.Contains(x.Id));
        await Delete<Vehicle>("Vehicles", x => customerIds.Contains(x.CustomerId));
        await Delete<CustomerMessage>("CustomerMessages", x => customerIds.Contains(x.CustomerId));
        await Delete<AiUsageRecord>("AiUsageRecords", x => customerIds.Contains(x.CustomerId));
        await Delete<AppUser>("Logins", u => u.CustomerId != null && customerIds.Contains(u.CustomerId.Value));
        await Delete<Customer>("Customers", x => customerIds.Contains(x.Id));

        if (kept.Count == 0) await Delete<DataGenerationRun>("DataGenerationRuns", r => r.Id == runId);
        return new Report(runId, removed, held.Count, kept);
    }

    private static bool IsAbout(string content, HashSet<string> claimNumbers, HashSet<string> policyNumbers)
    {
        using var json = JsonDocument.Parse(content);
        var root = json.RootElement;
        if (root.TryGetProperty("claimNumber", out var claim)) return claimNumbers.Contains(claim.GetString() ?? "");
        return root.TryGetProperty("policyNumber", out var policy) && policyNumbers.Contains(policy.GetString() ?? "");
    }
}
