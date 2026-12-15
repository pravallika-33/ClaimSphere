using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Ai;

// Which program reads repair estimates (stage 14): the C# reader in this API, or the Python Document Reader
// (services/document-reader). Either way ClaimSphere checks the answer (EstimateExtractionParser), saves it and makes
// every decision; the reader only reads. If Python is down or not set up, the C# reader takes over.
public class DocumentReaderOptions
{
    public const string SectionName = "DocumentReader";

    // "CSharp" (default) or "Python".
    public string Engine { get; set; } = "CSharp";
    public string BaseUrl { get; set; } = "http://localhost:5050";

    // Sent as X-Reader-Key; from user-secrets or an environment variable only. At least 32 characters.
    public string? SharedKey { get; set; }

    // Reading a layout takes well under a second; this is only an upper bound.
    public int LayoutTimeoutSeconds { get; set; } = 15;

    public bool UsesPython =>
        string.Equals(Engine, "Python", StringComparison.OrdinalIgnoreCase)
        && Uri.TryCreate(BaseUrl, UriKind.Absolute, out _)
        && SharedKey is { Length: >= 32 };
}

// The AI's answer as text, not yet checked; or PdfHasNoText when there was nothing to send (a scanned PDF).
public record EstimateAiAnswer(string? Json, bool PdfHasNoText)
{
    public static readonly EstimateAiAnswer NoText = new(null, true);
}

public interface IEstimateReader
{
    // A known layout read with plain rules (no AI), checked; null when the layout isn't known or it's a photo.
    Task<RepairEstimateExtraction?> ReadLayoutAsync(string fileName, byte[] bytes, CancellationToken cancellationToken = default);

