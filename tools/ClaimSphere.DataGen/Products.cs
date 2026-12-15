using ClaimSphere.Api.Models;

namespace ClaimSphere.DataGen;

// Each product's coverages and yearly premium, from what is insured: realistic ranges, same coverage names and
// amount fields as the app's New policy form (CoverageForms) and the stage 5 coverage lists.
public static class Products
{
    public sealed record Coverage(CoverageType Type, bool Included = true, decimal? Limit = null, decimal? Deductible = null,
        decimal? PerPerson = null, decimal? PerAccident = null, decimal? Aggregate = null, int? Months = null,
        int? ExtendedReplacementPercent = null, SettlementBasis? Settlement = null);

    // What a policy insures, as far as its price and limits depend on it.
    public sealed record Subject(string State, int Cars = 0, bool LuxuryOrEv = false, decimal HomeValue = 0m,
        decimal Revenue = 0m, decimal Payroll = 0m, int Staff = 0);

    // Claims-made products: a claim must be made during the policy, about something after its retroactive date.
    public static bool IsClaimsMade(ProductLine product) => product is ProductLine.ProfessionalLiability or ProductLine.EmploymentPractices
        or ProductLine.DirectorsAndOfficers or ProductLine.MedicalMalpractice or ProductLine.Cyber;

    private static decimal StateFactor(string state) => state switch { "NJ" => 1.15m, "NY" => 1.2m, "PA" => 0.95m, _ => 1.05m };

