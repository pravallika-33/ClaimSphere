using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services.Ai;

// AI claim summary for the Overview tab: one plain-language paragraph built only from facts
// ClaimSphere already holds. The AI summarizes; it never recommends a decision. Summaries are
// saved and reused until the claim facts change (input hash), so the AI is not called on every visit.
public class ClaimSummaryService
{
    public const string PromptVersion = "claim-summary-v2";
    private const int MinLength = 20;
    private const int MaxLength = 1200;

    private const string SystemPrompt =
        "You summarize auto-insurance claims for the adjuster assigned to them. " +
        "Use only the facts provided; never invent amounts, dates, people or events. " +
        "Write one readable paragraph of 3 to 5 sentences (at most about 90 words) in plain English covering: what happened, " +
        "what is covered or not included, the state of the documents and information requests, and where the claim is in the " +
        "workflow with the next step. No bullet points, headings or lists. " +
        "Never recommend approving, denying or paying the claim, and never give an opinion on fraud. " +
        "Respond with JSON only, in this exact shape: {\"summary\": \"...\"}";

    // The exact answer shape, for providers that support JSON schema.
    private static readonly object SummarySchema = new
    {
        type = "object",
        additionalProperties = false,
        required = new[] { "summary" },
        properties = new Dictionary<string, object> { ["summary"] = new { type = "string" } },
    };

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly AiProviderRegistry _providers;
    private readonly IAiTextService _ai;

    public ClaimSummaryService(ApplicationDbContext context, AiProviderRegistry providers, IAiTextService ai)
    {
        _context = context;
        _providers = providers;
        _ai = ai;
    }

