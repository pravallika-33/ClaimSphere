namespace ClaimSphere.Api.Models;

// A customer asking to add a car to their policy or take one off (C2). ClaimSphere checks it and
// applies it at once when every check passes; otherwise a senior adjuster decides. Kept as
// history either way.
public class VehicleRequest
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;

    public VehicleRequestKind Kind { get; set; }
    public VehicleRequestStatus Status { get; set; }

    // Adding: what the customer gave and what the VIN decoded to.
    public string? Vin { get; set; }
    public string? LicensePlate { get; set; }
    public int? Year { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? BodyType { get; set; }
    public VehicleClass? VehicleClass { get; set; }
    public decimal? VehicleValue { get; set; }
    public DateOnly? StartDate { get; set; }

    // Removing: which car, from when.
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public DateOnly? EndDate { get; set; }

    public string ChecksJson { get; set; } = "[]";   // VehicleCheck list
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

    public string? DecisionReason { get; set; }        // the customer sees it
    public DateTime? DecidedAt { get; set; }
    public int? DecidedByEmployeeId { get; set; }
    public Employee? DecidedByEmployee { get; set; }
}
