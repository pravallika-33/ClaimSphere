using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Messages;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Customers hear what happened: a message in their ClaimSphere inbox and the same words by email.
public class CustomerMessageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private sealed class FakeDecoder : IVinDecoder
    {
        public Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default) =>
            Task.FromResult<DecodedVin?>(new DecodedVin(2023, "Toyota", "RAV4", null, null, VehicleClass.Standard));
    }

    private static List<OutgoingEmail> Drain(EmailQueue queue)
    {
        var list = new List<OutgoingEmail>();
        while (queue.Reader.TryRead(out var email)) list.Add(email);
        return list;
    }

    private static (CustomerNotifier Notifier, EmailQueue Queue) Notifier(Data.ApplicationDbContext context)
    {
        var queue = new EmailQueue();
        return (new CustomerNotifier(context, queue, Options.Create(new EmailOptions { AppBaseUrl = "http://app.test" })), queue);
    }

    private static ActivityLogger Logger(Data.ApplicationDbContext context) =>
        new(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    [Fact]
    public async Task An_issued_policy_is_emailed_to_the_holder_without_the_date_of_birth()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var (notifier, queue) = Notifier(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder(), notifier);
        var coverages = new List<IssueCoverageInput> { new(CoverageType.Collision, true, Deductible: 500m, Limit: 50000m) };
        var input = new IssuePolicyInput("Akanksh", "Reddy", new DateOnly(1998, 7, 12), Gender.Male, Today, Today.AddYears(1),
            coverages, new() { new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 34000m) }, "akanksh@test.com", State: "NJ");

        var (_, missing) = await service.IssueAsync(input with { Email = "" });
        Assert.StartsWith("Enter the holder's email", missing["email"]);

        var (policy, errors) = await service.IssueAsync(input);
        Assert.Empty(errors);
        var email = Assert.Single(Drain(queue));
        Assert.Equal("akanksh@test.com", email.To);
        Assert.Equal($"Your ClaimSphere policy {policy!.PolicyNumber} is ready", email.Subject);
        Assert.Contains(policy.PolicyNumber, email.Html);
        Assert.Contains("http://app.test/?signup=1", email.Html);
        Assert.Contains("Email: akanksh@test.com", email.Text);
        Assert.Contains("Create your ClaimSphere account with akanksh@test.com", email.Text);
        Assert.DoesNotContain("1998", email.Text);
        Assert.DoesNotContain("Jul 12", email.Text);
        // No account yet, so nothing in an inbox.
        Assert.Empty(context.CustomerMessages);
    }

    [Fact]
    public async Task Claim_updates_go_to_the_inbox_and_by_email_and_names_are_escaped()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { VehicleId = seed.VehicleA.Id },
            ClaimNumber = "CLM-9001", CustomerId = seed.CustomerA.Id, PolicyId = seed.PolicyA.Id,
            IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision", IncidentDate = new DateOnly(2026, 10, 9),
            PayableAmount = 1140m, DecisionReason = "Covered <b>collision</b>",
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        var (notifier, queue) = Notifier(context);

        await notifier.ApprovedAsync(claim.Id, automatically: false);
        await notifier.InformationRequestedAsync(claim.Id, "Please send the police report.", "0");

        var messages = context.CustomerMessages.Where(m => m.CustomerId == seed.CustomerA.Id).OrderBy(m => m.Id).ToList();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal((MessageKind.Claim, claim.Id, (DateTime?)null), (m.Kind, m.ClaimId, m.ReadAt)));
        var approved = CustomerNotifier.Read(messages[0].ContentJson)!;
        Assert.Equal($"{claim.ClaimNumber} approved: $1,140", approved.Subject);
        Assert.Equal($"/customer/claims/{claim.Id}", approved.ButtonPath);
        Assert.Contains("Police Report", CustomerNotifier.Read(messages[1].ContentJson)!.Highlight!.Text);

        var emails = Drain(queue);
        Assert.Equal(2, emails.Count);
        Assert.All(emails, e => Assert.Equal(seed.CustomerA.Email, e.To));
        Assert.Contains("Covered &lt;b&gt;collision&lt;/b&gt;", emails[0].Html);
    }

    [Fact]
    public async Task A_declined_car_tells_the_customer_why_and_a_car_being_checked_says_nothing_yet()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        seed.VehicleB.VIN = "1FMCU9J93NU000456";
        context.SaveChanges();
        var (notifier, queue) = Notifier(context);
        var service = new PolicyAccountService(context, Logger(context), new FakeDecoder(), notifier);

        var (request, _) = await service.RequestAddAsync(seed.CustomerA.Id, new AddVehicleInput(seed.PolicyA.Id, seed.VehicleB.VIN, "NJ-9", Today, 26000m));
        Assert.Equal(VehicleRequestStatus.NeedsReview, request!.Status);
        Assert.Empty(context.CustomerMessages);

        Assert.Null(await service.DecideAsync(request.Id, false, "This car is insured on another policy.", seed.Adjuster.Id));
        var message = Assert.Single(context.CustomerMessages);
        var content = CustomerNotifier.Read(message.ContentJson)!;
        Assert.Equal(MessageKind.Vehicle, message.Kind);
        Assert.Equal("Why: This car is insured on another policy.", content.Paragraphs!.Single());
        Assert.Single(Drain(queue));
    }

    [Fact]
    public async Task Nothing_is_emailed_when_email_is_off()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var queue = new EmailQueue();
        var notifier = new CustomerNotifier(context, queue, Options.Create(new EmailOptions { Enabled = false }));

        await notifier.WelcomeAsync(seed.CustomerA.Id);

        Assert.Single(context.CustomerMessages);
        Assert.Empty(Drain(queue));
    }

    [Fact]
    public async Task A_new_account_with_the_policys_email_finds_the_policy_notice_in_its_inbox()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var holder = new Customer { FirstName = "Akanksh", LastName = "Reddy", Email = "Akanksh@Test.com", AwaitingSignUp = true };
        var policy = new Policy { PolicyNumber = "POL-2001", Customer = holder, EffectiveDate = Today, ExpirationDate = Today.AddYears(1), IsActive = true };
        context.Policies.Add(policy);
        var account = new Customer { FirstName = "Akanksh", LastName = "Reddy", Email = "akanksh@test.com" };
        var stranger = new Customer { FirstName = "Eve", LastName = "Other", Email = "eve@test.com" };
        context.Customers.AddRange(account, stranger);
        context.SaveChanges();
        var (notifier, queue) = Notifier(context);

        await notifier.PoliciesWaitingForAsync(account.Id);
        await notifier.PoliciesWaitingForAsync(stranger.Id);

        var message = Assert.Single(context.CustomerMessages);
        Assert.Equal((account.Id, MessageKind.Policy), (message.CustomerId, message.Kind));
        var content = CustomerNotifier.Read(message.ContentJson)!;
        Assert.Equal("Your ClaimSphere policy POL-2001 is ready", content.Subject);
        Assert.Equal("/customer?addPolicy=POL-2001", content.ButtonPath);
        Assert.Empty(Drain(queue));   // already emailed when it was issued
    }

    [Fact]
    public async Task A_policy_issued_to_an_existing_accounts_email_also_lands_in_its_inbox()
    {
        using var context = TestDb.Create();
        TestSeed.Build(context);
        var account = new Customer { FirstName = "Akanksh", LastName = "Reddy", Email = "akanksh@test.com" };
        context.Customers.Add(account);
        context.SaveChanges();
        var (notifier, queue) = Notifier(context);
        var service = new PolicyIssueService(context, Logger(context), new TestNumberGenerator(), new FakeDecoder(), notifier);
        var coverages = new List<IssueCoverageInput> { new(CoverageType.Collision, true, Deductible: 500m, Limit: 50000m) };

        var (policy, _) = await service.IssueAsync(new IssuePolicyInput("Akanksh", "Reddy", new DateOnly(1998, 7, 12), Gender.Male,
            Today, Today.AddYears(1), coverages, new() { new IssueCarInput("2T3RWRFV3PW000321", "NJ-1", 34000m) }, "AKANKSH@test.com", State: "NJ"));

        Assert.Single(Drain(queue));   // the email, as before
        var message = Assert.Single(context.CustomerMessages);
        Assert.Equal((account.Id, MessageKind.Policy), (message.CustomerId, message.Kind));
        Assert.Equal($"/customer?addPolicy={policy!.PolicyNumber}", CustomerNotifier.Read(message.ContentJson)!.ButtonPath);
    }
}
