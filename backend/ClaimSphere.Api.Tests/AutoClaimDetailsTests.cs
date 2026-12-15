using System.Text.Json;
using System.Text.Json.Serialization;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// LOB Phase 1: an Auto claim's car and incident facts live in AutoClaimDetails, are loaded with
// the claim, and the claim's JSON for the screens keeps the same fields as before.
public class AutoClaimDetailsTests
{
    private static Claim NewClaim(TestSeed seed) => new()
    {
        Auto = new AutoClaimDetails
        {
            Vehicle = seed.VehicleA, OwnVehicleDamaged = true, OtherPropertyDamaged = true,
            OtherPersonInjured = false, NeededTowingOrRental = true, DamagedArea = "Rear",
        },
        ClaimNumber = "CL-AUTO-1", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
        IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
        IncidentDescription = "Rear-ended.", IncidentDate = new DateOnly(2026, 9, 1), IncidentTime = new TimeOnly(9, 0),
        IncidentLocation = "Edison, NJ", EstimatedLossAmount = 2000m, Status = ClaimStatus.New,
    };

    [Fact]
    public async Task An_auto_claims_details_are_saved_and_loaded_with_the_claim()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = NewClaim(seed);
        context.Claims.Add(claim);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var loaded = await context.Claims.Include(c => c.Auto!.Vehicle).SingleAsync(c => c.Id == claim.Id);

        Assert.NotNull(loaded.Auto);
        Assert.Equal(seed.VehicleA.Id, loaded.Auto!.VehicleId);
        Assert.Equal(seed.VehicleA.VIN, loaded.Auto.Vehicle.VIN);
        Assert.Equal((true, true, false, true, "Rear"),
            (loaded.Auto.OwnVehicleDamaged, loaded.Auto.OtherPropertyDamaged, loaded.Auto.OtherPersonInjured,
                loaded.Auto.NeededTowingOrRental, loaded.Auto.DamagedArea));
    }

    [Fact]
    public async Task The_claims_json_keeps_the_fields_the_screens_read()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = NewClaim(seed);
        context.Claims.Add(claim);
        await context.SaveChangesAsync();

        // The same settings as the API (web defaults: camelCase; cycles ignored).
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReferenceHandler = ReferenceHandler.IgnoreCycles };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(claim, options));
        var root = json.RootElement;

        Assert.Equal(seed.VehicleA.Id, root.GetProperty("vehicleId").GetInt32());
        Assert.Equal(seed.VehicleA.VIN, root.GetProperty("vehicle").GetProperty("vin").GetString());
        Assert.True(root.GetProperty("ownVehicleDamaged").GetBoolean());
        Assert.True(root.GetProperty("otherPropertyDamaged").GetBoolean());
        Assert.False(root.GetProperty("otherPersonInjured").GetBoolean());
        Assert.True(root.GetProperty("neededTowingOrRental").GetBoolean());
        Assert.Equal("Rear", root.GetProperty("damagedArea").GetString());
        Assert.False(root.TryGetProperty("auto", out _));
        Assert.False(root.TryGetProperty("vehicleForDisplay", out _));
    }

    [Fact]
    public async Task Deleting_a_claim_removes_its_details_but_not_the_car()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = NewClaim(seed);
        context.Claims.Add(claim);
        await context.SaveChangesAsync();

        context.Claims.Remove(claim);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Assert.False(await context.Claims.AnyAsync(c => c.Id == claim.Id));
        Assert.True(await context.Vehicles.AnyAsync(v => v.Id == seed.VehicleA.Id));
    }
}
