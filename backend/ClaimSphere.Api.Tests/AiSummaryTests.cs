using System.Net;
using System.Text;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// Returns a canned answer (or throws) and records what it was asked. No network, no credit.
public class FakeAiTextService : IAiTextService
{
    public string Response { get; set; } = """{"summary": "Front-end collision on Sep 18. Collision applies with a $1,000 deductible. The estimate is not reviewed yet."}""";
    public Exception? Throw { get; set; }
    public List<string> Prompts { get; } = new();
    public List<string> Models { get; } = new();
    public List<IReadOnlyList<string>?> Images { get; } = new();

    public Task<string> CompleteJsonAsync(AiRequest request, CancellationToken cancellationToken = default)
    {
        Prompts.Add(request.UserText);
        Models.Add(request.Provider.Model);
        Images.Add(request.ImageDataUrls);
        return Throw is not null ? Task.FromException<string>(Throw) : Task.FromResult(Response);
    }
}

// AI claim summary (Overview): generated from ClaimSphere's own facts, saved with its source AI,
// reused until the claim changes, and never available to customers or other adjusters.
public class AiSummaryTests
{
    private static AiProviderRegistry Registry() => new(Options.Create(new AiOptions
    {
        DefaultProvider = "TestAi",
        Providers =
        {
            ["TestAi"] = new AiProviderOptions
            {
                DisplayName = "Test AI", BaseUrl = "http://test-ai", RequiresToken = false,
                Models = { [AiTasks.ClaimSummary] = "test-model", [AiTasks.EstimateAnalysis] = "test-vision-model" },
            },
            ["OtherAi"] = new AiProviderOptions { DisplayName = "Other AI", BaseUrl = "http://other-ai", Model = "other-model", Token = "secret-token" },
            ["VisionOnly"] = new AiProviderOptions
            {
                DisplayName = "Vision only", BaseUrl = "http://vision", RequiresToken = false,
                Models = { [AiTasks.EstimateAnalysis] = "vision-model" },
            },
            ["NoToken"] = new AiProviderOptions { DisplayName = "No token", BaseUrl = "http://no-token", Model = "m" },
            ["Disabled"] = new AiProviderOptions { DisplayName = "Disabled", BaseUrl = "http://off", Model = "m", RequiresToken = false, Enabled = false },
        },
    }));

    private static (AiController Controller, FakeAiTextService Ai) Controller(ApplicationDbContext context, System.Security.Claims.ClaimsPrincipal user)
    {
        var ai = new FakeAiTextService();
        var registry = Registry();
        var controller = new AiController(context, registry, new ClaimSummaryService(context, registry, ai))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
        return (controller, ai);
    }

