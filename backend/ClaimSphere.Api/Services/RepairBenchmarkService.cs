using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Backend-authoritative Company Repair Benchmark lookup (Policy/Vehicle rules §12).
// Evaluation uses the claim vehicle's class; a missing benchmark returns null so the
// caller can route the line to review instead of guessing an amount.
public class RepairBenchmarkService
{
    private readonly ApplicationDbContext _context;

    public RepairBenchmarkService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<decimal?> GetAsync(VehicleClass vehicleClass, RepairCategory category) =>
        await _context.RepairBenchmarks
            .AsNoTracking()
            .Where(b => b.VehicleClass == vehicleClass && b.RepairCategory == category)
            .Select(b => (decimal?)b.Amount)
            .FirstOrDefaultAsync();
}
