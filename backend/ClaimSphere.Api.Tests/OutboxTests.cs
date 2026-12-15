using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Services.Streaming;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClaimSphere.Api.Tests;

// Stage 10: events are written with the change they describe, carry no personal details, and aren't lost if sending fails.
public class OutboxTests
{
    private static readonly StreamingOptions Options = new() { BatchSize = 2, KeepSentDays = 7 };

    private static ApplicationDbContext Db(bool streaming = true)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString());
        if (streaming) builder.AddInterceptors(new OutboxInterceptor());
        var context = new ApplicationDbContext(builder.Options);
        context.Database.EnsureCreated();
        return context;
    }

    private static Customer Person() => new()
    {
        FirstName = "Jordan", LastName = "Rivera", Email = "jordan@example.test",
    };

    private static Policy NewPolicy(Customer customer) => new()
    {
        PolicyNumber = "PA9001", ProductLine = ProductLine.Auto, State = "NJ", Customer = customer, Status = PolicyStatus.Active,
        EffectiveDate = new DateOnly(2026, 1, 1), ExpirationDate = new DateOnly(2026, 12, 31),
    };

    private static async Task<Claim> SaveClaimAsync(ApplicationDbContext context)
    {
        var customer = Person();
        var policy = NewPolicy(customer);
        var term = new PolicyTerm { Policy = policy, TermNumber = 1, EffectiveDate = policy.EffectiveDate, ExpirationDate = policy.ExpirationDate };
        var department = new Department { Name = "Auto claims" };
        var claim = new Claim
        {
            ClaimNumber = "CL9001", Policy = policy, PolicyTerm = term, Customer = customer, Department = department,
            Status = ClaimStatus.New, IncidentDate = new DateOnly(2026, 11, 1), EstimatedLossAmount = 4200m,
            IncidentDescription = "Rear-ended by Jordan's neighbour", IncidentLocation = "12 Elm St",
        };
        context.Claims.Add(claim);
        await context.SaveChangesAsync();
        return claim;
    }

    private static List<JsonElement> Events(ApplicationDbContext context, string type) =>
        context.OutboxEvents.Where(e => e.EventType == type).AsEnumerable().Select(e => JsonDocument.Parse(e.Content).RootElement).ToList();

    [Fact]
    public async Task A_new_claim_writes_one_reported_event_in_the_same_save()
    {
        using var context = Db();
        await SaveClaimAsync(context);

        var reported = Assert.Single(Events(context, OutboxInterceptor.ClaimReported));
        Assert.Equal("CL9001", reported.GetProperty("claimNumber").GetString());
        Assert.Equal("Personal Auto", reported.GetProperty("product").GetString());
        Assert.Equal("Auto", reported.GetProperty("family").GetString());
        Assert.Equal("NJ", reported.GetProperty("state").GetString());
        Assert.Equal("New", reported.GetProperty("status").GetString());
        Assert.Equal(4200m, reported.GetProperty("amount").GetDecimal());
        Assert.Empty(Events(context, OutboxInterceptor.ClaimStatusChanged));
    }

    [Fact]
    public async Task A_status_change_writes_an_event_with_the_new_status()
    {
        using var context = Db();
        var claim = await SaveClaimAsync(context);

        claim.Status = ClaimStatus.UnderReview;
        await context.SaveChangesAsync();

        var changed = Assert.Single(Events(context, OutboxInterceptor.ClaimStatusChanged));
        Assert.Equal("Under review", changed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_save_with_nothing_to_tell_writes_no_event()
    {
        using var context = Db();
        var claim = await SaveClaimAsync(context);
        var before = context.OutboxEvents.Count();

        claim.IncidentDescription = "Corrected wording";
        await context.SaveChangesAsync();

        Assert.Equal(before, context.OutboxEvents.Count());
    }

    [Fact]
    public async Task Money_rows_write_reserve_payment_and_recovery_events()
    {
        using var context = Db();
        var claim = await SaveClaimAsync(context);

        await ClaimLedger.SetReserveToAsync(context, claim, 4200m, ClaimLedger.Today, null, "Cost reported");
        await ClaimLedger.AddPaymentAsync(context, claim, 1000m, ClaimLedger.Today, null, "First payment");
        context.ClaimTransactions.Add(new ClaimTransaction
        {
            Claim = claim, TransactionType = TransactionType.Recovery, ReserveBucket = ReserveBucket.Loss, Amount = 300m,
            EffectiveDate = ClaimLedger.Today, Reason = "From the other insurer",
        });
        await context.SaveChangesAsync();

        Assert.Equal(4200m, Assert.Single(Events(context, OutboxInterceptor.ReserveChanged)).GetProperty("amount").GetDecimal());
        var payment = Assert.Single(Events(context, OutboxInterceptor.PaymentMade));
        Assert.Equal(1000m, payment.GetProperty("amount").GetDecimal());
        Assert.Equal("Loss", payment.GetProperty("moneyType").GetString());
        Assert.Equal(300m, Assert.Single(Events(context, OutboxInterceptor.RecoveryMade)).GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task Rows_rebuilt_from_older_data_write_no_event()
    {
        using var context = Db();
        var claim = await SaveClaimAsync(context);

        context.ClaimTransactions.Add(new ClaimTransaction
        {
            Claim = claim, TransactionType = TransactionType.Payment, ReserveBucket = ReserveBucket.Loss, Amount = 50m,
            EffectiveDate = ClaimLedger.Today, Reason = "Rebuilt", IsReconstructed = true,
        });
        await context.SaveChangesAsync();

        Assert.Empty(Events(context, OutboxInterceptor.PaymentMade));
    }

    [Fact]
    public async Task Policies_write_issued_cancelled_and_renewed_events()
    {
        using var context = Db();
        var policy = NewPolicy(Person());
        context.Policies.Add(policy);
        await context.SaveChangesAsync();

        context.PolicyTerms.Add(new PolicyTerm
        {
            Policy = policy, TermNumber = 2, TermType = TermType.Renewal,
            EffectiveDate = new DateOnly(2027, 1, 1), ExpirationDate = new DateOnly(2027, 12, 31),
        });
        await context.SaveChangesAsync();
        policy.Status = PolicyStatus.Cancelled;
        await context.SaveChangesAsync();

        Assert.Equal("PA9001", Assert.Single(Events(context, OutboxInterceptor.PolicyIssued)).GetProperty("policyNumber").GetString());
        Assert.Single(Events(context, OutboxInterceptor.TermRenewed));
        Assert.Equal("Cancelled", Assert.Single(Events(context, OutboxInterceptor.PolicyCancelled)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task No_event_carries_a_personal_detail()
    {
        using var context = Db();
        var claim = await SaveClaimAsync(context);
        await ClaimLedger.AddPaymentAsync(context, claim, 1000m, ClaimLedger.Today, null, "Paid to Jordan Rivera");
        await context.SaveChangesAsync();

        var allowed = new[] { "eventType", "occurredAt", "claimNumber", "policyNumber", "product", "family", "state", "status", "amount", "moneyType" };
        foreach (var row in context.OutboxEvents.ToList())
        {
            foreach (var word in new[] { "Jordan", "Rivera", "example.test", "Elm St", "neighbour" }) Assert.DoesNotContain(word, row.Content);
            using var json = JsonDocument.Parse(row.Content);
            Assert.All(json.RootElement.EnumerateObject(), p => Assert.Contains(p.Name, allowed));
        }
    }

    [Fact]
    public async Task With_streaming_off_no_event_is_written()
    {
        using var context = Db(streaming: false);
        await SaveClaimAsync(context);
        Assert.Empty(context.OutboxEvents);
    }

    [Fact]
    public async Task A_failed_save_leaves_no_event()
    {
        var name = Guid.NewGuid().ToString();
        var failing = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name)
            .AddInterceptors(new OutboxInterceptor(), new FailOnSave()).Options;
        using (var context = new ApplicationDbContext(failing))
        {
            context.Policies.Add(NewPolicy(Person()));
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            // The event was prepared for this save: the check below shows it went down with the save.
            Assert.Single(context.ChangeTracker.Entries<OutboxEvent>());
        }

        using var check = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options);
        Assert.Empty(check.OutboxEvents);
        Assert.Empty(check.Policies);
    }

    [Fact]
    public async Task The_sender_sends_oldest_first_and_marks_them_sent()
    {
        using var context = Db();
        for (var i = 1; i <= 3; i++)
        {
            context.OutboxEvents.Add(new OutboxEvent { EventType = "x", Content = i.ToString(), CreatedAt = DateTime.UtcNow });
        }
        await context.SaveChangesAsync();
        var publisher = new FakePublisher();

        var first = await OutboxSender.SendBatchAsync(context, publisher, Options, NullLogger.Instance, default);
        var second = await OutboxSender.SendBatchAsync(context, publisher, Options, NullLogger.Instance, default);
        var third = await OutboxSender.SendBatchAsync(context, publisher, Options, NullLogger.Instance, default);

        Assert.Equal(new[] { 2, 1, 0 }, new[] { first, second, third });
        Assert.Equal(new[] { "1", "2", "3" }, publisher.Sent);
        Assert.All(context.OutboxEvents, e => Assert.NotNull(e.SentAt));
    }

    [Fact]
    public async Task If_sending_fails_the_events_stay_and_go_on_the_next_try()
    {
        using var context = Db();
        context.OutboxEvents.Add(new OutboxEvent { EventType = "x", Content = "1", CreatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        var publisher = new FakePublisher { FailNext = true };

        Assert.Equal(0, await OutboxSender.SendBatchAsync(context, publisher, Options, NullLogger.Instance, default));
        var waiting = Assert.Single(context.OutboxEvents);
        Assert.Null(waiting.SentAt);
        Assert.Equal(1, waiting.Attempts);

        Assert.Equal(1, await OutboxSender.SendBatchAsync(context, publisher, Options, NullLogger.Instance, default));
        Assert.NotNull(Assert.Single(context.OutboxEvents).SentAt);
        Assert.Equal(new[] { "1" }, publisher.Sent);
    }

    [Fact]
    public async Task Only_events_sent_over_a_week_ago_are_removed()
    {
        using var context = Db();
        var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
        context.OutboxEvents.AddRange(
            new OutboxEvent { EventType = "old", Content = "1", CreatedAt = now.AddDays(-9), SentAt = now.AddDays(-8) },
            new OutboxEvent { EventType = "recent", Content = "2", CreatedAt = now.AddDays(-2), SentAt = now.AddDays(-1) },
            new OutboxEvent { EventType = "unsent", Content = "3", CreatedAt = now.AddDays(-30) });
        await context.SaveChangesAsync();

        Assert.Equal(1, await OutboxSender.RemoveOldAsync(context, Options, now, default));
        Assert.Equal(new[] { "recent", "unsent" }, context.OutboxEvents.OrderBy(e => e.Id).Select(e => e.EventType).ToArray());
    }

    private sealed class FakePublisher : IEventPublisher
    {
        public bool FailNext { get; set; }
        public List<string> Sent { get; } = new();

        public Task PublishAsync(IReadOnlyList<string> events, CancellationToken cancellationToken)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("Endpoint unavailable");
            }
            Sent.AddRange(events);
            return Task.CompletedTask;
        }
    }

    private sealed class FailOnSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The save failed");
    }
}
