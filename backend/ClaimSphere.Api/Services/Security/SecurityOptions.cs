namespace ClaimSphere.Api.Services.Security;

// The settings behind docs/PRODUCTION-SECURITY-PLAN.md: which web addresses may call the API (Cors:AllowedOrigins)
// and how many requests one computer or person may send (RateLimits). No secrets here.
public class SecurityOptions
{
    public string[] AllowedOrigins { get; init; } = [];
    public RateLimitSettings RateLimits { get; init; } = new();

    public static SecurityOptions From(IConfiguration configuration) => new()
    {
        AllowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [],
        RateLimits = configuration.GetSection("RateLimits").Get<RateLimitSettings>() ?? new(),
    };
}

// Off only for the browser tests (scripts/e2e.sh), which sign in many times from one computer.
public class RateLimitSettings
{
    public bool Enabled { get; init; } = true;
    public RateLimit Login { get; init; } = new() { PermitLimit = 10, WindowMinutes = 1 };
    public RateLimit Register { get; init; } = new() { PermitLimit = 5, WindowMinutes = 10 };
    public RateLimit ForgotPassword { get; init; } = new() { PermitLimit = 5, WindowMinutes = 15 };
    public RateLimit ResetPassword { get; init; } = new() { PermitLimit = 10, WindowMinutes = 15 };
    public RateLimit Upload { get; init; } = new() { PermitLimit = 30, WindowMinutes = 10 };
}

public class RateLimit
{
    public int PermitLimit { get; init; }
    public int WindowMinutes { get; init; }
}
