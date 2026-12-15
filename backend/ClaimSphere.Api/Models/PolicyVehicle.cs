namespace ClaimSphere.Api.Models;

// Which vehicles a policy insures — lets one policy cover several vehicles.
public class PolicyVehicle
{
    public int Id { get; set; }

    public int PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;

    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    // When the car is covered by this policy (C2). Null = from the policy's start / to its end.
    public DateOnly? CoveredFrom { get; set; }
    public DateOnly? CoveredUntil { get; set; }

    public bool CoversOn(DateOnly date) => (CoveredFrom is null || date >= CoveredFrom) && (CoveredUntil is null || date <= CoveredUntil);
}