    public static (decimal Premium, List<Coverage> Coverages) Shape(ProductLine product, Subject s, Dice dice)
    {
        var f = StateFactor(s.State);
        decimal P(decimal amount) => Dice.Round(amount * f * dice.Between(0.85m, 1.15m), 10m);
        var deductible = dice.Weighted((500m, 55), (1000m, 35), (2500m, 10));
        switch (product)
        {
            case ProductLine.Auto:
            {
                var limit = dice.Weighted((50000m, 50), (75000m, 25), (100000m, 25));
                var (person, accident) = dice.Weighted(((50000m, 100000m), 55), ((100000m, 300000m), 35), ((250000m, 500000m), 10));
                var roadside = dice.Chance(0.8);
                var perCar = s.LuxuryOrEv ? 1500m : 1150m;
                return (P(perCar * s.Cars * (s.Cars > 1 ? 0.9m : 1m)), new()
                {
                    new(CoverageType.Collision, Limit: limit, Deductible: deductible),
                    new(CoverageType.Comprehensive, Included: dice.Chance(0.9), Limit: limit, Deductible: deductible),
                    new(CoverageType.PropertyDamageLiability, PerAccident: accident / 2),
                    new(CoverageType.BodilyInjuryLiability, PerPerson: person, PerAccident: accident),
                    new(CoverageType.RoadsideMobility, Included: roadside, Limit: roadside ? dice.Weighted((500m, 40), (1500m, 40), (2500m, 20)) : null),
                });
            }
            case ProductLine.CommercialAuto:
                return (P(2400m + 1500m * s.Cars), new()
                {
                    new(CoverageType.Collision, Limit: 100000m, Deductible: 1000m),
                    new(CoverageType.Comprehensive, Limit: 100000m, Deductible: 1000m),
                    new(CoverageType.PropertyDamageLiability, PerAccident: 250000m),
                    new(CoverageType.BodilyInjuryLiability, PerPerson: 250000m, PerAccident: 500000m),
                    new(CoverageType.HiredAndNonOwnedAuto, Included: dice.Chance(0.7), Limit: 1000000m),
                });
            case ProductLine.Homeowners:
            {
                var dwelling = s.HomeValue;
                return (P(dwelling * 0.0045m), new()
                {
                    new(CoverageType.Dwelling, Limit: dwelling, Deductible: deductible == 500m ? 1000m : deductible,
                        ExtendedReplacementPercent: dice.Weighted((0, 60), (25, 30), (50, 10))),
                    new(CoverageType.OtherStructures, Limit: Dice.Round(dwelling * 0.10m, 1000m)),
                    new(CoverageType.PersonalProperty, Limit: Dice.Round(dwelling * 0.50m, 1000m),
                        Settlement: dice.Chance(0.75) ? SettlementBasis.ReplacementCost : SettlementBasis.ActualCashValue),
                    new(CoverageType.LossOfUse, Limit: Dice.Round(dwelling * 0.20m, 1000m), Months: 24),
                    new(CoverageType.PersonalLiability, PerAccident: dice.Weighted((300000m, 70), (500000m, 30))),
                    new(CoverageType.MedicalPayments, PerPerson: 5000m),
                });
            }
            case ProductLine.Condo:
            {
                var walls = s.HomeValue;
                return (P(250m + walls * 0.003m), new()
                {
                    new(CoverageType.Dwelling, Limit: walls, Deductible: 1000m),
                    new(CoverageType.PersonalProperty, Limit: Dice.Round(dice.Between(40000m, 120000m), 1000m), Settlement: SettlementBasis.ReplacementCost),
                    new(CoverageType.LossOfUse, Limit: Dice.Round(walls * 0.4m, 1000m), Months: 12),
                    new(CoverageType.PersonalLiability, PerAccident: 300000m),
                    new(CoverageType.MedicalPayments, PerPerson: 5000m),
                    new(CoverageType.LossAssessment, Limit: dice.Weighted((10000m, 60), (25000m, 40))),
                });
            }
            case ProductLine.Renters:
            {
                var belongings = Dice.Round(dice.Between(20000m, 60000m), 5000m);
                return (P(110m + belongings * 0.003m), new()
                {
                    new(CoverageType.PersonalProperty, Limit: belongings, Deductible: 500m, Settlement: SettlementBasis.ReplacementCost),
                    new(CoverageType.LossOfUse, Limit: Dice.Round(belongings * 0.3m, 1000m), Months: 12),
                    new(CoverageType.PersonalLiability, PerAccident: dice.Weighted((100000m, 50), (300000m, 50))),
                    new(CoverageType.MedicalPayments, PerPerson: 1000m),
                });
            }
            case ProductLine.DwellingFire:
            {
                var dwelling = s.HomeValue;
                return (P(dwelling * 0.005m), new()
                {
                    new(CoverageType.Dwelling, Limit: dwelling, Deductible: 1000m),
                    new(CoverageType.OtherStructures, Limit: Dice.Round(dwelling * 0.10m, 1000m)),
                    new(CoverageType.FairRentalValue, Limit: Dice.Round(dwelling * 0.10m, 1000m), Months: 12),
                    new(CoverageType.PersonalLiability, PerAccident: 300000m),
                });
            }
            case ProductLine.GeneralLiability:
                return (P(900m + s.Revenue * 0.0015m), new()
                {
                    new(CoverageType.BodilyInjuryAndPropertyDamage, Limit: 1000000m, Aggregate: 2000000m, Deductible: 1000m),
                    new(CoverageType.PersonalAndAdvertisingInjury, Limit: 1000000m, Deductible: 1000m),
                    new(CoverageType.PremisesMedicalPayments, PerPerson: 5000m),
                    new(CoverageType.DamageToRentedPremises, Limit: 100000m, Deductible: 1000m),
                });
            case ProductLine.ProfessionalLiability:
            {
                var limit = dice.Weighted((1000000m, 70), (2000000m, 30));
                return (P(1500m + s.Revenue * 0.002m), new() { new(CoverageType.ProfessionalLiability, Limit: limit, Aggregate: limit * 2, Deductible: 5000m) });
            }
            case ProductLine.Cyber:
                return (P(1000m + s.Revenue * 0.001m), new()
                {
                    new(CoverageType.BreachResponse, Limit: 250000m, Deductible: 2500m),
                    new(CoverageType.CyberBusinessInterruption, Limit: 250000m, Deductible: 2500m),
                    new(CoverageType.NetworkSecurityAndPrivacyLiability, Limit: 1000000m, Aggregate: 1000000m, Deductible: 2500m),
                });
            case ProductLine.EmploymentPractices:
                return (P(1200m + s.Staff * 90m), new() { new(CoverageType.EmploymentPracticesLiability, Limit: 1000000m, Aggregate: 1000000m, Deductible: 10000m) });
            case ProductLine.DirectorsAndOfficers:
                return (P(2500m + s.Revenue * 0.0012m), new()
                {
                    new(CoverageType.DirectorsAndOfficersSideA, Limit: 1000000m),
                    new(CoverageType.DirectorsAndOfficersSideB, Limit: 1000000m, Deductible: 25000m),
                    new(CoverageType.DirectorsAndOfficersSideC, Limit: 1000000m, Deductible: 25000m),
                });
            case ProductLine.MedicalMalpractice:
                return (P(5000m + s.Staff * 650m), new() { new(CoverageType.MedicalProfessionalLiability, Limit: 1000000m, Aggregate: 3000000m, Deductible: 5000m) });
            case ProductLine.WorkersComp:
                // Priced on payroll: about $0.60–$2.20 per $100 of payroll, depending on how risky the work is.
                return (P(s.Payroll * dice.Between(0.006m, 0.022m)), new()
                {
                    new(CoverageType.WorkersCompensation),
                    new(CoverageType.EmployersLiability, Limit: 1000000m, Aggregate: 1000000m, PerPerson: 1000000m),
                });
            default:
                throw new ArgumentOutOfRangeException(nameof(product), product, null);
        }
    }

    public static PolicyCoverage ToCoverage(Coverage c, Policy policy, PolicyTerm term) => new()
    {
        Policy = policy, PolicyTerm = term, CoverageType = c.Type, IsIncluded = c.Included,
        Limit = c.Included ? c.Limit : null, Deductible = c.Included ? c.Deductible : null,
        PerPersonLimit = c.Included ? c.PerPerson : null, PerAccidentLimit = c.Included ? c.PerAccident : null,
        AggregateLimit = c.Included ? c.Aggregate : null, LimitMonths = c.Included ? c.Months : null,
        ExtendedReplacementPercent = c.Included ? c.ExtendedReplacementPercent : null, SettlementBasis = c.Included ? c.Settlement : null,
    };
}
