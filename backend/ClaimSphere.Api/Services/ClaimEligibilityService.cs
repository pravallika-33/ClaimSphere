using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Deterministic early-eligibility screening for the Report-a-Claim flow. Validation only,
// never the final claim decision: only a clearly-invalid policy/vehicle/date blocks
// submission. Reported incident facts map to coverage components; a component whose
// coverage is not included is recorded and surfaced, never a reason to block
// (Policy/Vehicle rules §9-§10). Ambiguity is never treated as denial.
public class ClaimEligibilityService
{
    private readonly ApplicationDbContext _context;

    public ClaimEligibilityService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<bool> IsPolicyOwnedByCustomerAsync(int policyId, int customerId) =>
        await _context.Policies.AsNoTracking().AnyAsync(p => p.Id == policyId && p.CustomerId == customerId);

    // Check 1 (E01, E04): run after the customer selects a vehicle/policy.
    public async Task<PolicySelectionResult> CheckPolicySelectionAsync(int customerId, int policyId, int? vehicleId = null)
    {
        var policy = await _context.Policies
            .AsNoTracking()
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.InsuredProperty)
            .FirstOrDefaultAsync(p => p.Id == policyId);

        if (policy is null)
        {
            return new PolicySelectionResult(false, $"Policy {policyId} does not exist.");
        }

        if (policy.CustomerId != customerId)
        {
            return new PolicySelectionResult(false, "This policy does not belong to your account.");
        }

        if (PolicyStatusRules.CannotReportError(policy, BusinessClock.Today) is { } endedError)
        {
            return new PolicySelectionResult(false, endedError);
        }

        // A home policy insures its home (LOB Phase 4b); there's no vehicle to check.
        if (BusinessNumbers.FamilyOf(policy.ProductLine) == ProductFamily.Property)
        {
            return policy.InsuredProperty is null
                ? new PolicySelectionResult(false, "This policy has no insured home on file.")
                : new PolicySelectionResult(true, null);
        }

        // E04: the policy insures a vehicle, and — once one is chosen — it's on this policy.
        // Without a chosen vehicle, a multi-vehicle policy still passes this check; the
        // choice itself is enforced at submission (ClaimCreationService.ResolveVehicle).
        if (policy.PolicyVehicles.Count == 0)
        {
            return new PolicySelectionResult(false, "This policy has no insured vehicle on file.");
        }

        if (vehicleId is not null)
        {
            var (_, vehicleError) = ClaimCreationService.ResolveVehicle(policy, vehicleId, customerId);
            if (vehicleError is not null)
            {
                return new PolicySelectionResult(false, vehicleError);
            }
        }