    private static (TestSeed Seed, Claim Claim, ClaimDocument Estimate) Setup(ApplicationDbContext context)
    {
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-TEST-AI",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Rear-End Collision",
            IncidentDescription = "Rear-ended at a stop light.",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2400m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });
        var estimate = new ClaimDocument
        {
            Claim = claim, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf",
            StoragePath = "uploads/internal/secret-path.pdf", IsVisibleToCustomer = true,
        };
        context.ClaimDocuments.Add(estimate);
        context.SaveChanges();
        return (seed, claim, estimate);
    }

    private static System.Security.Claims.ClaimsPrincipal Adjuster(TestSeed seed) => TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster");

    private static ClaimSummaryDto Summary(IActionResult result) =>
        Assert.IsType<ClaimSummaryDto>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public void Providers_ListOnlyUsableOnes_AndResolveRefusesUnknownOrUnconfigured()
    {
        var registry = Registry();

        var available = registry.Available(AiTasks.ClaimSummary);
        Assert.Equal(new[] { "TestAi", "OtherAi" }, available.Select(p => p.Name));
        Assert.True(available[0].IsDefault);
        Assert.Equal("test-model", available[0].Model);
        Assert.DoesNotContain(typeof(AiProviderInfo).GetProperties(), p => p.Name.Contains("Token") || p.Name.Contains("Url"));

        Assert.Equal("TestAi", registry.Resolve(null, AiTasks.ClaimSummary)!.Name);
        Assert.Equal("OtherAi", registry.Resolve("otherai", AiTasks.ClaimSummary)!.Name);
        Assert.Null(registry.Resolve("NoToken", AiTasks.ClaimSummary));
        Assert.Null(registry.Resolve("Disabled", AiTasks.ClaimSummary));
        Assert.Null(registry.Resolve("https://evil.example", AiTasks.ClaimSummary));
    }

    [Fact]
    public void EachTask_UsesItsOwnModel_AndOnlyProvidersWithAModelForItAreListed()
    {
        var registry = Registry();

        Assert.Equal("test-model", registry.Resolve("TestAi", AiTasks.ClaimSummary)!.Model);
        Assert.Equal("test-vision-model", registry.Resolve("TestAi", AiTasks.EstimateAnalysis)!.Model);
        Assert.Equal("other-model", registry.Resolve("OtherAi", AiTasks.EstimateAnalysis)!.Model); // fallback Model

        Assert.DoesNotContain(registry.Available(AiTasks.ClaimSummary), p => p.Name == "VisionOnly");
        Assert.Contains(registry.Available(AiTasks.EstimateAnalysis), p => p.Name == "VisionOnly");
        Assert.Null(registry.Resolve("VisionOnly", AiTasks.ClaimSummary));
        Assert.Equal(TimeSpan.FromSeconds(90), registry.TimeoutFor(AiTasks.EstimateAnalysis));
    }

    [Fact]
    public void WithoutAUsableDefault_TheFirstUsableProviderIsUsed()
    {
        var registry = new AiProviderRegistry(Options.Create(new AiOptions
        {
            DefaultProvider = "HuggingFace",
            Providers =
            {
                ["HuggingFace"] = new AiProviderOptions { BaseUrl = "http://hf", Model = "m" }, // no token
                ["Groq"] = new AiProviderOptions { DisplayName = "Groq", BaseUrl = "http://groq", Model = "g", Token = "t" },
            },
        }));

        Assert.Equal("Groq", registry.Resolve(null, AiTasks.ClaimSummary)!.Name);
        Assert.True(Assert.Single(registry.Available(AiTasks.ClaimSummary)).IsDefault);
    }

    [Fact]
    public async Task Summary_IsGeneratedFromClaimFacts_AndSavedWithItsSource()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var (controller, ai) = Controller(context, Adjuster(seed));

        Assert.Equal(AiSummaryState.None, Summary(await controller.GetSummary(claim.Id)).State);

        var summary = Summary(await controller.GenerateSummary(claim.Id, null, CancellationToken.None));

        Assert.Equal(AiSummaryState.Current, summary.State);
        Assert.StartsWith("Front-end collision on Sep 18.", summary.Text);
        Assert.Equal("TestAi", summary.Provider);
        Assert.Equal("test-model", summary.Model);
        var prompt = Assert.Single(ai.Prompts);
        Assert.Contains("CLM-TEST-AI", prompt);
        Assert.Contains("Collision", prompt);
        Assert.Contains("estimate.pdf", prompt);
        Assert.DoesNotContain("secret-path", prompt);
        Assert.Equal(AiSummaryState.Current, Summary(await controller.GetSummary(claim.Id)).State);
        Assert.Single(ai.Prompts); // GET never calls the AI
    }

    [Fact]
    public async Task Summary_BecomesOutOfDate_WhenTheClaimChanges_AndRefreshUsesTheChosenAi()
    {
        using var context = TestDb.Create();
        var (seed, claim, estimate) = Setup(context);
        var (controller, ai) = Controller(context, Adjuster(seed));
        Summary(await controller.GenerateSummary(claim.Id, null, CancellationToken.None));

        estimate.ReviewStatus = DocumentReviewStatus.Reviewed;
        context.SaveChanges();
        Assert.Equal(AiSummaryState.OutOfDate, Summary(await controller.GetSummary(claim.Id)).State);

        var refreshed = Summary(await controller.GenerateSummary(claim.Id, "OtherAi", CancellationToken.None));
        Assert.Equal(AiSummaryState.Current, refreshed.State);
        Assert.Equal("OtherAi", refreshed.Provider);
        Assert.Equal("other-model", ai.Models.Last());
        Assert.Equal(2, context.ClaimAiSummaries.Count()); // history kept
    }

    [Fact]
    public async Task UnknownProvider_IsRefused_AndNothingIsSaved()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var (controller, ai) = Controller(context, Adjuster(seed));

        Assert.IsType<BadRequestObjectResult>(await controller.GenerateSummary(claim.Id, "NoToken", CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(await controller.GenerateSummary(claim.Id, "SomethingElse", CancellationToken.None));
        Assert.Empty(ai.Prompts);
        Assert.Empty(context.ClaimAiSummaries);
    }

    [Fact]
    public async Task AiFailureOrUnusableAnswer_ShowsSummaryUnavailable_AndSavesNothing()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var (controller, ai) = Controller(context, Adjuster(seed));

        ai.Throw = new AiUnavailableException("The AI service could not be reached.");
        var down = Assert.IsType<ObjectResult>(await controller.GenerateSummary(claim.Id, null, CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, down.StatusCode);
        Assert.Contains("Summary unavailable", (string)down.Value!);

        ai.Throw = null;
        ai.Response = "Sorry, I cannot help with that.";
        Assert.Equal(StatusCodes.Status503ServiceUnavailable,
            Assert.IsType<ObjectResult>(await controller.GenerateSummary(claim.Id, null, CancellationToken.None)).StatusCode);

        ai.Response = """{"summary": "  "}""";
        Assert.Equal(StatusCodes.Status503ServiceUnavailable,
            Assert.IsType<ObjectResult>(await controller.GenerateSummary(claim.Id, null, CancellationToken.None)).StatusCode);

        Assert.Empty(context.ClaimAiSummaries);
    }

    [Fact]
    public async Task AiAnswer_IsCleanedUpIntoOneParagraph_BeforeSaving()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var (controller, ai) = Controller(context, Adjuster(seed));

        ai.Response = "{\"summary\": \"  The customer reported hail damage.\\n\\n  Comprehensive   applies. \"}";
        Assert.Equal("The customer reported hail damage. Comprehensive applies.",
            Summary(await controller.GenerateSummary(claim.Id, null, CancellationToken.None)).Text);

        // A model that still answers with a list is joined into sentences.
        ai.Response = """{"points": ["- Hail damage reported", "  ", "• Comprehensive applies", 42]}""";
        Assert.Equal("Hail damage reported. Comprehensive applies.",
            Summary(await controller.GenerateSummary(claim.Id, null, CancellationToken.None)).Text);

        ai.Response = "{\"summary\": \"" + string.Concat(Enumerable.Repeat("Long sentence here. ", 100)) + "\"}";
        var text = Summary(await controller.GenerateSummary(claim.Id, null, CancellationToken.None)).Text!;
        Assert.True(text.Length <= 1201);
        Assert.EndsWith("…", text);
    }

    [Fact]
    public async Task Summary_IsForbidden_ForOtherAdjustersAndCustomers()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);

        var (other, otherAi) = Controller(context, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.GetSummary(claim.Id)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await other.GenerateSummary(claim.Id, null, CancellationToken.None)).StatusCode);

        var (customer, _) = Controller(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await customer.GetSummary(claim.Id)).StatusCode);

        Assert.Empty(otherAi.Prompts);
        Assert.IsType<NotFoundResult>(await other.GetSummary(9999));
    }
}

