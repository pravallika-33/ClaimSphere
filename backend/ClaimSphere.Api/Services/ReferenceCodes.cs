using System.Text.RegularExpressions;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.LossRuns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ClaimSphere.Api.Services;

// Stage 9a: names for the numbers the database stores, for Fabric's reports (docs/STAGE9-FABRIC-PLAN.md). Every enum
// stored in a column is found from the database model, so a new one can't be forgotten. Names follow the loss run's
// wording, so Fabric's loss run reads the same as the app's; the rest come from the code name ("WorkplaceInjury" →
// "Workplace injury"). The table is brought in step at every start-up.
public static class ReferenceCodes
{
    public static IReadOnlyList<Type> StoredEnums(IModel model) =>
        model.GetEntityTypes()
            .SelectMany(e => e.GetProperties())
            .Select(p => Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType)
            .Where(t => t.IsEnum)
            .Distinct()
            .OrderBy(t => t.Name)
            .ToList();

    public static List<ReferenceCode> All(IModel model) =>
        StoredEnums(model)
            .SelectMany(type => Enum.GetValues(type).Cast<Enum>().Select(value => new ReferenceCode
            {
                Kind = type.Name,
                Code = Convert.ToInt32(value),
                Name = Name(value),
                GroupCode = value is ProductLine product ? (int)BusinessNumbers.FamilyOf(product) : null,
            }))
            .ToList();

    public static string Name(Enum value) => value switch
    {
        ClaimStatus status => LossRunService.StatusLabel(status),
        PolicyStatus status => LossRunService.PolicyStatusLabel(status),
        ProductLine product => LossRunService.ProductLabel(product),
        CoverageType coverage => CoverageComponents.Label(coverage),
        ProductFamily.WorkersComp => "Workers' Comp",
        ReserveBucket.ALAE => "ALAE (defence)",
        ReserveBucket.Indemnity => "Indemnity (wages)",
        ReserveBucket.ACV => "Paid now (ACV)",
        ReserveBucket.RecoverableDepreciation => "Held back (depreciation)",
        _ => Words(value.ToString()),
    };

    // "WaitingForDocuments" → "Waiting for documents"; short forms stay as they are ("ALAE", "EV").
    private static string Words(string code) =>
        string.Join(" ", Regex.Split(code, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")
            .Select((word, i) => i == 0 || word.All(char.IsUpper) ? word : word.ToLowerInvariant()));

    // Adds missing names, fixes changed ones and removes those no longer in the code. Returns how many rows changed.
    public static async Task<int> SyncAsync(ApplicationDbContext context)
    {
        var wanted = All(context.Model).ToDictionary(c => (c.Kind, c.Code));
        var changed = 0;
        foreach (var row in await context.ReferenceCodes.ToListAsync())
        {
            if (!wanted.Remove((row.Kind, row.Code), out var want))
            {
                context.ReferenceCodes.Remove(row);
                changed++;
            }
            else if (row.Name != want.Name || row.GroupCode != want.GroupCode)
            {
                row.Name = want.Name;
                row.GroupCode = want.GroupCode;
                changed++;
            }
        }
        context.ReferenceCodes.AddRange(wanted.Values);
        changed += wanted.Count;
        if (changed > 0) await context.SaveChangesAsync();
        return changed;
    }
}
