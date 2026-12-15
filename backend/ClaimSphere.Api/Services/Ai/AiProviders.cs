using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Ai;

// The AI tasks ClaimSphere runs. Each provider can use a different model per task, because a
// short text summary and reading a repair estimate need different kinds of model.
public static class AiTasks
{
    public const string ClaimSummary = "ClaimSummary";
    public const string EstimateAnalysis = "EstimateAnalysis";

    // Reading a customer's uploads (estimate, police report) before the claim exists.
    public const string DocumentReading = "DocumentReading";

    public static readonly IReadOnlyList<string> All = new[] { ClaimSummary, EstimateAnalysis, DocumentReading };

    public static bool IsKnown(string task) => All.Contains(task, StringComparer.OrdinalIgnoreCase);
}

// AI settings (appsettings "Ai" section). Providers are an allow-list: the adjuster picks one by
// name, and only providers configured here can be used. Tokens come from user-secrets or
// environment variables (Ai:Providers:<Name>:Token) and never leave the server.
public class AiOptions
{
    public const string SectionName = "Ai";

    public string DefaultProvider { get; set; } = "HuggingFace";

    // Per-task time limit for one AI call; reading a document with a vision model is slower.
    public Dictionary<string, int> TaskTimeoutSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [AiTasks.ClaimSummary] = 60,
        [AiTasks.EstimateAnalysis] = 90,
        [AiTasks.DocumentReading] = 90,
    };

    public Dictionary<string, AiProviderOptions> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Cost control: how many times one document may be sent to the AI (re-runs included).
    public int MaxAnalysesPerDocument { get; set; } = 10;

    // Cost control for customer-triggered reading: AI reads per customer per day (UTC), counted
    // in AiUsageRecords so deleting and re-uploading a document does not reset it.
    public int MaxDocumentReadsPerCustomerPerDay { get; set; } = 20;

    // Read documents whose layout ClaimSphere knows with plain rules first (LayoutReading), and
    // ask the AI only for the rest. Turn off to test the AI on every document.
    public bool UseLayoutRules { get; set; } = true;

    public TimeSpan TimeoutFor(string task) =>
        TimeSpan.FromSeconds(TaskTimeoutSeconds.TryGetValue(task, out var seconds) && seconds > 0 ? seconds : 60);
}

// Any service that speaks the OpenAI-style chat-completions API (Hugging Face, Groq,
// OpenRouter, Gemini's compatibility endpoint, local Ollama) is configured the same way.
public class AiProviderOptions
{
    public string DisplayName { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;

    // The model for each task (see AiTasks). "Model" is the fallback for tasks not listed.
    public Dictionary<string, string> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Model { get; set; } = string.Empty;

    public bool RequiresToken { get; set; } = true;

    // Lets a provider stay configured but hidden (e.g. local Ollama before it is installed).
    public bool Enabled { get; set; } = true;
    public string? Token { get; set; }

    public string? ModelFor(string task) =>
        Models.TryGetValue(task, out var model) && !string.IsNullOrWhiteSpace(model)
            ? model
            : string.IsNullOrWhiteSpace(Model) ? null : Model;
}

// What the browser may know about a provider: never the URL or the token.
public record AiProviderInfo(string Name, string DisplayName, string Model, bool IsDefault);

// A provider resolved for one task, with the model it will use for that task.
public record ResolvedAiProvider(string Name, AiProviderOptions Options, string Model);

public class AiProviderRegistry
{
    private readonly AiOptions _options;

    public AiProviderRegistry(IOptions<AiOptions> options)
    {
        _options = options.Value;
    }

    public TimeSpan TimeoutFor(string task) => _options.TimeoutFor(task);

    // Providers that can run this task: enabled, with a model for it, and a token when needed.
    public IReadOnlyList<AiProviderInfo> Available(string task)
    {
        var defaultName = Resolve(null, task)?.Name;
        return _options.Providers
            .Where(p => IsUsable(p.Value, task))
            .Select(p => new AiProviderInfo(p.Key, Display(p), p.Value.ModelFor(task)!,
                string.Equals(p.Key, defaultName, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.IsDefault)
            .ThenBy(p => p.DisplayName)
            .ToList();
    }

    // Resolves the adjuster's choice for a task. With no choice, the default is used, or the first
    // usable provider when the default isn't set up (e.g. no token yet). An explicit choice that
    // isn't on the allow-list is refused rather than silently replaced.
    public ResolvedAiProvider? Resolve(string? requestedName, string task)
    {
        if (!string.IsNullOrWhiteSpace(requestedName))
        {
            return Find(requestedName.Trim(), task);
        }

        if (Find(_options.DefaultProvider, task) is { } preferred)
        {
            return preferred;
        }

        var fallback = _options.Providers
            .Where(p => IsUsable(p.Value, task))
            .OrderBy(p => Display(p), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return fallback.Value is null ? null : new ResolvedAiProvider(fallback.Key, fallback.Value, fallback.Value.ModelFor(task)!);
    }

    private ResolvedAiProvider? Find(string name, string task)
    {
        var match = _options.Providers.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase));
        return match.Value is not null && IsUsable(match.Value, task)
            ? new ResolvedAiProvider(match.Key, match.Value, match.Value.ModelFor(task)!)
            : null;
    }

    private static bool IsUsable(AiProviderOptions provider, string task) =>
        provider.Enabled
        && !string.IsNullOrWhiteSpace(provider.BaseUrl)
        && provider.ModelFor(task) is not null
        && (!provider.RequiresToken || !string.IsNullOrWhiteSpace(provider.Token));

    private static string Display(KeyValuePair<string, AiProviderOptions> provider) =>
        string.IsNullOrWhiteSpace(provider.Value.DisplayName) ? provider.Key : provider.Value.DisplayName;
}
