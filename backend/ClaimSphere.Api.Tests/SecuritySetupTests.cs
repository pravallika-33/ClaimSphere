using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ClaimSphere.Api.Tests;

// docs/PRODUCTION-SECURITY-PLAN.md: rate limits, allowed web addresses, security headers, the error handler and
// /health. Each test starts a small in-memory web host with the same SecuritySetup calls as Program.cs (the real
// Program.cs needs SQL Server, which these tests don't have).
public class SecuritySetupTests
{
    private const string AllowedOrigin = "http://localhost:5173";
    private const string BrokenDatabase = "Server=127.0.0.1,1;Database=None;User Id=none;Password=none;Connect Timeout=2;Encrypt=False";

    private static async Task<WebApplication> StartAsync(string environment = "Development",
        Dictionary<string, string?>? settings = null, Action<DbContextOptionsBuilder>? database = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(settings ?? new() { ["Cors:AllowedOrigins:0"] = AllowedOrigin });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        var databaseName = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<ApplicationDbContext>(database ?? (options => options.UseInMemoryDatabase(databaseName)));
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization();
        builder.Services.AddClaimSphereSecurity(builder.Configuration, builder.Environment);

        var app = builder.Build();
        app.UseClaimSphereSecurity();
        app.MapPost("/api/auth/login", () => "signed in").RequireRateLimiting(SecuritySetup.LoginPolicy);
        app.MapGet("/api/ping", () => "pong");
        app.MapGet("/api/boom", string () => throw new InvalidOperationException("secret detail from the database"));
        app.MapClaimSphereHealth();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage SignInRequest() =>
        new(HttpMethod.Post, "/api/auth/login") { Headers = { { "X-Requested-With", "ClaimSphere" } } };

    [Fact]
    public async Task The_11th_sign_in_within_a_minute_is_refused_with_a_plain_message()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(SignInRequest())).StatusCode);
        }

        var refused = await client.SendAsync(SignInRequest());
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.Contains("Retry-After"));
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecuritySetup.TooManyRequestsMessage, body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Rate_limits_can_be_switched_off_for_the_browser_tests()
    {
        await using var app = await StartAsync(settings: new()
        {
            ["Cors:AllowedOrigins:0"] = AllowedOrigin,
            ["RateLimits:Enabled"] = "false",
        });
        var client = app.GetTestClient();

        for (var i = 0; i < 15; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(SignInRequest())).StatusCode);
        }
    }

    [Fact]
    public async Task A_change_without_the_ClaimSphere_header_is_still_refused()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().PostAsync("/api/auth/login", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Only_the_allowed_web_address_gets_the_CORS_headers()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var allowed = new HttpRequestMessage(HttpMethod.Get, "/api/ping") { Headers = { { "Origin", AllowedOrigin } } };
        var other = new HttpRequestMessage(HttpMethod.Get, "/api/ping") { Headers = { { "Origin", "https://evil.example" } } };

        var allowedResponse = await client.SendAsync(allowed);
        Assert.Equal(AllowedOrigin, allowedResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False((await client.SendAsync(other)).Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void Production_without_an_allowed_web_address_stops_with_a_clear_message()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();

        var error = Assert.Throws<InvalidOperationException>(() =>
            builder.Services.AddClaimSphereSecurity(builder.Configuration, builder.Environment));

        Assert.Contains("Cors:AllowedOrigins", error.Message);
    }

    [Fact]
    public async Task API_answers_carry_the_security_headers()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/ping");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'",
            response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task The_strict_content_policy_is_only_on_API_answers()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/health");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public async Task HSTS_is_sent_only_in_Production(string environment, bool expected)
    {
        await using var app = await StartAsync(environment);
        var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://claimsphere.example");

        var response = await client.GetAsync("/api/ping");

        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task An_unexpected_error_answers_a_plain_message_with_a_reference_and_no_details()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret detail", text);
        Assert.DoesNotContain("InvalidOperationException", text);
        var body = JsonSerializer.Deserialize<JsonElement>(text);
        var reference = body.GetProperty("reference").GetString();
        Assert.False(string.IsNullOrEmpty(reference));
        Assert.StartsWith("Something went wrong on our side.", body.GetProperty("message").GetString());
        Assert.Contains(reference!, body.GetProperty("message").GetString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Health_says_Healthy_when_the_database_can_be_opened()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_says_only_Unhealthy_when_the_database_cannot_be_reached()
    {
        await using var app = await StartAsync(database: options => options.UseSqlServer(BrokenDatabase));

        var response = await app.GetTestClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_database_check_reports_an_unreachable_database_as_Unhealthy()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(BrokenDatabase).Options;
        await using var context = new ApplicationDbContext(options);

        var result = await new DatabaseHealthCheck(context).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public void Uploads_are_counted_per_signed_in_person_and_otherwise_per_computer()
    {
        var signedIn = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "12")], "Test")),
        };
        var anonymous = new DefaultHttpContext();
        anonymous.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");

        Assert.Equal("user:12", SecuritySetup.ByPerson(signedIn));
        Assert.Equal("ip:10.0.0.1", SecuritySetup.ByPerson(anonymous));
    }
}
