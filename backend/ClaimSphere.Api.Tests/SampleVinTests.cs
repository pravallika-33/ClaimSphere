using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Xunit;

namespace ClaimSphere.Api.Tests;

// "Use a sample VIN": always a valid VIN of a real model, never one a car in ClaimSphere has.
public class SampleVinTests
{
    [Fact]
    public async Task Sample_vins_pass_every_check_and_are_never_already_used()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        // The next VIN this random sequence would give is already on a car: it's skipped.
        var (first, _) = await SampleVins.NextAsync(context, new Random(1));
        seed.VehicleA.VIN = first;
        context.SaveChanges();

        var (vin, car) = await SampleVins.NextAsync(context, new Random(1));

        Assert.NotEqual(first, vin);
        Assert.True(VinRules.IsWellFormed(vin) && VinRules.CheckDigitIsRight(vin));
        Assert.Contains(SampleVins.Models, m => m.Car == car && vin.StartsWith(m.Prefix[..8]));
        Assert.All(SampleVins.Models, m => Assert.True(VinRules.CheckDigitIsRight(SampleVins.Make(m.Prefix, 123456))));
        Assert.Equal("2T3RWRFV4PW753159", SampleVins.Make("2T3RWRFV0PW", 753159));   // checked against the decoder
    }
}
