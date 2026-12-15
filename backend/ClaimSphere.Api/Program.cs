using System.Text.Json.Serialization;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Services.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers(options => options.Filters.Add<ClaimSphere.Api.Services.ClaimRules.FeatureNotAvailableFilter>())
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles);
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is not set. Add it to appsettings.json or set ConnectionStrings__DefaultConnection.");
}

// Stage 6: Azure SQL drops connections now and then; a failed command is retried automatically (saves that
// belong together go through ApplicationDbContext.AllOrNothingAsync, which works with these retries).
// Stage 10: live events are written and sent only when streaming is on; off, the app never touches the outbox table.
var streaming = builder.Configuration.GetSection("Streaming").Get<ClaimSphere.Api.Services.Streaming.StreamingOptions>() ?? new();
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null));
    if (streaming.Enabled) options.AddInterceptors(new ClaimSphere.Api.Services.Streaming.OutboxInterceptor());
});

// AddIdentity (not AddIdentityCore) is required here: it is what registers the
// "Identity.Application" cookie authentication scheme that ConfigureApplicationCookie
// below configures. AddIdentityCore alone would leave that scheme unregistered.
// AddDefaultTokenProviders is required for password-reset tokens (GeneratePasswordResetTokenAsync
// / ResetPasswordAsync) to have a registered provider to generate/validate against.
// Lockout: 5 wrong passwords in a row → 15 minutes (SecuritySetup.ConfigureLockout).
builder.Services.AddIdentity<AppUser, IdentityRole<int>>(SecuritySetup.ConfigureLockout)
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Adds CustomerId/EmployeeId as claims on sign-in, on top of Identity's defaults.
builder.Services.AddScoped<IUserClaimsPrincipalFactory<AppUser>, AppUserClaimsPrincipalFactory>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    // HTTPS only outside Development. On the Mac the app runs on plain http://localhost, where a
    // Secure-only cookie would never be stored and sign-in would silently not persist.
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.AddScoped<INumberGenerator, SqlNumberGenerator>();
builder.Services.AddScoped<AssignmentService>();
builder.Services.AddScoped<AdminDashboardService>();
builder.Services.AddScoped<ClaimEligibilityService>();
builder.Services.AddScoped<RepairBenchmarkService>();
builder.Services.AddScoped<ClaimCreationService>();
builder.Services.AddScoped<ClaimVerificationService>();
builder.Services.Configure<EvaluationOptions>(builder.Configuration.GetSection(EvaluationOptions.SectionName));
builder.Services.AddScoped<ClaimEvaluationService>();
builder.Services.AddScoped<ClaimSettlementService>();
builder.Services.AddScoped<ClaimRecordService>();
// Stage 7: loss runs (admin page and CSV).
builder.Services.AddScoped<ClaimSphere.Api.Services.LossRuns.LossRunService>();
builder.Services.AddScoped<ClaimDocumentService>();

// AI assistance: an allow-list of OpenAI-compatible providers (appsettings "Ai"), tokens from
// user-secrets or environment variables only. Every call goes through the server.
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
builder.Services.Configure<IntakeOptions>(builder.Configuration.GetSection(IntakeOptions.SectionName));
builder.Services.Configure<RiskOptions>(builder.Configuration.GetSection(RiskOptions.SectionName));
builder.Services.AddSingleton<AiProviderRegistry>();
// Each call enforces its task's own time limit (Ai:TaskTimeoutSeconds); this is only an outer bound.
builder.Services.AddHttpClient<IAiTextService, OpenAiCompatibleTextService>(client =>
    client.Timeout = TimeSpan.FromSeconds(180));
