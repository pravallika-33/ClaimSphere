using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Tests;

// Stage 9a: names for the stored numbers (ReferenceCodes), the lookup Fabric's reports turn numbers into words with.
public class ReferenceCodeTests
{
    [Fact]
    public void Every_value_of_every_stored_enum_has_a_name()
    {
        using var context = TestDb.Create();
        var codes = ReferenceCodes.All(context.Model).ToDictionary(c => (c.Kind, c.Code));

        var stored = ReferenceCodes.StoredEnums(context.Model);
        Assert.Contains(typeof(ClaimStatus), stored);
        Assert.Contains(typeof(ProductFamily), stored);   // EmployeeSpecialties.Family
        Assert.Contains(typeof(Gender), stored);          // a nullable column
        foreach (var type in stored)
        {
            foreach (var value in Enum.GetValues(type).Cast<Enum>())
            {
                Assert.True(codes.TryGetValue((type.Name, Convert.ToInt32(value)), out var code), $"{type.Name}.{value} has no name");
                Assert.False(string.IsNullOrWhiteSpace(code!.Name));
            }
        }
    }

    [Theory]
    [InlineData(ClaimStatus.SettlementInProgress, "ClaimStatus", 6, "Settlement in progress")]
    [InlineData(ClaimStatus.WaitingForDocuments, "ClaimStatus", 0, "Waiting for documents")]
    [InlineData(ProductLine.GeneralLiability, "ProductLine", 6, "General Liability")]
    [InlineData(PolicyStatus.NotRenewed, "PolicyStatus", 3, "Not renewed")]
    [InlineData(CoverageType.RoadsideMobility, "CoverageType", 4, "Roadside & Mobility")]
    [InlineData(ReserveBucket.ALAE, "ReserveBucket", 1, "ALAE (defence)")]
    [InlineData(ProductFamily.WorkersComp, "ProductFamily", 3, "Workers' Comp")]
    [InlineData(IncidentType.WorkplaceInjury, "IncidentType", 15, "Workplace injury")]
    [InlineData(VehicleClass.EV, "VehicleClass", 2, "EV")]
    public void Names_read_as_the_app_shows_them(Enum value, string kind, int code, string name)
    {
        using var context = TestDb.Create();
        var row = ReferenceCodes.All(context.Model).Single(c => c.Kind == kind && c.Code == code);
        Assert.Equal(name, row.Name);
        Assert.Equal(name, ReferenceCodes.Name(value));
    }

    [Fact]
    public void Each_product_carries_its_family()
    {
        using var context = TestDb.Create();
        var products = ReferenceCodes.All(context.Model).Where(c => c.Kind == nameof(ProductLine)).ToList();

        Assert.Equal(Enum.GetValues<ProductLine>().Length, products.Count);
        foreach (var product in Enum.GetValues<ProductLine>())
        {
            Assert.Equal((int)BusinessNumbers.FamilyOf(product), products.Single(p => p.Code == (int)product).GroupCode);
        }
        Assert.All(ReferenceCodes.All(context.Model).Where(c => c.Kind != nameof(ProductLine)), c => Assert.Null(c.GroupCode));
    }

    [Fact]
    public async Task Filling_twice_changes_nothing_the_second_time()
    {
        using var context = TestDb.Create();

        var first = await ReferenceCodes.SyncAsync(context);
        var second = await ReferenceCodes.SyncAsync(context);

        Assert.Equal(ReferenceCodes.All(context.Model).Count, first);
        Assert.Equal(0, second);
        Assert.Equal(first, await context.ReferenceCodes.CountAsync());
    }

    [Fact]
    public async Task A_changed_name_is_fixed_and_a_stale_one_removed()
    {
        using var context = TestDb.Create();
        await ReferenceCodes.SyncAsync(context);
        var closed = await context.ReferenceCodes.SingleAsync(c => c.Kind == nameof(ClaimStatus) && c.Code == (int)ClaimStatus.Closed);
        closed.Name = "Finished";
        context.ReferenceCodes.Add(new ReferenceCode { Kind = nameof(ClaimStatus), Code = 99, Name = "No longer in the code" });
        await context.SaveChangesAsync();

        Assert.Equal(2, await ReferenceCodes.SyncAsync(context));

        context.ChangeTracker.Clear();
        Assert.Equal("Closed", (await context.ReferenceCodes.SingleAsync(c => c.Kind == nameof(ClaimStatus) && c.Code == (int)ClaimStatus.Closed)).Name);
        Assert.False(await context.ReferenceCodes.AnyAsync(c => c.Code == 99));
    }
}
