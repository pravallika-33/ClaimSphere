namespace ClaimSphere.Api.Models;

// A kind of damaged home item and its typical lifespan (LOB Phase 4c), like the car repair benchmarks.
// ForCoverage is Dwelling for parts of a building (also used for Other Structures) or PersonalProperty
// for belongings. No lifespan = no wear (cleaning, labor, food).
public class ItemLifespan
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CoverageType ForCoverage { get; set; }
    public int? LifespanYears { get; set; }
    public int SortOrder { get; set; }
}
