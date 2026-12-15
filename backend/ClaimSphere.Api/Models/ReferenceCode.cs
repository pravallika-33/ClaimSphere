namespace ClaimSphere.Api.Models;

// Stage 9a: the name of one number the database stores, e.g. ClaimStatus 6 = "Settlement in progress", so Fabric's
// reports can show words. Written by the app at start-up (Services/ReferenceCodes.cs), never by hand.
public class ReferenceCode
{
    // The enum's name: ClaimStatus, ProductLine, …
    public string Kind { get; set; } = string.Empty;
    public int Code { get; set; }
    public string Name { get; set; } = string.Empty;
    // Products only: the code of their family (ProductFamily), e.g. General Liability → 2 (Liability).
    public int? GroupCode { get; set; }
}