builder.Services.AddScoped<ClaimSummaryService>();
// Repair estimates are read by the C# reader or the Python Document Reader (DocumentReader:Engine), with C# taking
// over whenever Python can't be used. Each call sets its own time limit.
builder.Services.Configure<DocumentReaderOptions>(builder.Configuration.GetSection(DocumentReaderOptions.SectionName));
builder.Services.AddScoped<CSharpEstimateReader>();
builder.Services.AddHttpClient<PythonEstimateReader>(client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddScoped<IEstimateReader, EstimateReader>();
builder.Services.AddScoped<DocumentAnalysisService>();
builder.Services.AddScoped<IReverseGeocoder>(sp => sp.GetRequiredService<AddressLookupService>());
builder.Services.AddScoped<IPlaceLocator>(sp => sp.GetRequiredService<AddressLookupService>());
builder.Services.AddScoped<IBusinessFinder>(sp => sp.GetRequiredService<AddressLookupService>());
builder.Services.AddScoped<RiskSignalService>();
builder.Services.AddScoped<DocumentAutoReview>();
builder.Services.AddScoped<RiskLevelService>();
builder.Services.AddScoped<AutoApprovalService>();
builder.Services.AddScoped<PolicyAccountService>();
builder.Services.AddScoped<PolicyIssueService>();
builder.Services.AddScoped<ClaimSphere.Api.Services.Fraud.FraudModel>();
// Customer messages: in the ClaimSphere inbox and by email (Mailpit test inbox by default).
builder.Services.Configure<ClaimSphere.Api.Services.Messages.EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.AddSingleton<ClaimSphere.Api.Services.Messages.EmailQueue>();
builder.Services.AddSingleton<ClaimSphere.Api.Services.Messages.IEmailSender, ClaimSphere.Api.Services.Messages.SmtpEmailSender>();
builder.Services.AddHostedService<ClaimSphere.Api.Services.Messages.EmailBackgroundSender>();
builder.Services.AddScoped<ClaimSphere.Api.Services.Messages.CustomerNotifier>();
// Stage 6: policies whose last term has ended are marked Expired (at start-up, then hourly).
builder.Services.AddHostedService<PolicyExpiryService>();
// Stage 10: sends the outbox to the Eventstream.
if (streaming.Enabled)
{
    builder.Services.Configure<ClaimSphere.Api.Services.Streaming.StreamingOptions>(builder.Configuration.GetSection("Streaming"));
    builder.Services.AddSingleton<ClaimSphere.Api.Services.Streaming.IEventPublisher, ClaimSphere.Api.Services.Streaming.EventstreamPublisher>();
    builder.Services.AddHostedService<ClaimSphere.Api.Services.Streaming.OutboxSender>();
}
// NHTSA's free VIN decoder (C2): only the VIN is sent.
builder.Services.AddHttpClient<IVinDecoder, NhtsaVinDecoder>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ClaimSphere/1.0 (dev)");
});
// Open-Meteo weather history for the evidence check: only a position and a date are sent.
builder.Services.AddHttpClient<IWeatherHistory, OpenMeteoWeatherHistory>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ClaimSphere/1.0 (dev)");
});
builder.Services.AddScoped<DraftDocumentReader>();
builder.Services.AddScoped<IntakeDraftService>();
builder.Services.AddScoped<LateDocumentService>();
builder.Services.AddScoped<DocumentReviewService>();
builder.Services.AddScoped<EvidenceCheckService>();
// Document files live on the API host's disk under <root>/uploads; swap this registration for
// cloud storage. FileStorage:RootPath (absolute, or relative to the content root) lets test and
// verification runs keep their files apart; unset = the content root, as before.
builder.Services.AddSingleton<IFileStorage>(sp =>
{
    var contentRoot = sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
    var configuredRoot = builder.Configuration["FileStorage:RootPath"];
    return new LocalFileStorage(string.IsNullOrWhiteSpace(configuredRoot)
        ? contentRoot
        : Path.Combine(contentRoot, configuredRoot));
});

// Photon (photon.komoot.io) — free, keyless address-autocomplete backend for the Report a
// Claim wizard. A custom User-Agent identifies the app even though Photon doesn't require one.
builder.Services.AddHttpClient<AddressLookupService>(client =>
{
    // Autocomplete and place lookups are suggestions: never keep a page waiting long on them.
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ClaimSphere/1.0 (dev)");
});

// ActivityLogger resolves the current actor from HttpContext.User.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IActivityLogger, ActivityLogger>();

// Allowed web addresses (Cors:AllowedOrigins), rate limits and /health: docs/PRODUCTION-SECURITY-PLAN.md.
builder.Services.AddClaimSphereSecurity(builder.Configuration, builder.Environment);

var app = builder.Build();

