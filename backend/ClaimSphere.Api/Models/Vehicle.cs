namespace ClaimSphere.Api.Models;

// A customer-owned vehicle (Policy/Vehicle rules §2). Insured by one or more policies
// through PolicyVehicle; every claim names the specific vehicle involved.
public class Vehicle
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    public int Year { get; set; }
    public string Make { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;

    // Synthetic training values, never real vehicle data.
    public string VIN { get; set; } = string.Empty;
    public string LicensePlate { get; set; } = string.Empty;

    // Selects the Company Repair Benchmark row set used in Evaluation.
    public VehicleClass VehicleClass { get; set; }

    // Fictional reference value for the potential-total-loss guardrail — not a benchmark
    // and not a coverage limit.
    public decimal VehicleValue { get; set; }

    public ICollection<PolicyVehicle> PolicyVehicles { get; set; } = new List<PolicyVehicle>();

    public string DisplayName => $"{Year} {Make} {Model}";
}
