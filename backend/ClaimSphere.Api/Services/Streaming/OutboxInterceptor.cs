using System.Text.Json;
using System.Text.Json.Serialization;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.LossRuns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ClaimSphere.Api.Services.Streaming;

// What a live event carries. Only numbers, product, state, status, amounts and dates (decision 10.1): this record is
// the whole list, so a name or address can't reach Fabric by accident.
public record LiveEvent(string EventType, DateTime OccurredAt, string? ClaimNumber, string? PolicyNumber, string Product,
    string Family, string State, string? Status, decimal? Amount, string? MoneyType);

// Stage 10: turns each save into live events, added to the same save so they commit or fail with it. Registered only
// when streaming is on, so the data generator and the demo seed, which don't use the app's start-up, write none.
public class OutboxInterceptor : SaveChangesInterceptor
{
    public const string ClaimReported = "claim_reported";
    public const string ClaimStatusChanged = "claim_status_changed";
    public const string ReserveChanged = "reserve_changed";
    public const string PaymentMade = "payment_made";
    public const string RecoveryMade = "recovery_made";
    public const string PolicyIssued = "policy_issued";
    public const string PolicyCancelled = "policy_cancelled";
    public const string TermRenewed = "term_renewed";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private record ClaimFacts(string ClaimNumber, string PolicyNumber, ProductLine Product, string State, ClaimStatus Status);
    private record PolicyFacts(string PolicyNumber, ProductLine Product, string State);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is ApplicationDbContext context) AddEvents(context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ApplicationDbContext context) AddEvents(context);
        return ValueTask.FromResult(result);
    }

    private static void AddEvents(ApplicationDbContext context)
    {
        context.ChangeTracker.DetectChanges();
        var now = DateTime.UtcNow;
        var events = new List<LiveEvent>();

        var newClaims = context.ChangeTracker.Entries<Claim>().Where(e => e.State == EntityState.Added).ToList();
        foreach (var entry in newClaims)
        {
            var facts = FactsOf(context, entry.Entity);
            if (facts is not null) events.Add(ClaimEvent(ClaimReported, now, facts, entry.Entity.EstimatedLossAmount, null));
        }

        foreach (var entry in context.ChangeTracker.Entries<ClaimStatusChange>().Where(e => e.State == EntityState.Added))
        {
            var change = entry.Entity;
            // A new claim's first status belongs to its "reported" event; rebuilt rows aren't things happening now.
            if (change.IsReconstructed || change.FromStatus is null || IsAdded(context, change.Claim)) continue;
            var facts = FactsOf(context, change.Claim, change.ClaimId);
            if (facts is not null) events.Add(ClaimEvent(ClaimStatusChanged, now, facts with { Status = change.ToStatus }, null, null));
        }

        foreach (var entry in context.ChangeTracker.Entries<ClaimTransaction>().Where(e => e.State == EntityState.Added))
        {
            var money = entry.Entity;
            if (money.IsReconstructed) continue;
            var facts = FactsOf(context, money.Claim, money.ClaimId);
            if (facts is null) continue;
            var type = money.TransactionType switch
            {
                TransactionType.Payment => PaymentMade,
                TransactionType.Recovery => RecoveryMade,
                _ => ReserveChanged,
            };
            events.Add(ClaimEvent(type, now, facts, money.Amount, money.ReserveBucket.ToString()));
        }

        foreach (var entry in context.ChangeTracker.Entries<Policy>())
        {
            var policy = entry.Entity;
            if (entry.State == EntityState.Added) events.Add(PolicyEvent(PolicyIssued, now, Facts(policy), policy.Status));
            else if (entry.State == EntityState.Modified && BecameCancelled(entry)) events.Add(PolicyEvent(PolicyCancelled, now, Facts(policy), policy.Status));
        }

        foreach (var entry in context.ChangeTracker.Entries<PolicyTerm>().Where(e => e.State == EntityState.Added))
        {
            var term = entry.Entity;
            if (term.TermType != TermType.Renewal) continue;
            var facts = PolicyFactsOf(context, term.Policy, term.PolicyId);
            if (facts is not null) events.Add(PolicyEvent(TermRenewed, now, facts, null));
        }

        foreach (var live in events)
        {
            context.OutboxEvents.Add(new OutboxEvent
            {
                EventType = live.EventType, CreatedAt = now, Content = JsonSerializer.Serialize(live, Json),
            });
        }
    }

    private static bool BecameCancelled(EntityEntry<Policy> entry)
    {
        var status = entry.Property(p => p.Status);
        return status.IsModified && status.OriginalValue != PolicyStatus.Cancelled && status.CurrentValue == PolicyStatus.Cancelled;
    }

    private static bool IsAdded(ApplicationDbContext context, Claim? claim) =>
        claim is not null && context.Entry(claim).State == EntityState.Added;

    private static LiveEvent ClaimEvent(string type, DateTime now, ClaimFacts facts, decimal? amount, string? moneyType) =>
        new(type, now, facts.ClaimNumber, facts.PolicyNumber, LossRunService.ProductLabel(facts.Product),
            BusinessNumbers.FamilyOf(facts.Product).ToString(), facts.State, LossRunService.StatusLabel(facts.Status), amount, moneyType);

    private static LiveEvent PolicyEvent(string type, DateTime now, PolicyFacts facts, PolicyStatus? status) =>
        new(type, now, null, facts.PolicyNumber, LossRunService.ProductLabel(facts.Product),
            BusinessNumbers.FamilyOf(facts.Product).ToString(), facts.State,
            status is { } s ? LossRunService.PolicyStatusLabel(s) : null, null, null);

    private static PolicyFacts Facts(Policy policy) => new(policy.PolicyNumber, policy.ProductLine, policy.State);

    // The policy's details: from memory when it's loaded, else one small read by id.
    private static PolicyFacts? PolicyFactsOf(ApplicationDbContext context, Policy? policy, int policyId)
    {
        var known = policy ?? context.Policies.Local.FirstOrDefault(p => p.Id == policyId);
        if (known is not null) return Facts(known);
        return context.Policies.AsNoTracking().Where(p => p.Id == policyId)
            .Select(p => new PolicyFacts(p.PolicyNumber, p.ProductLine, p.State)).FirstOrDefault();
    }

    private static ClaimFacts? FactsOf(ApplicationDbContext context, Claim claim) => FactsOf(context, claim, claim.Id);

    private static ClaimFacts? FactsOf(ApplicationDbContext context, Claim? claim, int claimId)
    {
        var known = claim ?? context.Claims.Local.FirstOrDefault(c => c.Id == claimId);
        if (known is null)
        {
            return context.Claims.AsNoTracking().Where(c => c.Id == claimId)
                .Select(c => new ClaimFacts(c.ClaimNumber, c.Policy.PolicyNumber, c.Policy.ProductLine, c.Policy.State, c.Status))
                .FirstOrDefault();
        }
        var policy = PolicyFactsOf(context, known.Policy, known.PolicyId);
        return policy is null ? null : new ClaimFacts(known.ClaimNumber, policy.PolicyNumber, policy.Product, policy.State, known.Status);
    }
}
