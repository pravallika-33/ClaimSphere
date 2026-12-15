namespace ClaimSphere.Api.Models;

// Company Repair Benchmark (Policy/Vehicle rules §12): the normal amount ClaimSphere
// supports for one repair category on one vehicle class. A support reference used by
// Evaluation, never an automatic payout. One row per (VehicleClass, RepairCategory).
public class RepairBenchmark
{
    public int Id { get; set; }
    public VehicleClass VehicleClass { get; set; }
    public RepairCategory RepairCategory { get; set; }
    public decimal Amount { get; set; }
}
