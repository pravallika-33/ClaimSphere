using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ClaimSphere.Api.Services;

// Policy and claim numbers: each product has its own prefix and counter (PA01… Personal Auto, PH01…
// Homeowners, GL01… General Liability, …) and every claim is CL01…, whatever the product. At least two
// digits, then they keep growing (PA99, PA100).
public interface INumberGenerator
{
    Task<string> NextPolicyNumberAsync(ProductLine product);
    Task<string> NextClaimNumberAsync();
}

// One product: its family, policy number prefix and SQL Server sequence.
public record ProductInfo(ProductLine Product, ProductFamily Family, string PolicyPrefix, string PolicySequence);

public static class BusinessNumbers
{
    // SQL Server sequences: Auto, Home and Claim by the Phase1Numbering migration, the rest by
    // Lob0ProductLineAndCoverageDefinitions.
    public const string AutoPolicySequence = "AutoPolicyNumbers";
    public const string HomePolicySequence = "HomePolicyNumbers";
    public const string ClaimSequence = "ClaimNumbers";

    public const string AutoPolicyPrefix = "PA";
    public const string HomePolicyPrefix = "PH";
    public const string ClaimPrefix = "CL";

    public static readonly IReadOnlyDictionary<ProductLine, ProductInfo> Products = new[]
    {
        new ProductInfo(ProductLine.Auto, ProductFamily.Auto, AutoPolicyPrefix, AutoPolicySequence),
        new ProductInfo(ProductLine.CommercialAuto, ProductFamily.Auto, "CA", "CommercialAutoPolicyNumbers"),
        new ProductInfo(ProductLine.Homeowners, ProductFamily.Property, HomePolicyPrefix, HomePolicySequence),
        new ProductInfo(ProductLine.DwellingFire, ProductFamily.Property, "DF", "DwellingFirePolicyNumbers"),
        new ProductInfo(ProductLine.Renters, ProductFamily.Property, "RT", "RentersPolicyNumbers"),
        new ProductInfo(ProductLine.Condo, ProductFamily.Property, "CO", "CondoPolicyNumbers"),
        new ProductInfo(ProductLine.GeneralLiability, ProductFamily.Liability, "GL", "GeneralLiabilityPolicyNumbers"),
        new ProductInfo(ProductLine.ProfessionalLiability, ProductFamily.Liability, "PL", "ProfessionalLiabilityPolicyNumbers"),
        new ProductInfo(ProductLine.Cyber, ProductFamily.Liability, "CY", "CyberPolicyNumbers"),
        new ProductInfo(ProductLine.EmploymentPractices, ProductFamily.Liability, "EP", "EmploymentPracticesPolicyNumbers"),
        new ProductInfo(ProductLine.DirectorsAndOfficers, ProductFamily.Liability, "DO", "DirectorsAndOfficersPolicyNumbers"),
        new ProductInfo(ProductLine.MedicalMalpractice, ProductFamily.Liability, "MM", "MedicalMalpracticePolicyNumbers"),
        new ProductInfo(ProductLine.WorkersComp, ProductFamily.WorkersComp, "WC", "WorkersCompPolicyNumbers"),
    }.ToDictionary(p => p.Product);

    public static ProductFamily FamilyOf(ProductLine product) => Products[product].Family;

    public static string PolicyPrefix(ProductLine product) => Products[product].PolicyPrefix;

    public static string PolicySequence(ProductLine product) => Products[product].PolicySequence;

    public static string Format(string prefix, long number) => $"{prefix}{number:00}";
}

// Numbers come from SQL Server sequences, so two requests at the same moment never get the same one.
// A number taken by a save that then fails is simply skipped.
public class SqlNumberGenerator : INumberGenerator
{
    private readonly ApplicationDbContext _context;

    public SqlNumberGenerator(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<string> NextPolicyNumberAsync(ProductLine product) =>
        BusinessNumbers.Format(BusinessNumbers.PolicyPrefix(product), await NextAsync(BusinessNumbers.PolicySequence(product)));

    public async Task<string> NextClaimNumberAsync() =>
        BusinessNumbers.Format(BusinessNumbers.ClaimPrefix, await NextAsync(BusinessNumbers.ClaimSequence));

    // Plain ADO.NET: NEXT VALUE FOR isn't allowed inside the subquery EF wraps around a composed query.
    private async Task<long> NextAsync(string sequence)
    {
        await _context.Database.OpenConnectionAsync();
        try
        {
            await using var command = _context.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [dbo].[{sequence}]";
            command.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction();
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }
        finally
        {
            await _context.Database.CloseConnectionAsync();
        }
    }
}
