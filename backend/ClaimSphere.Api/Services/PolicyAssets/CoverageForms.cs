using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

// How the New policy form asks for each coverage (LOB Phase 4a): its name and description, whether the
// standard set includes it, and its amount fields with standard values. Field keys match IssueCoverageInput.
// A field may be suggested as a share of Dwelling (Homeowners B, C, D).
public static class CoverageForms
{
    public static CoverageFormItem For(CoverageType type) => type switch
    {
        CoverageType.Collision => Item(type, "Damage to your insured vehicle from a collision with another vehicle or object.", true,
            Money("deductible", "Deductible ($)", 500), Money("limit", "Limit ($)", 50000)),
        CoverageType.Comprehensive => Item(type, "Non-collision damage such as theft, vandalism, weather events, or falling objects.", true,
            Money("deductible", "Deductible ($)", 500), Money("limit", "Limit ($)", 50000)),
        CoverageType.PropertyDamageLiability => Item(type, "Damage you cause to another person's property.", true,
            Money("perAccidentLimit", "Per accident ($)", 50000)),
        CoverageType.BodilyInjuryLiability => Item(type, "Injury-related costs for other people when you are responsible.", true,
            Money("perPersonLimit", "Per person ($)", 50000), Money("perAccidentLimit", "Per accident ($)", 100000)),
        CoverageType.RoadsideMobility => Item(type, "Towing and temporary transportation after a covered event, up to one benefit cap.", true,
            Money("limit", "Benefit cap ($)", 500)),

        CoverageType.Dwelling => Item(type, "The house itself.", true,
            Money("limit", "Limit ($)", 340000), Money("deductible", "Deductible ($)", 1000),
            Choice("extendedReplacementPercent", "Extended replacement cost", "0",
                ("0", "None"), ("25", "+25% above the limit"), ("50", "+50% above the limit"))) with
            { Note = "The policy has one deductible, set here." },
        CoverageType.OtherStructures => Item(type, "Garage, fence, shed and other buildings on the property.", true,
            Money("limit", "Limit ($)", 34000, suggestPercentOfDwelling: 10)),
        CoverageType.PersonalProperty => Item(type, "Belongings: furniture, clothes, electronics.", true,
            Money("limit", "Limit ($)", 170000, suggestPercentOfDwelling: 50),
            Choice("settlementBasis", "Belongings paid at", "0", ("0", "Replacement cost"), ("1", "Actual cash value"))),
        CoverageType.LossOfUse => Item(type, "Hotel or rent while the home can't be lived in.", true,
            Money("limit", "Limit ($)", 68000, suggestPercentOfDwelling: 20), Number("limitMonths", "Pays for up to (months)", 24)),
        CoverageType.PersonalLiability => Item(type, "Someone else's injury or property the holder is responsible for.", true,
            Money("perAccidentLimit", "Per occurrence ($)", 300000)),
        CoverageType.MedicalPayments => Item(type, "Small medical bills of guests hurt at the home, whoever was at fault.", true,
            Money("perPersonLimit", "Per person ($)", 5000)),
        _ => Item(type, "", false),
    };

    private static CoverageFormItem Item(CoverageType type, string description, bool included, params CoverageFormField[] fields) =>
        new(type, CoverageComponents.Label(type), description, included, fields.ToList(), null);

    private static CoverageFormField Money(string key, string label, decimal standard, int? suggestPercentOfDwelling = null) =>
        new(key, label, "money", standard.ToString(System.Globalization.CultureInfo.InvariantCulture), null, suggestPercentOfDwelling);

    private static CoverageFormField Number(string key, string label, int standard) =>
        new(key, label, "number", standard.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null);

    private static CoverageFormField Choice(string key, string label, string standard, params (string Value, string Label)[] options) =>
        new(key, label, "choice", standard, options.Select(o => new CoverageFormOption(o.Value, o.Label)).ToList(), null);
}

public record CoverageFormItem(CoverageType Type, string Name, string Description, bool Included, List<CoverageFormField> Fields, string? Note);

public record CoverageFormField(string Key, string Label, string Kind, string Standard, List<CoverageFormOption>? Options, int? SuggestPercentOfDwelling);

public record CoverageFormOption(string Value, string Label);