// Start-up checks: stop with a clear message now rather than fail on the first request.
using (var checkScope = app.Services.CreateScope())
{
    var database = checkScope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database;
    var databaseName = database.GetDbConnection().Database;
    if (!await database.CanConnectAsync())
    {
        throw new InvalidOperationException(
            $"Cannot open the database '{databaseName}'. Is SQL Server running (docker compose up -d sqlserver), " +
            "and has the database been created (dotnet ef database update, or scripts/demo-db.sh reset)?");
    }

    var pending = (await database.GetPendingMigrationsAsync()).ToList();
    if (pending.Count > 0)
    {
        throw new InvalidOperationException(
            $"The database '{databaseName}' is missing {pending.Count} migration(s), starting with {pending[0]}. " +
            "Run dotnet ef database update in backend/ClaimSphere.Api (or scripts/demo-db.sh reset for a demo database).");
    }

    // Names only; tokens never appear in logs.
    var aiProviders = checkScope.ServiceProvider.GetRequiredService<AiProviderRegistry>();
    foreach (var task in AiTasks.All)
    {
        var available = aiProviders.Available(task);
        if (available.Count == 0)
        {
            app.Logger.LogWarning("No AI is set up for {Task}; its buttons will explain that to the adjuster.", task);
        }
        else
        {
            app.Logger.LogInformation("AI for {Task}: {Providers}", task, string.Join(", ", available.Select(p => p.Name)));
        }
    }

    // Address only; the shared key never appears in logs.
    var reader = checkScope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DocumentReaderOptions>>().Value;
    if (reader.UsesPython)
    {
        app.Logger.LogInformation("Repair estimates are read by the Python document reader at {Url} (C# takes over if it's down).", reader.BaseUrl);
    }
    else if (string.Equals(reader.Engine, "Python", StringComparison.OrdinalIgnoreCase))
    {
        app.Logger.LogWarning("DocumentReader:Engine is Python but its BaseUrl or SharedKey (at least 32 characters) is missing; the C# reader is used.");
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "ClaimSphere API v1");
    });

    using var scope = app.Services.CreateScope();
    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await DbSeeder.SeedAsync(context, scope.ServiceProvider.GetRequiredService<INumberGenerator>());

    // Seeded documents get their files from the repo's sample-documents folder.
    var sampleDocumentsRoot = Path.GetFullPath(Path.Combine(
        app.Environment.ContentRootPath, app.Configuration["SampleDocuments:RootPath"] ?? "../../sample-documents"));
    await DbSeeder.SeedDocumentFilesAsync(
        context, scope.ServiceProvider.GetRequiredService<IFileStorage>(), sampleDocumentsRoot, app.Logger);

    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
    await DbSeeder.SeedIdentityAsync(context, userManager, roleManager);
}

// The "ClaimSphere (automatic)" employee that automatic approvals are recorded under (B3).
using (var systemScope = app.Services.CreateScope())
{
    await AutoApprovalService.EnsureSystemEmployeeAsync(systemScope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
}

// LOB Phase 3: claims from before the money record and status history get theirs rebuilt once.
using (var historyScope = app.Services.CreateScope())
{
    var rebuilt = await ClaimSphere.Api.Services.ClaimMoney.ClaimHistoryBackfill.RunAsync(
        historyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    if (rebuilt > 0)
    {
        app.Logger.LogInformation("Rebuilt the money record and status history of {Count} claim(s).", rebuilt);
    }
}

// Stage 9a: names for the numbers the database stores (ReferenceCodes), kept in step with the code for Fabric's reports.
using (var codesScope = app.Services.CreateScope())
{
    var changed = await ReferenceCodes.SyncAsync(codesScope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    if (changed > 0)
    {
        app.Logger.LogInformation("Brought {Count} name(s) for stored numbers up to date.", changed);
    }
}

// Claims that came in while every eligible adjuster was full get another chance at startup.
using (var retryScope = app.Services.CreateScope())
{
    var assigned = await retryScope.ServiceProvider.GetRequiredService<AssignmentService>()
        .RetryUnassignedAsync(retryScope.ServiceProvider.GetRequiredService<IActivityLogger>());
    if (assigned > 0)
    {
        app.Logger.LogInformation("Assigned {Count} waiting claim(s) at startup.", assigned);
    }
}

// Security headers, error handler, HTTPS, allowed web addresses, CSRF check, sign-in, rate limits, permissions.
app.UseClaimSphereSecurity();

app.MapControllers();
app.MapClaimSphereHealth();

// Risk levels for open claims that don't have one yet (B2b), in the background once the app is
// up: the checks may look things up on the internet, which shouldn't slow the start down.
// Risk:BackfillOnStartup=false turns it off (the browser tests do, to keep their timing steady).
if (app.Configuration.GetValue("Risk:BackfillOnStartup", true))
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
{
    try
    {
        using var riskScope = app.Services.CreateScope();
        await riskScope.ServiceProvider.GetRequiredService<RiskLevelService>().BackfillAsync();
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Working out risk levels for open claims failed; they're worked out when each claim is opened.");
    }
}));

app.Run();