// The OpenAI-compatible connection: request shape, token handling and error mapping.
public class OpenAiCompatibleTextServiceTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }
        public List<string> Bodies { get; } = new();
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public HttpStatusCode? FirstStatus { get; init; }
        public string Reply { get; init; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(Body ?? "");
            var status = Bodies.Count == 1 && FirstStatus is not null ? FirstStatus.Value : Status;
            return new HttpResponseMessage(status) { Content = new StringContent(Reply, Encoding.UTF8, "application/json") };
        }
    }

    private const string OkReply = """{"choices":[{"message":{"role":"assistant","content":"{\"points\":[\"A\"]}"}}]}""";

    [Fact]
    public async Task Images_AreSentAsContentParts()
    {
        var handler = new StubHandler { Reply = OkReply };
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        await service.CompleteJsonAsync(Request(new[] { "data:image/png;base64,AAAA" }));

        Assert.Contains("\"type\":\"image_url\"", handler.Body);
        Assert.Contains("data:image/png;base64,AAAA", handler.Body);
        Assert.Contains("\"type\":\"text\"", handler.Body);
    }

    [Fact]
    public async Task ASchemaIsSentWhenGiven_AndARefusedSchemaFallsBackToJsonMode()
    {
        var handler = new StubHandler { FirstStatus = HttpStatusCode.UnprocessableEntity, Reply = OkReply };
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);
        var request = Request() with { JsonSchema = new { type = "object" }, MaxTokens = 2000 };

        await service.CompleteJsonAsync(request);

        Assert.Equal(2, handler.Bodies.Count);
        Assert.Contains("\"json_schema\"", handler.Bodies[0]);
        Assert.Contains("\"strict\":true", handler.Bodies[0]);
        Assert.Contains("\"max_tokens\":2000", handler.Bodies[0]);
        Assert.Contains("\"json_object\"", handler.Bodies[1]);
    }

    [Fact]
    public async Task WhenJsonModeIsRefused_ItRetriesOnceWithoutIt()
    {
        var handler = new StubHandler { FirstStatus = HttpStatusCode.BadRequest, Reply = OkReply };
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        var json = await service.CompleteJsonAsync(Request());

        Assert.Equal(2, handler.Bodies.Count);
        Assert.Contains("response_format", handler.Bodies[0]);
        Assert.DoesNotContain("response_format", handler.Bodies[1]);
        Assert.Equal("{\"points\":[\"A\"]}", json);
    }

    private static AiRequest Request(IReadOnlyList<string>? images = null) => new(
        new ResolvedAiProvider("Test", new AiProviderOptions { BaseUrl = "https://ai.example/v1/", Token = "tok-123" }, "open-model"),
        "system", "user", TimeSpan.FromSeconds(30), images);

    [Fact]
    public async Task SendsAChatCompletionRequest_AndReturnsTheJsonContent()
    {
        var handler = new StubHandler
        {
            Reply = """{"choices":[{"message":{"role":"assistant","content":"```json\n{\"points\":[\"A\"]}\n```"}}]}""",
        };
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        var json = await service.CompleteJsonAsync(Request());

        Assert.Equal("""{"points":["A"]}""", json);
        Assert.Equal("https://ai.example/v1/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("tok-123", handler.Request.Headers.Authorization.Parameter);
        Assert.Contains("\"model\":\"open-model\"", handler.Body);
        Assert.Contains("\"json_object\"", handler.Body);
    }

    [Fact]
    public async Task RateLimitAndErrors_BecomeAiUnavailable_WithASafeMessage()
    {
        var limited = new OpenAiCompatibleTextService(
            new HttpClient(new StubHandler { Status = HttpStatusCode.TooManyRequests, Reply = "{\"error\":\"quota\"}" }),
            NullLogger<OpenAiCompatibleTextService>.Instance);
        var ex = await Assert.ThrowsAsync<AiUnavailableException>(() => limited.CompleteJsonAsync(Request()));
        Assert.Contains("free limit", ex.Message);
        Assert.DoesNotContain("tok-123", ex.Message);

        var garbled = new OpenAiCompatibleTextService(new HttpClient(new StubHandler { Reply = "not json" }),
            NullLogger<OpenAiCompatibleTextService>.Instance);
        await Assert.ThrowsAsync<AiUnavailableException>(() => garbled.CompleteJsonAsync(Request()));
    }
}
