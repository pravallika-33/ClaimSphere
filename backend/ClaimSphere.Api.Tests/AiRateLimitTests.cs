using System.Net;
using System.Text;
using ClaimSphere.Api.Services.Ai;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClaimSphere.Api.Tests;

// A per-minute AI limit ("Please try again in 16.35s", Groq's free tier) is waited out once when
// the wait is short, so a customer's upload isn't failed; a long wait fails fast as "busy".
public class AiRateLimitTests
{
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;
        public int Calls { get; private set; }

        public ScriptedHandler(params HttpResponseMessage[] responses) => _responses = new Queue<HttpResponseMessage>(responses);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private static HttpResponseMessage RateLimited(string wait) => new(HttpStatusCode.TooManyRequests)
    {
        Content = new StringContent("{\"error\":{\"message\":\"Rate limit reached on tokens per minute (TPM). Please try again in " + wait +
            ". Need more tokens?\",\"code\":\"rate_limit_exceeded\"}}", Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent("{\"choices\":[{\"message\":{\"content\":" + System.Text.Json.JsonSerializer.Serialize(content) + "}}]}",
            Encoding.UTF8, "application/json"),
    };

    private static AiRequest Request() => new(
        new ResolvedAiProvider("Groq", new AiProviderOptions { BaseUrl = "http://test-ai", RequiresToken = false }, "test-model"),
        "system", "user", TimeSpan.FromSeconds(30), JsonSchema: new { type = "object" });

    [Fact]
    public async Task AShortWait_IsWaitedOutAndRetried()
    {
        var handler = new ScriptedHandler(RateLimited("0.2s"), Ok("""{"ok":true}"""));
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        var answer = await service.CompleteJsonAsync(Request());

        Assert.Equal("""{"ok":true}""", answer);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ALongWait_FailsFastAsBusy()
    {
        var handler = new ScriptedHandler(RateLimited("1m5s"));
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        var error = await Assert.ThrowsAsync<AiUnavailableException>(() => service.CompleteJsonAsync(Request()));

        Assert.Equal("The AI service is busy. Try again in a minute.", error.Message);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task OnlyOneRetry()
    {
        var handler = new ScriptedHandler(RateLimited("0.1s"), RateLimited("0.1s"));
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        await Assert.ThrowsAsync<AiUnavailableException>(() => service.CompleteJsonAsync(Request()));
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task AMonthlyLimit_IsReportedAsSuch()
    {
        var handler = new ScriptedHandler(new HttpResponseMessage(HttpStatusCode.PaymentRequired) { Content = new StringContent("{}") });
        var service = new OpenAiCompatibleTextService(new HttpClient(handler), NullLogger<OpenAiCompatibleTextService>.Instance);

        var error = await Assert.ThrowsAsync<AiUnavailableException>(() => service.CompleteJsonAsync(Request()));

        Assert.StartsWith("The AI service's free limit was reached.", error.Message);
    }
}
