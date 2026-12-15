using ClaimSphere.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Valid VINs for trying ClaimSphere out (development only): the first eleven characters of real
// models, which the VIN decoder recognises, a random serial number and the right check digit.
// A VIN already on a car in ClaimSphere is never handed out.
public static class SampleVins
{
    // Manufacturer, model and year characters (the 9th, the check digit, is filled in).
    public static readonly (string Prefix, string Car)[] Models =
    {
        ("2T3RWRFV0PW", "2023 Toyota RAV4"), ("1HGCV1F30MA", "2021 Honda Accord"), ("1FMCU9J90NU", "2022 Ford Escape"),
        ("4T1G11AK0PU", "2023 Toyota Camry"), ("2HGFE2F50NH", "2022 Honda Civic"), ("5YJ3E1EA0PF", "2023 Tesla Model 3"),
        ("1N4BL4BV0NN", "2022 Nissan Altima"), ("KM8KN4AE0PU", "2023 Hyundai Ioniq 5"), ("2GNAXKEV0N6", "2022 Chevrolet Equinox"),
        ("4S4BTAFC0M3", "2021 Subaru Outback"), ("1C4RJFAG0MC", "2021 Jeep Grand Cherokee"), ("3MW5R1J00M8", "2021 BMW 330i"),
        ("WBA53BH00NC", "2022 BMW 530i"), ("JTDKAMFU0N3", "2022 Toyota Prius"),
    };

    public static string Make(string prefix, int serial)
    {
        var vin = prefix + serial.ToString("D6");
        return vin[..8] + VinRules.CheckDigit(vin) + vin[9..];
    }

    public static async Task<(string Vin, string Car)> NextAsync(ApplicationDbContext context, Random? random = null)
    {
        random ??= Random.Shared;
        var used = (await context.Vehicles.AsNoTracking().Select(v => v.VIN).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var (prefix, car) = Models[random.Next(Models.Length)];
            var vin = Make(prefix, random.Next(100000, 1000000));
            if (!used.Contains(vin)) return (vin, car);
        }
    }
}
