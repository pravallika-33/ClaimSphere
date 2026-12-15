namespace ClaimSphere.Api.Models;

// The business insured by a commercial policy (stage 5): Commercial Auto, the Liability products and
// Workers' Comp. One per policy; the policy's customer is the contact person.
public class InsuredBusiness
{
    public int Id { get; set; }
    public int PolicyId { get; set; }

    public string LegalName { get; set; } = string.Empty;
    public string Industry { get; set; } = string.Empty;
    public int Employees { get; set; }
    public decimal AnnualRevenue { get; set; }
    public decimal? AnnualPayroll { get; set; }   // Workers' Comp
    public string State { get; set; } = string.Empty;   // 2 letters

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