    // Asks the AI with ClaimSphere's prompt. Throws AiUnavailableException with a message that is safe to show.
    Task<EstimateAiAnswer> AskAiAsync(string fileName, byte[] bytes, ResolvedAiProvider provider, TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

// The reader used since the start: PdfPig for the text, LayoutReading for known layouts, IAiTextService for the AI.
public class CSharpEstimateReader : IEstimateReader
{
    private readonly IAiTextService _ai;

    public CSharpEstimateReader(IAiTextService ai)
    {
        _ai = ai;
    }

    public Task<RepairEstimateExtraction?> ReadLayoutAsync(string fileName, byte[] bytes, CancellationToken cancellationToken = default) =>
        Task.FromResult(EstimateContent.IsImage(fileName) || EstimateContent.ExtractPdfText(bytes) is not { } text
            ? null
            : LayoutReading.ReadEstimate(text));

    public async Task<EstimateAiAnswer> AskAiAsync(string fileName, byte[] bytes, ResolvedAiProvider provider, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        AiRequest request;
        if (EstimateContent.IsImage(fileName))
        {
            request = new AiRequest(provider, DocumentAnalysisService.SystemPrompt, "The repair estimate is in the attached image.",
                timeout, new[] { EstimateContent.ImageDataUrl(bytes, fileName) },
                DocumentAnalysisService.ExtractionSchema, DocumentAnalysisService.ExtractionMaxTokens);
        }
        else
        {
            if (EstimateContent.ExtractPdfText(bytes) is not { } text)
            {
                return EstimateAiAnswer.NoText;
            }

            request = new AiRequest(provider, DocumentAnalysisService.SystemPrompt, "Repair estimate text:\n" + text, timeout,
                JsonSchema: DocumentAnalysisService.ExtractionSchema, MaxTokens: DocumentAnalysisService.ExtractionMaxTokens);
        }

        return new EstimateAiAnswer(await _ai.CompleteJsonAsync(request, cancellationToken), false);
    }
}

// The Python service could not be used (down, not set up, wrong key, unexpected answer): the C# reader takes over.
public class DocumentReaderUnavailableException : Exception
{
    public DocumentReaderUnavailableException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

// Calls the Python Document Reader. The file goes as the request body; the shared key as X-Reader-Key.
public class PythonEstimateReader : IEstimateReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // On top of the AI's own time limit, for reading the PDF and the trip to the service.
    private static readonly TimeSpan AiCallMargin = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly DocumentReaderOptions _options;
    private readonly ILogger<PythonEstimateReader> _logger;

    public PythonEstimateReader(HttpClient http, IOptions<DocumentReaderOptions> options, ILogger<PythonEstimateReader> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<RepairEstimateExtraction?> ReadLayoutAsync(string fileName, byte[] bytes, CancellationToken cancellationToken = default)
    {
        if (EstimateContent.IsImage(fileName))
        {
            return null;
        }

        var (status, body) = await PostAsync("estimates/layout", fileName, bytes,
            TimeSpan.FromSeconds(_options.LayoutTimeoutSeconds), cancellationToken);
        if (status == HttpStatusCode.UnprocessableEntity)
        {
            return null; // not a layout the rules know: the AI reads it
        }
        if (status != HttpStatusCode.OK)
        {
            throw Unavailable(status, body);
        }

        // Python's answer is checked exactly like the AI's.
        var extraction = Property(body, "extraction") is { } raw ? EstimateExtractionParser.Parse(raw) : null;
        return extraction ?? throw new DocumentReaderUnavailableException("The document reader's layout answer could not be used.");
    }

    public async Task<EstimateAiAnswer> AskAiAsync(string fileName, byte[] bytes, ResolvedAiProvider provider, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var path = $"estimates/ai?provider={Uri.EscapeDataString(provider.Name)}&model={Uri.EscapeDataString(provider.Model)}"
            + $"&timeout_seconds={(int)Math.Ceiling(timeout.TotalSeconds)}";
        HttpStatusCode status;
        string body;
        try
        {
            (status, body) = await PostAsync(path, fileName, bytes, timeout + AiCallMargin, cancellationToken);
        }
        catch (DocumentReaderUnavailableException ex) when (ex.InnerException is TimeoutException)
        {
            // The AI may already have been asked: don't ask it again through the C# reader.
            throw new AiUnavailableException("The AI service took too long to answer.", ex);
        }

        switch (status)
        {
            case HttpStatusCode.OK when Property(body, "answer") is { } answerJson
                                        && JsonSerializer.Deserialize<string>(answerJson) is { Length: > 0 } answer:
                return new EstimateAiAnswer(answer, false);
            case HttpStatusCode.UnprocessableEntity when ErrorCode(body) == "no_text":
                return EstimateAiAnswer.NoText;
            case HttpStatusCode.BadGateway when ErrorCode(body) == "ai_unavailable":
                throw new AiUnavailableException(Property(body, "message") is { } message
                    ? JsonSerializer.Deserialize<string>(message) ?? "The AI service returned an error."
                    : "The AI service returned an error.");
            default:
                throw Unavailable(status, body);
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> PostAsync(string path, string fileName, byte[] bytes, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.BaseUrl.TrimEnd('/') + "/" + path)
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(ContentType(fileName));
        request.Headers.Add("X-Reader-Key", _options.SharedKey);

        try
        {
            using var response = await _http.SendAsync(request, limit.Token);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(limit.Token));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DocumentReaderUnavailableException("The document reader took too long to answer.", new TimeoutException(ex.Message, ex));
        }
        catch (HttpRequestException ex)
        {
            throw new DocumentReaderUnavailableException("The document reader could not be reached.", ex);
        }
    }

    private DocumentReaderUnavailableException Unavailable(HttpStatusCode status, string body)
    {
        _logger.LogWarning("Document reader answered {Status}: {Body}", (int)status, body.Length > 300 ? body[..300] : body);
        return new DocumentReaderUnavailableException($"The document reader answered {(int)status}.");
    }

    private static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/pdf",
    };

    // The raw JSON of one top-level property, or null when the body isn't a JSON object with it.
    private static string? Property(string body, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out var value)
                && value.ValueKind != JsonValueKind.Null
                ? value.GetRawText()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ErrorCode(string body) =>
        Property(body, "error") is { } raw ? JsonSerializer.Deserialize<string>(raw, Json) : null;
}

// The reader the services use: Python when it's switched on and set up, otherwise (or when Python can't be used) C#.
// An AI failure reported by Python is not retried through C#, so the AI is never asked twice for one document.
public class EstimateReader : IEstimateReader
{
    private readonly CSharpEstimateReader _csharp;
    private readonly PythonEstimateReader _python;
    private readonly DocumentReaderOptions _options;
    private readonly ILogger<EstimateReader> _logger;

    public EstimateReader(CSharpEstimateReader csharp, PythonEstimateReader python, IOptions<DocumentReaderOptions> options,
        ILogger<EstimateReader> logger)
    {
        _csharp = csharp;
        _python = python;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<RepairEstimateExtraction?> ReadLayoutAsync(string fileName, byte[] bytes, CancellationToken cancellationToken = default)
    {
        if (_options.UsesPython)
        {
            try
            {
                return await _python.ReadLayoutAsync(fileName, bytes, cancellationToken);
            }
            catch (DocumentReaderUnavailableException ex)
            {
                _logger.LogWarning("Python document reader unavailable ({Reason}); the C# reader read the layout instead.", ex.Message);
            }
        }

        return await _csharp.ReadLayoutAsync(fileName, bytes, cancellationToken);
    }

    public async Task<EstimateAiAnswer> AskAiAsync(string fileName, byte[] bytes, ResolvedAiProvider provider, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (_options.UsesPython)
        {
            try
            {
                return await _python.AskAiAsync(fileName, bytes, provider, timeout, cancellationToken);
            }
            catch (DocumentReaderUnavailableException ex)
            {
                _logger.LogWarning("Python document reader unavailable ({Reason}); the C# reader asked the AI instead.", ex.Message);
            }
        }

        return await _csharp.AskAiAsync(fileName, bytes, provider, timeout, cancellationToken);
    }
}
