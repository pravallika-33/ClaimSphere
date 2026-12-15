namespace ClaimSphere.Api.Models;

// Which coverages a product offers (LOB_EXPANSION_PLAN.md §9.2): data, not code, so a coverage can be
// switched on for a product from a given date. A policy is issued with one row per definition that is
// active and in effect on its start date. A product with no definitions can't be issued yet.
public class CoverageDefinition
{
    public CoverageType CoverageType { get; set; }
    public ProductLine ProductLine { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateOnly EffectiveDate { get; set; }
}
