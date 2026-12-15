using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace ClaimSphere.Api.Services.Security;

// Everything from docs/PRODUCTION-SECURITY-PLAN.md that sits around the controllers: lockout rules, the allowed web
// addresses, rate limits, security headers, the error handler and /health. Program.cs and the tests call the same
// methods, so the tests check the real set-up.
public static class SecuritySetup
{
    public const string CorsPolicy = "AllowFrontend";
    public const string LoginPolicy = "login";
    public const string RegisterPolicy = "register";
    public const string ForgotPasswordPolicy = "forgot-password";
    public const string ResetPasswordPolicy = "reset-password";
    public const string UploadPolicy = "upload";

    public const int MaxFailedSignIns = 5;
    public static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);

    public const string LockedMessage = "Too many sign-in attempts. Please wait 15 minutes, or reset your password.";
    public const string TooManyRequestsMessage = "Too many attempts. Please wait a minute and try again.";

    // 5 wrong passwords in a row lock the account for 15 minutes (decision S1). On for every account, including
    // ones created before this change: Identity's CreateAsync has always turned lockout on for new accounts.
    public static void ConfigureLockout(IdentityOptions options)
    {
        options.Lockout.MaxFailedAccessAttempts = MaxFailedSignIns;
        options.Lockout.DefaultLockoutTimeSpan = LockoutTime;
        options.Lockout.AllowedForNewUsers = true;
    }

    public static IServiceCollection AddClaimSphereSecurity(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        var options = SecurityOptions.From(configuration);
        if (environment.IsProduction() && options.AllowedOrigins.Length == 0)
        {
            throw new InvalidOperationException(
                "Cors:AllowedOrigins is empty. Set it to the ClaimSphere website's address (for example " +
                "https://claimsphere.example) in appsettings.Production.json or as Cors__AllowedOrigins__0.");
        }

        services.AddCors(cors => cors.AddPolicy(CorsPolicy, policy =>
            policy.WithOrigins(options.AllowedOrigins).AllowAnyMethod().AllowAnyHeader().AllowCredentials()));

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (rejected, cancellationToken) =>
            {
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    rejected.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }
                await rejected.HttpContext.Response.WriteAsJsonAsync(new { message = TooManyRequestsMessage }, cancellationToken);
            };

            var limits = options.RateLimits;
            AddPolicy(limiter, LoginPolicy, limits.Login, ByComputer, limits.Enabled);
            AddPolicy(limiter, RegisterPolicy, limits.Register, ByComputer, limits.Enabled);
            AddPolicy(limiter, ForgotPasswordPolicy, limits.ForgotPassword, ByComputer, limits.Enabled);
            AddPolicy(limiter, ResetPasswordPolicy, limits.ResetPassword, ByComputer, limits.Enabled);
            AddPolicy(limiter, UploadPolicy, limits.Upload, ByPerson, limits.Enabled);
        });

        // A slow or unreachable database answers "Unhealthy" after 5 seconds instead of waiting for every retry.
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [], timeout: TimeSpan.FromSeconds(5));
        return services;
    }

    // The request pipeline up to the controllers, in this order: security headers, the error handler, HTTPS, the
    // allowed web addresses, the CSRF header check, sign-in, rate limits, permissions.
    public static WebApplication UseClaimSphereSecurity(this WebApplication app)
    {
        // Added when the answer is sent, so error answers (whose headers the error handler clears) get them too.
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                // Only the API's answers (data and document files): the Swagger page in Development needs its scripts.
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                }
                return Task.CompletedTask;
            });
            await next();
        });

        // The same in Development and Production (decision S5): the details go to the log, never to the browser.
        app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = WriteServerErrorAsync });

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }
        app.UseHttpsRedirection();

        app.UseCors(CorsPolicy);

        // CSRF defense-in-depth alongside the SameSite=Strict auth cookie: a cross-site form
        // or script cannot set a custom header on its request, so requiring one on every
        // state-changing call blocks forged requests even if SameSite were ever relaxed.
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var isStateChanging = HttpMethods.IsPost(method) || HttpMethods.IsPut(method)
                || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

            if (isStateChanging && context.Request.Headers["X-Requested-With"] != "ClaimSphere")
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

        app.UseAuthentication();
        // After sign-in, so uploads can be counted per person.
        app.UseRateLimiter();
        app.UseAuthorization();
        return app;
    }

    // "Healthy" (200) or "Unhealthy" (503), nothing else; open to anyone (decision S7).
    public static IEndpointConventionBuilder MapClaimSphereHealth(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapHealthChecks("/health").AllowAnonymous();

    // Sign-in pages are counted per computer; uploads per signed-in person (several people can share one office).
    public static string ByComputer(HttpContext context) =>
        "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    public static string ByPerson(HttpContext context)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return userId is null ? ByComputer(context) : "user:" + userId;
    }

    private static void AddPolicy(RateLimiterOptions limiter, string name, RateLimit limit, Func<HttpContext, string> key,
        bool enabled) =>
        limiter.AddPolicy(name, context => enabled
            ? RateLimitPartition.GetFixedWindowLimiter(key(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit.PermitLimit,
                Window = TimeSpan.FromMinutes(limit.WindowMinutes),
                QueueLimit = 0,
            })
            : RateLimitPartition.GetNoLimiter("off"));

    private static async Task WriteServerErrorAsync(HttpContext context)
    {
        var reference = context.TraceIdentifier;
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ClaimSphere.Errors")
            .LogError(error, "Unexpected error on {Method} {Path}; reference {Reference}",
                context.Request.Method, context.Request.Path, reference);

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            message = "Something went wrong on our side. Please try again. If it keeps happening, quote reference "
                + reference + ".",
            reference,
        });
    }
}