        return new PolicySelectionResult(true, null);
    }

    // Check 2 (E02, E03): run after the customer enters the incident date.
    public async Task<IncidentDateResult> CheckIncidentDateAsync(int policyId, DateOnly incidentDate)
    {
        var policy = await _context.Policies.AsNoTracking().FirstOrDefaultAsync(p => p.Id == policyId);
        if (policy is null)
        {
            return new IncidentDateResult(false, $"Policy {policyId} does not exist.");
        }

        if (incidentDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return new IncidentDateResult(false, "Incident date cannot be in the future.");
        }

        if (incidentDate < policy.EffectiveDate || incidentDate > policy.ExpirationDate)
        {
            return new IncidentDateResult(false,
                "We can't continue with this policy for the selected incident date because the policy was not active on that date.");
        }

        if (PolicyStatusRules.CancelledError(policy, incidentDate) is { } cancelledError)
        {
            return new IncidentDateResult(false, cancelledError);
        }

        return new IncidentDateResult(true, null);
    }

    // Check 3 (C2): the chosen car was on the policy on the incident date.
    public async Task<IncidentDateResult> CheckVehicleCoveredOnAsync(int policyId, int vehicleId, DateOnly incidentDate)
    {
        var link = await _context.PolicyVehicles.AsNoTracking().Include(pv => pv.Vehicle)
            .FirstOrDefaultAsync(pv => pv.PolicyId == policyId && pv.VehicleId == vehicleId);
        if (link is null)
        {
            return new IncidentDateResult(false, "This car isn't on the selected policy.");
        }
        var error = ClaimCreationService.CoverageDateError(link, incidentDate);
        return new IncidentDateResult(error is null, error);
    }

    // The same checkpoint for a home (LOB Phase 4b): the policy and its home, the date, what was damaged
    // and the coverages it reaches, as PropertyClaimIntake decides at submission.
    public async Task<ClaimEligibilityResult> CheckHomeClaimEligibilityAsync(int customerId, int policyId, DateOnly incidentDate, HomeFacts facts)
    {
        var checks = new List<EligibilityCheckItem>();
        var policyResult = await CheckPolicySelectionAsync(customerId, policyId);
        checks.Add(new EligibilityCheckItem("Policy belongs to you", policyResult.Eligible, policyResult.Message));
        checks.Add(new EligibilityCheckItem("Home is insured under this policy", policyResult.Eligible, policyResult.Message));
        var dateResult = await CheckIncidentDateAsync(policyId, incidentDate);
        checks.Add(new EligibilityCheckItem("Incident date is valid", dateResult.Eligible, dateResult.Message));
        checks.Add(new EligibilityCheckItem("What was damaged is reported", facts.Any,
            facts.Any ? null : "Select at least one of the listed items."));

        var policyCoverages = await _context.PolicyCoverages.AsNoTracking().Where(c => c.PolicyId == policyId).ToListAsync();
        var components = policyResult.Eligible ? PropertyClaimIntake.Components(facts, policyCoverages) : new List<CoverageComponent>();
        return new ClaimEligibilityResult(checks, components, policyResult.Eligible && dateResult.Eligible && facts.Any);
    }

    // The Report-a-Claim wizard's single consolidated pre-submission checkpoint. Uses the
    // same policy/vehicle/date checks and the same fact→coverage derivation
    // (CoverageComponents) as ClaimCreationService, so the wizard's prediction can never
    // disagree with what submission allows.
    public async Task<ClaimEligibilityResult> CheckClaimEligibilityAsync(
        int customerId, int policyId, int? vehicleId, DateOnly incidentDate, IncidentType cause, IncidentFacts facts)
    {
        var checks = new List<EligibilityCheckItem>();

        var policyResult = await CheckPolicySelectionAsync(customerId, policyId, vehicleId);
        checks.Add(new EligibilityCheckItem("Policy belongs to you", policyResult.Eligible, policyResult.Message));
        checks.Add(new EligibilityCheckItem("Vehicle is insured under this policy", policyResult.Eligible, policyResult.Message));

        var dateResult = await CheckIncidentDateAsync(policyId, incidentDate);
        checks.Add(new EligibilityCheckItem("Incident date is valid", dateResult.Eligible, dateResult.Message));

        var carResult = vehicleId is { } chosenVehicle && policyResult.Eligible
            ? await CheckVehicleCoveredOnAsync(policyId, chosenVehicle, incidentDate)
            : new IncidentDateResult(true, null);
        if (vehicleId is not null && policyResult.Eligible)
        {
            checks.Add(new EligibilityCheckItem("Car covered on the incident date", carResult.Eligible, carResult.Message));
        }

        checks.Add(new EligibilityCheckItem("What happened is reported", facts.Any,
            facts.Any ? null : "Select at least one of the listed outcomes."));

        var policyCoverages = await _context.PolicyCoverages
            .AsNoTracking()
            .Where(c => c.PolicyId == policyId)
            .ToListAsync();
        var components = policyResult.Eligible
            ? CoverageComponents.Derive(cause, facts, policyCoverages)
            : new List<CoverageComponent>();

        var eligibleToContinue = policyResult.Eligible && dateResult.Eligible && carResult.Eligible && facts.Any;

        return new ClaimEligibilityResult(checks, components, eligibleToContinue);
    }
}

public record PolicySelectionResult(bool Eligible, string? Message);

public record IncidentDateResult(bool Eligible, string? Message);

public record EligibilityCheckItem(string Label, bool Passed, string? Message);

public record ClaimEligibilityResult(
    List<EligibilityCheckItem> Checks,
    List<CoverageComponent> Components,
    bool EligibleToContinue);
