using System.Net;
using System.Text;
using System.Text.Json;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 14: repair estimates read by the C# reader or the Python Document Reader. The Python service is faked here
// (no network); its own tests live in services/document-reader. Whatever reads, ClaimSphere checks the answer.
public class EstimateReaderTests
{
    internal const string Key = "test-shared-key-0123456789abcdef0123";
    private const string Estimate = "camry-repair-estimate.pdf";

    private static readonly ResolvedAiProvider Groq =
        new("Groq", new AiProviderOptions { BaseUrl = "http://ai", RequiresToken = false }, "qwen/qwen3.8-27b");

    internal sealed class FakePython : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _answer;

        public FakePython(Func<HttpRequestMessage, HttpResponseMessage> answer) => _answer = answer;

        public List<(HttpRequestMessage Request, byte[] Body)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request, request.Content is null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken)));
            return _answer(request);
        }

        public static HttpResponseMessage Json(HttpStatusCode status, object body) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

        public static FakePython Down() => new(_ => throw new HttpRequestException("Connection refused"));
    }

    internal static EstimateReader Switch(FakePython python, IAiTextService ai, string engine = "Python", string? key = Key) =>
        new(new CSharpEstimateReader(ai), Python(python, engine, key),
            Options.Create(new DocumentReaderOptions { Engine = engine, BaseUrl = "http://reader:5050", SharedKey = key }),
            NullLogger<EstimateReader>.Instance);

    private static PythonEstimateReader Python(FakePython python, string engine = "Python", string? key = Key) =>
        new(new HttpClient(python),
            Options.Create(new DocumentReaderOptions { Engine = engine, BaseUrl = "http://reader:5050", SharedKey = key }),
            NullLogger<PythonEstimateReader>.Instance);

    private static byte[] Pdf(string file = Estimate, string folder = "intake/1-jordan-rear-end-complete") =>
        File.ReadAllBytes(DraftDocumentReadingTests.Sample(file, folder));

    private static string RepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, relative);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException($"{relative} not found.");
    }

    private static RepairEstimateExtraction CSharpLayout(byte[] pdf) => LayoutReading.ReadEstimate(EstimateContent.ExtractPdfText(pdf)!)!;

    private static string Same(RepairEstimateExtraction? reading) => JsonSerializer.Serialize(reading);

    private static readonly object AiShapedReading = new
    {
        shopName = "Bayside Auto Body", estimateNumber = "E-1", total = "$1,640.00",
        lines = new object[]
        {
            new { description = "Rear bumper cover repair", category = "BodyExterior", amount = 690 },
            new { description = "Refinish rear bumper", category = "PaintRefinish", amount = 560 },
            new { description = "Rear parking sensor, right", category = "CalibrationElectronics", amount = 390 },
            new { description = "Total", category = "Other", amount = 1640 },
        },
    };

    // The C# reader -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task CSharp_ReadsAKnownLayout_ButNeverAPhoto()
    {
        var reader = new CSharpEstimateReader(new FakeAiTextService());

        Assert.Equal(Same(CSharpLayout(Pdf())), Same(await reader.ReadLayoutAsync(Estimate, Pdf())));
        Assert.Null(await reader.ReadLayoutAsync("estimate.jpg", Pdf()));
    }

    [Fact]
    public async Task CSharp_AsksTheAiWithThePdfText_OrSaysAScannedPdfHasNoText()
    {
        var ai = new FakeAiTextService { Response = "{}" };
        var reader = new CSharpEstimateReader(ai);

        var answer = await reader.AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90));
        var scanned = await reader.AskAiAsync("scan.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 no text"), Groq, TimeSpan.FromSeconds(90));

        Assert.Equal("{}", answer.Json);
        Assert.StartsWith("Repair estimate text:\n", Assert.Single(ai.Prompts));
        Assert.True(scanned.PdfHasNoText);
    }

    // The Python reader ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Python_Layout_SendsTheFileWithTheKey_AndItsAnswerIsChecked()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.OK, new { method = "layout", extraction = AiShapedReading }));

        var reading = await Python(python).ReadLayoutAsync(Estimate, Pdf());

        var (request, body) = Assert.Single(python.Calls);
        Assert.Equal("http://reader:5050/estimates/layout", request.RequestUri!.ToString());
        Assert.Equal(Key, Assert.Single(request.Headers.GetValues("X-Reader-Key")));
        Assert.Equal("application/pdf", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal(Pdf(), body);
        // ClaimSphere's checker ran: the "Total" row is not a repair line, "$1,640.00" became a number.
        Assert.Equal(3, reading!.Lines.Count);
        Assert.Equal(1640m, reading.Total);
        Assert.Equal(RepairCategory.PaintRefinish, reading.Lines[1].Category);
    }

    // Python's answers for the sample estimates (services/document-reader/tests/fixtures) must become exactly what
    // the C# reader reads: the contract between the two languages.
    [Theory]
    [InlineData("intake/1-jordan-rear-end-complete", "camry-repair-estimate.pdf")]
    [InlineData("CL03/to-upload", "bmw-x5-repair-estimate.pdf")]
    [InlineData("CL02/to-upload", "civic-windshield-estimate.pdf")]
    public async Task Python_Layout_ForTheSampleEstimates_IsExactlyTheCSharpReading(string folder, string file)
    {
        var fixture = RepoFile("services/document-reader/tests/fixtures/estimates/"
            + $"sample-documents__{folder.Replace("/", "__")}__{Path.GetFileNameWithoutExtension(file)}.json");
        using var expected = JsonDocument.Parse(File.ReadAllText(fixture));
        // Written the way Python writes numbers: 1480.0, not 1480.00.
        var layout = System.Text.RegularExpressions.Regex.Replace(
            expected.RootElement.GetProperty("layout").GetRawText(), @"(\d+\.\d)0\b", "$1");
        Assert.Contains(".0,", layout);
        var python = new FakePython(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"method":"layout","extraction":{{layout}}}""", Encoding.UTF8, "application/json"),
        });

        var reading = await Python(python).ReadLayoutAsync(file, Pdf(file, folder));

        Assert.Equal(Same(CSharpLayout(Pdf(file, folder))), Same(reading));
    }

    // Python and AIs write 1850.0 or 1850; ClaimSphere stores money with exactly two decimals either way, as the
    // layout rules always did.
    [Theory]
    [InlineData("4170.0", "1850.0")]
    [InlineData("4170", "1850")]
    [InlineData("\"$4,170.00\"", "1850.004")]
    public async Task Python_Layout_AmountsAreStoredWithTwoDecimals(string total, string amount)
    {
        var body = $$$"""{"extraction":{"total":{{{total}}},"lines":[{"description":"Bumper","category":"BodyExterior","amount":{{{amount}}}}]}}""";
        var python = new FakePython(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });

        var reading = await Python(python).ReadLayoutAsync(Estimate, Pdf());

        Assert.Equal("4170.00", JsonSerializer.Serialize(reading!.Total));
        Assert.Equal("1850.00", JsonSerializer.Serialize(reading.Lines[0].Amount));
    }

    [Fact]
    public async Task Python_Layout_AnUnknownLayout_IsNull()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.UnprocessableEntity, new { error = "layout_not_recognised" }));

        Assert.Null(await Python(python).ReadLayoutAsync(Estimate, Pdf()));
    }

    [Fact]
    public async Task Python_Ai_SendsProviderModelAndTimeLimit_AndReturnsTheAnswerUnchecked()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.OK, new { method = "ai", answer = """{"total":1}""" }));

        var answer = await Python(python).AskAiAsync("photo.png", new byte[] { 1, 2, 3 }, Groq, TimeSpan.FromSeconds(90));

        var request = Assert.Single(python.Calls).Request;
        Assert.Equal("/estimates/ai?provider=Groq&model=qwen%2Fqwen3.8-27b&timeout_seconds=90", request.RequestUri!.PathAndQuery);
        Assert.Equal("image/png", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("""{"total":1}""", answer.Json);
    }

    [Fact]
    public async Task Python_Ai_AScannedPdf_HasNoText()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.UnprocessableEntity, new { error = "no_text", message = "..." }));

        Assert.True((await Python(python).AskAiAsync("scan.pdf", Pdf(), Groq, TimeSpan.FromSeconds(90))).PdfHasNoText);
    }

    [Fact]
    public async Task Python_Ai_AnAiFailure_KeepsPythonsSafeMessage()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.BadGateway,
            new { error = "ai_unavailable", message = "The AI service is busy. Try again in a minute." }));

        var failure = await Assert.ThrowsAsync<AiUnavailableException>(() => Python(python).AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90)));

        Assert.Equal("The AI service is busy. Try again in a minute.", failure.Message);
    }

    // The switch ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Switch_OnCSharp_NeverCallsPython()
    {
        var python = new FakePython(_ => throw new InvalidOperationException("Python must not be called"));
        var ai = new FakeAiTextService { Response = "{}" };
        var reader = Switch(python, ai, engine: "CSharp");

        Assert.NotNull(await reader.ReadLayoutAsync(Estimate, Pdf()));
        Assert.Equal("{}", (await reader.AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90))).Json);
        Assert.Empty(python.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("too-short-key")]
    public async Task Switch_OnPythonWithoutAProperKey_UsesCSharp(string? key)
    {
        var python = new FakePython(_ => throw new InvalidOperationException("Python must not be called"));

        Assert.NotNull(await Switch(python, new FakeAiTextService(), key: key).ReadLayoutAsync(Estimate, Pdf()));
        Assert.Empty(python.Calls);
    }

    [Fact]
    public async Task Switch_OnPython_AsksTheAiThroughPython_NotThroughCSharp()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.OK, new { answer = """{"total":5}""" }));
        var ai = new FakeAiTextService();

        var answer = await Switch(python, ai).AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90));

        Assert.Equal("""{"total":5}""", answer.Json);
        Assert.Single(python.Calls);
        Assert.Empty(ai.Prompts);
    }

    public static TheoryData<string, Func<HttpRequestMessage, HttpResponseMessage>> PythonCantBeUsed => new()
    {
        { "down", _ => throw new HttpRequestException("Connection refused") },
        { "wrong key", _ => FakePython.Json(HttpStatusCode.Unauthorized, new { error = "unauthorized" }) },
        { "not set up", _ => FakePython.Json(HttpStatusCode.ServiceUnavailable, new { error = "not_configured" }) },
        { "provider missing", _ => FakePython.Json(HttpStatusCode.BadRequest, new { error = "provider_not_configured" }) },
        { "crashed", _ => new HttpResponseMessage(HttpStatusCode.InternalServerError) },
        { "odd answer", _ => FakePython.Json(HttpStatusCode.OK, new { extraction = "not an object", answer = "" }) },
    };

    [Theory]
    [MemberData(nameof(PythonCantBeUsed))]
    public async Task Switch_WhenPythonCantBeUsed_CSharpReadsInstead(string why, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var ai = new FakeAiTextService { Response = """{"total":7}""" };
        var reader = Switch(new FakePython(answer), ai);

        var layout = await reader.ReadLayoutAsync(Estimate, Pdf());
        var aiAnswer = await reader.AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90));

        Assert.True(Same(CSharpLayout(Pdf())) == Same(layout), why);
        Assert.Equal("""{"total":7}""", aiAnswer.Json);
        Assert.Single(ai.Prompts);
    }

    [Fact]
    public async Task Switch_AnAiFailureInPython_IsNotRetriedThroughCSharp()
    {
        var python = new FakePython(_ => FakePython.Json(HttpStatusCode.BadGateway,
            new { error = "ai_unavailable", message = "The AI service returned an error." }));
        var ai = new FakeAiTextService();

        await Assert.ThrowsAsync<AiUnavailableException>(() => Switch(python, ai).AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90)));
        Assert.Empty(ai.Prompts);
    }

    [Fact]
    public async Task Switch_PythonRunningOutOfTimeOnTheAi_IsNotRetriedThroughCSharp()
    {
        var python = new FakePython(_ => throw new TaskCanceledException("timed out"));
        var ai = new FakeAiTextService();

        var failure = await Assert.ThrowsAsync<AiUnavailableException>(() =>
            Switch(python, ai).AskAiAsync(Estimate, Pdf(), Groq, TimeSpan.FromSeconds(90)));

        Assert.Equal("The AI service took too long to answer.", failure.Message);
        Assert.Empty(ai.Prompts);
    }

    [Fact]
    public async Task Switch_PythonRunningOutOfTimeOnALayout_LetsCSharpRead()
    {
        var python = new FakePython(_ => throw new TaskCanceledException("timed out"));

        Assert.NotNull(await Switch(python, new FakeAiTextService()).ReadLayoutAsync(Estimate, Pdf()));
    }

    [Fact]
    public void Options_UsePythonOnlyWhenSwitchedOnWithAnAddressAndAKey()
    {
        Assert.True(new DocumentReaderOptions { Engine = "python", SharedKey = Key }.UsesPython);
        Assert.False(new DocumentReaderOptions { Engine = "CSharp", SharedKey = Key }.UsesPython);
        Assert.False(new DocumentReaderOptions { Engine = "Python", SharedKey = Key, BaseUrl = "not a url" }.UsesPython);
        Assert.False(new DocumentReaderOptions { Engine = "Python", SharedKey = new string('k', 31) }.UsesPython);
    }
}
