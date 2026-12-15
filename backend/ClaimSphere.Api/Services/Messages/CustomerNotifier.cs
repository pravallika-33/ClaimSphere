using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Messages;

// Tells customers what happened: a message in their ClaimSphere inbox and the same words by
// email. Only what the customer already sees on their claim or policy (never internal notes,
// risk or review details). Called after the change is saved; a failure here is logged and never
// undoes or blocks the change itself.
public class CustomerNotifier
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly EmailQueue _queue;
    private readonly EmailOptions _options;
    private readonly ILogger<CustomerNotifier>? _logger;

    public CustomerNotifier(ApplicationDbContext context, EmailQueue queue, IOptions<EmailOptions> options, ILogger<CustomerNotifier>? logger = null)
    {
        _context = context;
        _queue = queue;
        _options = options.Value;
        _logger = logger;
    }

    private static string Day(DateOnly d) => d.ToString("MMM d, yyyy", Us);
    private static string Money(decimal m) => m.ToString("C0", Us);

    public static MessageContent? Read(string json)
    {
        try { return JsonSerializer.Deserialize<MessageContent>(json, Json); }
        catch (JsonException) { return null; }
    }

    // Account and policy ------------------------------------------------------------------------

    // By email to the holder. If someone already has an account with that email, the notice also
    // goes into their inbox with "Add this policy" (they still confirm with their date of birth).
    public async Task PolicyIssuedAsync(int policyId)
    {
        await SafelyAsync("policy issued", async () =>
        {
            var policy = await PolicyAsync(policyId);
            // Stage 6: issued to a customer with a login, it's already on their account.
            if (!policy.Customer.AwaitingSignUp)
            {
                var added = PolicyAdded(policy);
                Email(policy.Customer.Email, added);
                _context.CustomerMessages.Add(new CustomerMessage
                {
                    CustomerId = policy.CustomerId, Kind = MessageKind.Policy, ContentJson = JsonSerializer.Serialize(added, Json),
                });
                await _context.SaveChangesAsync();
                return;
            }
            Email(policy.Customer.Email, PolicyReady(policy, inInbox: false));

            var email = policy.Customer.Email.Trim().ToLower();
            if (email.Length == 0) return;
            var accounts = await _context.Customers.AsNoTracking()
                .Where(c => !c.AwaitingSignUp && c.Id != policy.CustomerId && c.Email.ToLower() == email)
                .Select(c => c.Id).ToListAsync();
            foreach (var id in accounts)
            {
                _context.CustomerMessages.Add(new CustomerMessage
                {
                    CustomerId = id, Kind = MessageKind.Policy,
                    ContentJson = JsonSerializer.Serialize(PolicyReady(policy, inInbox: true), Json),
                });
            }
            if (accounts.Count > 0) await _context.SaveChangesAsync();
        });
    }

    // A new account whose email is the one the admin put on a policy waiting for its holder: the
    // policy notice goes into their inbox too, with a button that opens Add a policy. They still
    // confirm with their date of birth, so nobody gets someone else's policy by email alone.
    public async Task PoliciesWaitingForAsync(int customerId)
    {
        await SafelyAsync("policies waiting", async () =>
        {
            var account = await _context.Customers.AsNoTracking().FirstAsync(c => c.Id == customerId);
            var email = account.Email.Trim().ToLower();
            if (email.Length == 0) return;
            var ids = await _context.Policies.AsNoTracking()
                .Where(p => p.CustomerId != customerId && p.Customer.AwaitingSignUp && p.Customer.Email.ToLower() == email)
                .Select(p => p.Id).ToListAsync();
            foreach (var id in ids)
            {
                _context.CustomerMessages.Add(new CustomerMessage
                {
                    CustomerId = customerId, Kind = MessageKind.Policy,
                    ContentJson = JsonSerializer.Serialize(PolicyReady(await PolicyAsync(id), inInbox: true), Json),
                });
            }
            if (ids.Count > 0) await _context.SaveChangesAsync();
        });
    }

    private Task<Policy> PolicyAsync(int policyId) =>
        _context.Policies.AsNoTracking().Include(p => p.Customer).Include(p => p.Coverages).Include(p => p.InsuredProperty)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle).FirstAsync(p => p.Id == policyId);

    // Stage 6: a policy issued straight onto an existing account.
    private static MessageContent PolicyAdded(Policy policy)
    {
        var ready = PolicyReady(policy, inInbox: true);
        return ready with
        {
            Subject = $"Policy {policy.PolicyNumber} is on your ClaimSphere account",
            Preview = "It's ready to use: you can see it and report claims online.",
            Paragraphs = new() { $"Your insurer has issued a new {(policy.InsuredProperty is null ? "car" : "home")} insurance policy for you, and it's already on your ClaimSphere account. There's nothing to add." },
            Bullets = null,
            ButtonLabel = "See your policy",
            ButtonPath = $"/customer/policies/{policy.Id}",
            Note = null,
        };
    }

    private static MessageContent PolicyReady(Policy policy, bool inInbox)
    {
        var holder = policy.Customer;
        var coverages = policy.Coverages.Where(c => c.IsIncluded).OrderBy(c => c.CoverageType).Select(c =>
            c.Deductible is { } d ? $"{CoverageComponents.Label(c.CoverageType)} ({Money(d)} deductible)" : CoverageComponents.Label(c.CoverageType));
        var cars = policy.PolicyVehicles.Select(pv => $"{pv.Vehicle.DisplayName} · {pv.Vehicle.LicensePlate}");
        return new MessageContent(
            $"Your ClaimSphere policy {policy.PolicyNumber} is ready",
            inInbox ? "Add it with this number and your date of birth." : "Create your account and add it with this number.",
            $"Your policy is ready, {holder.FirstName}",
            Paragraphs: new() { $"Your insurer has issued your {(policy.InsuredProperty is null ? "car" : "home")} insurance policy. Keep this number. You'll need it to see your policy and report claims online." },
            BigNumber: policy.PolicyNumber,
            Facts: new()
            {
                new("Policyholder", $"{holder.FirstName} {holder.LastName}"),
                new("Email", holder.Email),
                new("Period", $"{Day(policy.EffectiveDate)} – {Day(policy.ExpirationDate)}"),
                new("Coverages", string.Join(", ", coverages)),
                policy.InsuredProperty is { } home
                    ? new("Home", home.DisplayAddress)
                    : new(policy.PolicyVehicles.Count == 1 ? "Car" : "Cars", string.Join("; ", cars)),
            },
            Bullets: inInbox ? null : new()
            {
                $"Create your ClaimSphere account with {holder.Email} (or sign in if you have one), so this policy also shows in your Messages.",
                $"Choose Add a policy and enter {policy.PolicyNumber} with your date of birth.",
            },
            ButtonLabel: inInbox ? "Add this policy" : "Create your ClaimSphere account",
            ButtonPath: inInbox ? $"/customer?addPolicy={policy.PolicyNumber}" : "/?signup=1",
            Note: inInbox
                ? "You'll confirm with your date of birth. We never put it in messages."
                : "For your security we never put your date of birth in emails. If you didn't expect this policy, contact your insurer.");
    }

    public async Task WelcomeAsync(int customerId)
    {
        await SafelyAsync("welcome", async () =>
        {
            var customer = await _context.Customers.AsNoTracking().FirstAsync(c => c.Id == customerId);
            await DeliverAsync(customer, MessageKind.Account, null, new MessageContent(
                "Welcome to ClaimSphere",
                "Your account is ready. Next: add your policy.",
                $"Welcome to ClaimSphere, {customer.FirstName}",
                Paragraphs: new() { $"Your account is ready. You signed up with {customer.Email}." },
                Highlight: new("good", "Next step: add your policy. Use the policy number from your policy documents or email, with your date of birth. Then you can report a claim any time."),
                ButtonLabel: "Go to my dashboard",
                ButtonPath: "/customer",
                Note: "If you didn't create this account, contact your insurer."));
        });
    }

    // Email only: the person can't sign in.
    public void PasswordReset(string email, string resetPath)
    {
        try
        {
            Email(email, new MessageContent(
                "Reset your ClaimSphere password",
                "Use this link to choose a new password.",
                "Reset your password",
                Paragraphs: new() { $"Someone asked to reset the password for {email}. If that was you, choose a new one:" },
                ButtonLabel: "Choose a new password",
                ButtonPath: resetPath,
                Note: "The link works once. If you didn't ask, ignore this email; your password stays the same."));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Password reset email not queued");
        }
    }

    // Cars --------------------------------------------------------------------------------------

    public async Task VehicleRequestAsync(int requestId)
    {
        await SafelyAsync("vehicle request", async () =>
        {
            var r = await _context.VehicleRequests.AsNoTracking().Include(x => x.Customer).Include(x => x.Policy).FirstAsync(x => x.Id == requestId);
            var car = $"{r.Year} {r.Make} {r.Model}";
            MessageContent? content = (r.Kind, r.Status) switch
            {
                (VehicleRequestKind.Add, VehicleRequestStatus.Applied or VehicleRequestStatus.Approved) => new(
                    $"Your {car} is on {r.Policy.PolicyNumber}",
                    $"Covered from {Day(r.StartDate!.Value)}.",
                    "Your car was added",
                    Highlight: new("good", $"✓ {car} ({r.LicensePlate}) is on policy {r.Policy.PolicyNumber}, covered from {Day(r.StartDate!.Value)}."),
                    Paragraphs: r.Status == VehicleRequestStatus.Approved && !string.IsNullOrWhiteSpace(r.DecisionReason)
                        ? new() { $"A senior adjuster approved it: {r.DecisionReason}" }
                        : new() { "It has the same coverages as the rest of your policy. You can report a claim for it from its cover start date." },
                    ButtonLabel: "See my policies", ButtonPath: "/customer"),
                (VehicleRequestKind.Add, VehicleRequestStatus.Declined) => new(
                    $"We couldn't add the {car}",
                    "A senior adjuster reviewed your request.",
                    "Your car wasn't added",
                    Highlight: new("bad", $"✕ {car} wasn't added to {r.Policy.PolicyNumber}."),
                    Paragraphs: new() { $"Why: {r.DecisionReason}" },
                    Note: "A senior adjuster reviewed it because one of our checks didn't pass. You can send a new request any time from My policies.",
                    ButtonLabel: "See my policies", ButtonPath: "/customer"),
                (VehicleRequestKind.Remove, VehicleRequestStatus.Applied or VehicleRequestStatus.Approved) => new(
                    $"Your {car} will come off {r.Policy.PolicyNumber}",
                    $"Covered until the end of {Day(r.EndDate!.Value)}.",
                    "Your car will be removed",
                    Paragraphs: new() { $"{car} stays covered on {r.Policy.PolicyNumber} until the end of {Day(r.EndDate!.Value)}. After that, claims for it aren't covered." },
                    ButtonLabel: "See my policies", ButtonPath: "/customer"),
                (VehicleRequestKind.Remove, VehicleRequestStatus.Declined) => new(
                    $"Your {car} stays on {r.Policy.PolicyNumber}",
                    "A senior adjuster reviewed your request.",
                    "Your car wasn't removed",
                    Highlight: new("warn", $"{car} stays on {r.Policy.PolicyNumber}."),
                    Paragraphs: new() { $"Why: {r.DecisionReason}" },
                    ButtonLabel: "See my policies", ButtonPath: "/customer"),
                _ => null,   // still being checked: nothing to say yet
            };
            if (content is not null) await DeliverAsync(r.Customer, MessageKind.Vehicle, null, content);
        });
    }

    // Claims ------------------------------------------------------------------------------------

    public async Task InformationRequestedAsync(int claimId, string message, string? requestedDocumentTypes)
    {
        await SafelyAsync("information requested", async () =>
        {
            var claim = await ClaimAsync(claimId);
            var docs = RequestedDocumentTypesHelper.Parse(requestedDocumentTypes).Select(DocumentLabel).ToList();
            await DeliverAsync(claim.Customer, MessageKind.Claim, claim.Id, new MessageContent(
                docs.Count > 0 ? $"{claim.ClaimNumber}: your adjuster needs {(docs.Count == 1 ? "a document" : "documents")}" : $"{claim.ClaimNumber}: your adjuster has a question",
                docs.Count > 0 ? $"Please upload: {string.Join(", ", docs)}." : message,
                "Your adjuster needs something from you",
                Paragraphs: new() { $"To keep claim {claim.ClaimNumber} ({claim.IncidentTypeLabel}, {Day(claim.IncidentDate)}) moving, please send:" },
                Highlight: new("warn", docs.Count > 0 ? $"{string.Join(", ", docs)}. “{message}”" : $"“{message}”"),
                ButtonLabel: "Open my claim", ButtonPath: $"/customer/claims/{claim.Id}",
                Note: "Your claim waits until it arrives."));
        });
    }

    public async Task ApprovedAsync(int claimId, bool automatically)
    {
        await SafelyAsync("approved", async () =>
        {
            var claim = await ClaimAsync(claimId);
            var amount = claim.PayableAmount ?? 0m;
            var paragraphs = new List<string>();
            if (automatically) paragraphs.Add("Your documents matched and every check passed, so we approved it straight away. Next, your adjuster arranges the payment.");
            else if (!string.IsNullOrWhiteSpace(claim.DecisionReason)) paragraphs.Add(claim.DecisionReason!);
            // Home claims (LOB Phase 4c): the wear held back is paid once the repair is done.
            if (claim.HeldBackAmount is > 0m and var heldBack)
                paragraphs.Add($"Up to {Money(heldBack)} more is paid after the repair, once you send the final repair invoice from your claim page.");
            await DeliverAsync(claim.Customer, MessageKind.Claim, claim.Id, new MessageContent(
                $"{claim.ClaimNumber} approved: {Money(amount)}",
                automatically ? "Approved automatically. Payment is being arranged." : "Your adjuster approved your claim.",
                "Your claim is approved",
                Highlight: new("good", $"✓ Claim {claim.ClaimNumber} is approved for {Money(amount)}."),
                Paragraphs: paragraphs,
                ButtonLabel: "See my claim", ButtonPath: $"/customer/claims/{claim.Id}"));
        });
    }

    public async Task DeniedAsync(int claimId)
    {
        await SafelyAsync("denied", async () =>
        {
            var claim = await ClaimAsync(claimId);
            await DeliverAsync(claim.Customer, MessageKind.Claim, claim.Id, new MessageContent(
                $"{claim.ClaimNumber}: decision on your claim",
                "Your claim was not approved. Here is why.",
                "Decision on your claim",
                Highlight: new("bad", $"Claim {claim.ClaimNumber} ({claim.IncidentTypeLabel}, {Day(claim.IncidentDate)}) was not approved."),
                Paragraphs: string.IsNullOrWhiteSpace(claim.DecisionReason) ? null : new() { $"Why: {claim.DecisionReason}" },
                Note: "If you think something was missed, contact your insurer. Your claim page has the full details.",
                ButtonLabel: "See my claim", ButtonPath: $"/customer/claims/{claim.Id}"));
        });
    }

    public async Task ClosedAsync(int claimId)
    {
        await SafelyAsync("closed", async () =>
        {
            var claim = await ClaimAsync(claimId);
            var paid = await _context.ClaimSettlements.AsNoTracking().Where(s => s.ClaimId == claimId)
                .Select(s => s.SettlementAmount).FirstOrDefaultAsync();
            await DeliverAsync(claim.Customer, MessageKind.Claim, claim.Id, new MessageContent(
                $"{claim.ClaimNumber} is closed",
                paid is > 0 ? $"{Money(paid.Value)} paid." : "Your claim is complete.",
                "Your claim is closed",
                Paragraphs: new() { paid is > 0 ? $"Claim {claim.ClaimNumber} is complete. We paid {Money(paid.Value)}." : $"Claim {claim.ClaimNumber} is complete." },
                ButtonLabel: "See my claim", ButtonPath: $"/customer/claims/{claim.Id}"));
        });
    }

    // Delivery ----------------------------------------------------------------------------------

    private Task<Claim> ClaimAsync(int claimId) =>
        _context.Claims.AsNoTracking().Include(c => c.Customer).FirstAsync(c => c.Id == claimId);

    private static string DocumentLabel(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.PoliceReport => "Police Report",
        ClaimDocumentType.DamagePhoto => "Damage Photos",
        ClaimDocumentType.RepairEstimate => "Repair Estimate",
        _ => "Other document",
    };

    // In the inbox (for someone who can sign in) and by email.
    private async Task DeliverAsync(Customer customer, MessageKind kind, int? claimId, MessageContent content)
    {
        if (!customer.AwaitingSignUp)
        {
            _context.CustomerMessages.Add(new CustomerMessage
            {
                CustomerId = customer.Id, Kind = kind, ClaimId = claimId, ContentJson = JsonSerializer.Serialize(content, Json),
            });
            await _context.SaveChangesAsync();
        }
        Email(customer.Email, content);
    }

    private void Email(string? to, MessageContent content)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(to) || !to.Contains('@')) return;
        var (html, text) = EmailTemplate.Render(content, _options.AppBaseUrl);
        _queue.Enqueue(new OutgoingEmail(to.Trim(), content.Subject, html, text));
    }

    private async Task SafelyAsync(string what, Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Customer message ({What}) not sent", what);
        }
    }
}
