namespace ClaimSphere.Api.Models;

// Which kind of claim an adjuster handles (LOB_EXPANSION_PLAN.md §9.3): one row per product family.
// A new claim goes only to adjusters with its family; then the usual rules (senior, least busy, capacity).
public class EmployeeSpecialty
{
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public ProductFamily Family { get; set; }
}
