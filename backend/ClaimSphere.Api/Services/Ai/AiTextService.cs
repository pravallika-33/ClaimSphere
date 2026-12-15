using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ClaimSphere.Api.Services.Ai;

// One AI call: the model for the task, instructions, the text, optionally images (as data URLs,
// e.g. a photographed repair estimate), and a time limit.
public record AiRequest(
    ResolvedAiProvider Provider,
    string SystemPrompt,
    string UserText,
    TimeSpan Timeout,
    IReadOnlyList<string>? ImageDataUrls = null,
    object? JsonSchema = null,
    int MaxTokens = 4000);

// Sends one request to the chosen provider and returns the model's JSON text. Callers validate
// the JSON themselves: model output is untrusted input (AI design doc §10).
public interface IAiTextService
{
    Task<string> CompleteJsonAsync(AiRequest request, CancellationToken cancellationToken = default);
}

// Any provider failure (network, timeout, HTTP error, empty or unusable reply). The message is
// safe to show; provider details stay in the server log.
public class AiUnavailableException : Exception
{
    public AiUnavailableException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

// OpenAI-style chat completions over plain HttpClient, so Hugging Face, Groq, OpenRouter,
// Gemini's compatibility endpoint and local Ollama all work with configuration only.
public class OpenAiCompatibleTextService : IAiTextService
{
    private readonly HttpClient _http;
    private readonly ILogger<OpenAiCompatibleTextService> _logger;

    public OpenAiCompatibleTextService(HttpClient http, ILogger<OpenAiCompatibleTextService> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<string> CompleteJsonAsync(AiRequest request, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Timeout);

        // Strictest output mode first: an exact JSON schema (keeps the model to our fields and makes
        // it stop), then plain JSON mode, then none. A provider that rejects a mode gets the next one;
        // the prompt always asks for JSON and callers validate what comes back.
        var modes = request.JsonSchema is null
            ? new[] { OutputMode.JsonObject, OutputMode.None }
            : new[] { OutputMode.JsonSchema, OutputMode.JsonObject, OutputMode.None };
        HttpStatusCode status = default;
        var text = string.Empty;
        var waited = false;
        for (var i = 0; i < modes.Length; i++)
        {
            (status, text, var retryAfter) = await SendAsync(request, modes[i], timeout.Token);

            // A per-minute limit ("try again in 16s", e.g. Groq's free tier) is waited out once,
            // when the wait is short, instead of failing a customer's upload.
            if (status == HttpStatusCode.TooManyRequests && !waited && retryAfter is { } wait && wait <= MaxRateLimitWait)
            {
                waited = true;
                _logger.LogInformation("AI model {Model} is rate limited; retrying in {Seconds:0.0}s.", request.Provider.Model, wait.TotalSeconds);
                await Task.Delay(wait + TimeSpan.FromMilliseconds(250), timeout.Token);
                i--;
                continue;
            }

            if (status is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
            {
                break;
            }
            _logger.LogInformation("AI model {Model} refused output mode {Mode}; trying the next one.", request.Provider.Model, modes[i]);
        }

        if ((int)status is < 200 or > 299)
        {
            _logger.LogWarning("AI provider {Provider}/{Model} returned {Status}: {Body}", request.Provider.Name,
                request.Provider.Model, (int)status, text.Length > 500 ? text[..500] : text);
            throw new AiUnavailableException(status switch
            {
                HttpStatusCode.PaymentRequired => "The AI service's free limit was reached. Try again later or choose another AI.",
                HttpStatusCode.TooManyRequests when RetryAfter(null, text) is not null => "The AI service is busy. Try again in a minute.",
                HttpStatusCode.TooManyRequests => "The AI service's free limit was reached. Try again later or choose another AI.",
                _ => "The AI service returned an error.",
            });
        }

        try
        {
            using var json = JsonDocument.Parse(text);
            var content = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(content))
            {
                throw new AiUnavailableException("The AI service returned an empty answer.");
            }

            return StripCodeFence(content);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiUnavailableException("The AI service returned an answer ClaimSphere could not read.", ex);
        }
    }

    private enum OutputMode
    {
        JsonSchema,
        JsonObject,
        None
    }

    private static readonly TimeSpan MaxRateLimitWait = TimeSpan.FromSeconds(30);

    // From a Retry-After header, or the "Please try again in 16.35s" in the error body.
    private static TimeSpan? RetryAfter(HttpResponseMessage? response, string body)
    {
        if (response?.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta;
        }

        var match = System.Text.RegularExpressions.Regex.Match(body, @"try again in (?:(\d+)m)?(\d+(?:\.\d+)?)s", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var minutes = match.Groups[1].Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task<(HttpStatusCode Status, string Body, TimeSpan? RetryAfter)> SendAsync(AiRequest request, OutputMode mode, CancellationToken cancellationToken)
    {
        object userContent = request.ImageDataUrls is { Count: > 0 } images
            ? new object[] { new { type = "text", text = request.UserText } }
                .Concat(images.Select(url => (object)new { type = "image_url", image_url = new { url } }))
                .ToArray()
            : request.UserText;

        var body = new Dictionary<string, object>
        {
            ["model"] = request.Provider.Model,
            ["messages"] = new object[]
            {
                new { role = "system", content = request.SystemPrompt },
                new { role = "user", content = userContent },
            },
            ["temperature"] = 0.2,
            ["max_tokens"] = request.MaxTokens,
        };
        if (mode == OutputMode.JsonSchema)
        {
            body["response_format"] = new
            {
                type = "json_schema",
                json_schema = new { name = "claimsphere_output", strict = true, schema = request.JsonSchema },
            };
        }
        else if (mode == OutputMode.JsonObject)
        {
            body["response_format"] = new { type = "json_object" };
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, request.Provider.Options.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(request.Provider.Options.Token))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Provider.Options.Token);
        }

        try
        {
            using var response = await _http.SendAsync(message, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            return (response.StatusCode, responseBody,
                response.StatusCode == HttpStatusCode.TooManyRequests ? RetryAfter(response, responseBody) : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "AI provider {Provider}/{Model} could not be reached.", request.Provider.Name, request.Provider.Model);
            throw new AiUnavailableException(ex is HttpRequestException
                ? "The AI service could not be reached."
                : "The AI service took too long to answer.", ex);
        }
    }

    // Some models wrap JSON in ```json fences despite JSON mode.
    private static string StripCodeFence(string content)
    {
        var trimmed = content.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewline = trimmed.IndexOf('\n');
        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstNewline >= 0 && lastFence > firstNewline ? trimmed[(firstNewline + 1)..lastFence].Trim() : trimmed;
    }
}