    public async Task<ClaimSummaryDto> GetAsync(Claim claim)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claim.Id, CarOnlyFeatures.AiSummary);
        var hash = Hash(await BuildInputAsync(claim));
        var latest = await _context.ClaimAiSummaries.AsNoTracking()
            .Where(s => s.ClaimId == claim.Id)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync();
        return ToDto(latest, hash);
    }

    public async Task<ClaimSummaryResult> GenerateAsync(Claim claim, string? providerName, int? employeeId,
        CancellationToken cancellationToken = default)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claim.Id, CarOnlyFeatures.AiSummary, cancellationToken);
        var provider = _providers.Resolve(providerName, AiTasks.ClaimSummary);
        if (provider is null)
        {
            return ClaimSummaryResult.Fail(string.IsNullOrWhiteSpace(providerName)
                ? "No AI is set up on the server."
                : $"'{providerName}' is not an available AI.", badRequest: true);
        }

        var input = await BuildInputAsync(claim);
        string json;
        try
        {
            json = await _ai.CompleteJsonAsync(
                new AiRequest(provider, SystemPrompt, input, _providers.TimeoutFor(AiTasks.ClaimSummary), JsonSchema: SummarySchema),
                cancellationToken);
        }
        catch (AiUnavailableException ex)
        {
            return ClaimSummaryResult.Fail($"Summary unavailable. {ex.Message}");
        }

        var text = ParseSummary(json);
        if (text is null)
        {
            return ClaimSummaryResult.Fail("Summary unavailable. The AI's answer could not be used.");
        }

        var summary = new ClaimAiSummary
        {
            ClaimId = claim.Id,
            InputHash = Hash(input),
            SummaryText = text,
            Provider = provider.Name,
            Model = provider.Model,
            PromptVersion = PromptVersion,
            CreatedByEmployeeId = employeeId,
        };
        _context.ClaimAiSummaries.Add(summary);
        await _context.SaveChangesAsync(cancellationToken);

        return ClaimSummaryResult.Ok(ToDto(summary, summary.InputHash));
    }

    // Model output is untrusted. Accepts {"summary": "..."}; a model that still answers with a list
    // ({"points": [...]} or a bare array) is joined into one paragraph. Whitespace and bullet marks
    // are cleaned up and the length is limited.
    private static string? ParseSummary(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            IEnumerable<string> parts = root.ValueKind switch
            {
                JsonValueKind.Object when root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String => new[] { s.GetString()! },
                JsonValueKind.Object when root.TryGetProperty("points", out var p) && p.ValueKind == JsonValueKind.Array => Strings(p),
                JsonValueKind.Array => Strings(root),
                JsonValueKind.String => new[] { root.GetString()! },
                _ => Array.Empty<string>(),
            };

            var sentences = parts
                .SelectMany(part => part.Split('\n'))
                .Select(line => line.Trim().TrimStart('-', '•', '*').Trim())
                .Where(line => line.Length > 0)
                .Select(line => line.EndsWith('.') || line.EndsWith('!') || line.EndsWith('?') ? line : line + ".");
            var text = System.Text.RegularExpressions.Regex.Replace(string.Join(" ", sentences), @"\s+", " ").Trim();
            if (text.Length < MinLength)
            {
                return null;
            }

            return text.Length > MaxLength ? text[..MaxLength].TrimEnd() + "…" : text;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Strings(JsonElement array) =>
        array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!);

    // The facts sent to the AI, in a stable order so the hash only changes when the claim does.
    // Nothing internal is included (no storage paths, notes or audit details).
    private async Task<string> BuildInputAsync(Claim claim)
    {
        var full = await _context.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Policy).Include(c => c.Auto!.Vehicle)
            .FirstAsync(c => c.Id == claim.Id);
        var policyCoverages = await _context.PolicyCoverages.AsNoTracking()
            .Where(pc => pc.PolicyId == full.PolicyId).ToListAsync();
        var components = CoverageComponents.Derive(full.IncidentType, IncidentFacts.From(full), policyCoverages);
        var documents = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.ClaimId == full.Id).OrderBy(d => d.Id)
            .Select(d => new { d.DocumentType, d.FileName, d.ReviewStatus }).ToListAsync();
        var openRequests = await _context.InformationRequests.AsNoTracking()
            .Where(r => r.ClaimId == full.Id && r.Status == InformationRequestStatus.Open)
            .OrderBy(r => r.Id).Select(r => r.Message).ToListAsync();
        var evaluations = await _context.ClaimEvaluations.AsNoTracking()
            .Include(e => e.LineItems).Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .Where(e => e.ClaimId == full.Id).ToListAsync();
        var current = evaluations.GroupBy(e => e.ClaimCoverageId).Select(g => g.OrderByDescending(e => e.Version).First())
            .OrderBy(e => e.ClaimCoverage.PolicyCoverage.CoverageType).ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Claim {full.ClaimNumber}. Status: {Words(full.Status.ToString())}.");
        sb.AppendLine($"Customer: {full.Customer.FirstName} {full.Customer.LastName}. Policy: {full.Policy.PolicyNumber}.");
        sb.AppendLine($"Vehicle: {full.Auto!.Vehicle.DisplayName} ({full.Auto!.Vehicle.VehicleClass} class).");
        sb.AppendLine($"Incident: {full.IncidentTypeLabel} on {full.IncidentDate:yyyy-MM-dd} at {full.IncidentTime:HH\\:mm}, {full.IncidentLocation}.");
        sb.AppendLine($"Customer's description: {full.IncidentDescription}");
        sb.AppendLine($"Reported loss: {(full.EstimatedLossAmount is { } loss ? Money(loss) : "not known yet (repair estimate to follow)")}. Police report: {Words(full.PoliceReportStatus.ToString())}.");

        sb.AppendLine("Reported facts and coverage:");
        foreach (var component in components)
        {
            var coverage = component.CoverageType is null ? "adjuster to decide" : Words(component.CoverageType.ToString()!);
            var terms = policyCoverages.FirstOrDefault(pc => pc.Id == component.PolicyCoverageId);
            var detail = component.IsIncluded && terms is not null
                ? $"included{(terms.Deductible is null ? "" : $", deductible {Money(terms.Deductible.Value)}")}{(terms.Limit is null ? "" : $", limit {Money(terms.Limit.Value)}")}"
                : "not included on the policy";
            sb.AppendLine($"- {Words(component.Fact.ToString())} -> {coverage}: {detail}.");
        }

        sb.AppendLine(documents.Count == 0 ? "Documents: none received." : $"Documents ({documents.Count}):");
        foreach (var d in documents)
        {
            sb.AppendLine($"- {Words(d.DocumentType.ToString())} \"{d.FileName}\": {Words(d.ReviewStatus.ToString()).ToLowerInvariant()}.");
        }

        sb.AppendLine(openRequests.Count == 0
            ? "Information requests: none open."
            : $"Information requests open ({openRequests.Count}): {string.Join(" | ", openRequests)}");
        sb.AppendLine(full.VerificationCompletedAt is null ? "Verification: not completed." : "Verification: completed.");

        if (current.Count == 0)
        {
            sb.AppendLine("Evaluation: not started.");
        }
        foreach (var e in current)
        {
            var needsReview = e.LineItems.Count(l => l.Status == EvaluationLineStatus.NeedsReview);
            sb.AppendLine($"Evaluation ({Words(e.ClaimCoverage.PolicyCoverage.CoverageType.ToString())}): version {e.Version}, {Words(e.Status.ToString()).ToLowerInvariant()}, " +
                $"{e.LineItems.Count} repair lines ({needsReview} needing review), estimate total {Money(e.EstimateTotal)}, " +
                $"supported {Money(e.SupportedLossAmount)}, calculated payable {Money(e.PayableAmount ?? 0m)}.");
        }

        sb.AppendLine(full.Status switch
        {
            ClaimStatus.Approved or ClaimStatus.SettlementInProgress or ClaimStatus.Closed =>
                $"Decision: approved ({full.DecisionType?.ToString() ?? "approval"}), payable {Money(full.PayableAmount ?? 0m)}.",
            ClaimStatus.Denied => "Decision: denied.",
            _ => "Decision: not made yet.",
        });
        return sb.ToString();
    }

    private static ClaimSummaryDto ToDto(ClaimAiSummary? summary, string currentHash)
    {
        if (summary is null)
        {
            return new ClaimSummaryDto(AiSummaryState.None, null, null, null, null);
        }

        var state = summary.InputHash == currentHash ? AiSummaryState.Current : AiSummaryState.OutOfDate;
        // Stored as UTC; SQL Server returns it without a kind, so mark it for correct browser display.
        return new ClaimSummaryDto(state, summary.SummaryText, summary.Provider, summary.Model,
            DateTime.SpecifyKind(summary.CreatedAt, DateTimeKind.Utc));
    }

    private static string Hash(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PromptVersion + "\n" + input)));

    private static string Money(decimal amount) => amount.ToString("C0", Us);

    // "UnderReview" -> "Under Review".
    private static string Words(string pascal) =>
        string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(pascal[i - 1]) ? " " + c : c.ToString()));
}

public enum AiSummaryState
{
    None,
    Current,
    OutOfDate
}

public record ClaimSummaryDto(AiSummaryState State, string? Text, string? Provider, string? Model, DateTime? GeneratedAt);

public class ClaimSummaryResult
{
    public bool Success { get; private init; }
    public bool IsBadRequest { get; private init; }
    public string? ErrorMessage { get; private init; }
    public ClaimSummaryDto? Summary { get; private init; }

    public static ClaimSummaryResult Ok(ClaimSummaryDto summary) => new() { Success = true, Summary = summary };
    public static ClaimSummaryResult Fail(string message, bool badRequest = false) =>
        new() { Success = false, IsBadRequest = badRequest, ErrorMessage = message };
}
