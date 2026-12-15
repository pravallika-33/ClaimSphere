namespace ClaimSphere.Api.Services;

// Settings for the risk signals (B2). "Risk" section of appsettings.json.
public class RiskOptions
{
    public const string SectionName = "Risk";

    // ClaimSphere's network of repair shops: an estimate from one of them is never flagged as
    // coming from an unknown shop.
    public List<string> KnownShops { get; set; } = new();
}
