using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.DataGen;

// Stage 8b: customers and their policies over about five years (Nov 2021 up to the run's date), played out year by
// year: a first policy, sometimes a second or third later, renewals at a slightly higher price, cancellations with a
// reason, policies not renewed or left to expire. People buy car and home insurance; businesses buy General Liability
// plus what their industry needs. Rules and shares: docs/DASHBOARDS-AND-DATA-REQUIREMENTS.md §3.
public sealed class HistoryGenerator
{
    public static readonly DateOnly HistoryStart = new(2021, 11, 1);
    private const int BatchSize = 100;

    public sealed record Settings(int Customers, int Seed, DateOnly UpTo);

    public sealed class Summary
    {
        public int People, Businesses, Policies, ActivePolicies, Cancelled, NotRenewed, Expired, Terms, Coverages, Vehicles, Homes, Claims;
        public Dictionary<ProductLine, int> ByProduct { get; } = new();
    }

    private readonly ApplicationDbContext _db;
    private readonly Settings _settings;
    private readonly Dice _dice;
    private readonly Dictionary<object, DateTime> _created = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _vins = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _streets = new(StringComparer.OrdinalIgnoreCase);
    private int _serial;
    private int _policySerial;
    private int _runId;
    private ClaimMaker _claims = null!;

    public HistoryGenerator(ApplicationDbContext db, Settings settings)
    {
        _db = db;
        _settings = settings;
        _dice = new Dice(settings.Seed);
    }

    public Summary Result { get; } = new();

    public async Task<Summary> GenerateAsync(int runId, Action<string>? progress = null, CancellationToken ct = default)
    {
        _runId = runId;
        _vins.UnionWith(await _db.Vehicles.Select(v => v.VIN).ToListAsync(ct));
        _streets.UnionWith((await _db.InsuredProperties.Select(p => p.Street).ToListAsync(ct)).Select(s => Api.Services.HomeDetails.StreetKey(s)));
        var departments = await DepartmentsAsync(_db, ct);
        _claims = new ClaimMaker(_db, _dice, _settings.UpTo, runId, (entity, day) => Created(entity, day), departments);

        for (var done = 0; done < _settings.Customers; done += BatchSize)
        {
            var count = Math.Min(BatchSize, _settings.Customers - done);
            for (var i = 0; i < count; i++) await AddCustomerAsync(done + i);
            await SaveAsync(ct);
            progress?.Invoke($"{done + count} of {_settings.Customers} customers, {_claims.Claims} claims");
        }
        Result.Claims = _claims.Claims;
        return Result;
    }

    // The claims department of each family, created if this database doesn't have them yet (also used by `live`).
    public static async Task<Dictionary<ProductFamily, int>> DepartmentsAsync(ApplicationDbContext db, CancellationToken ct = default) => new()
    {
        [ProductFamily.Auto] = await DepartmentAsync(db, "Auto Claims", ct),
        [ProductFamily.Property] = await DepartmentAsync(db, Api.Services.ClaimRules.PropertyClaimIntake.DepartmentNameValue, ct),
        [ProductFamily.Liability] = await DepartmentAsync(db, "Commercial Claims", ct),
        [ProductFamily.WorkersComp] = await DepartmentAsync(db, "Commercial Claims", ct),
    };

    private static async Task<int> DepartmentAsync(ApplicationDbContext db, string name, CancellationToken ct)
    {
        if (await db.Departments.Where(d => d.Name == name).Select(d => (int?)d.Id).FirstOrDefaultAsync(ct) is { } id) return id;
        var department = new Department { Name = name };
        db.Departments.Add(department);
        await db.SaveChangesAsync(ct);
        return department.Id;
    }

    // Sets each new row's created date to when it happened in the history (not today), then saves.
    private async Task SaveAsync(CancellationToken ct)
    {
        foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
        {
            if (_created.TryGetValue(entry.Entity, out var at) && entry.Metadata.FindProperty("CreatedAt") is not null)
            {
                entry.Property("CreatedAt").CurrentValue = at;
            }
        }
        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();
        _created.Clear();
    }

    private static DateTime At(DateOnly day, int hour = 15) => day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);

    private T Created<T>(T entity, DateOnly day) where T : notnull
    {
        _created[entity] = At(day, _dice.Between(13, 21));
        return entity;
    }

    // When a customer first bought: about 45% are the book the insurer already had (first policy in the first year of
    // the history), the rest join later, more each year (growth).
    private DateOnly JoinDate()
    {
        var firstYearEnd = HistoryStart.AddYears(1).AddDays(-1);
        if (_dice.Chance(0.45)) return _dice.Day(HistoryStart, firstYearEnd);
        var span = _settings.UpTo.DayNumber - firstYearEnd.DayNumber;
        return firstYearEnd.AddDays(1 + (int)(Math.Sqrt(_dice.Next()) * (span - 1)));
    }

    private async Task AddCustomerAsync(int index)
    {
        var join = JoinDate();
        var (state, _, towns) = _dice.Weighted(Places.States.Select(s => (s, s.Share)).ToArray());
        var first = _dice.Pick(Places.FirstNames);
        var last = _dice.Pick(Places.LastNames);
        var customer = Created(new Customer
        {
            FirstName = first, LastName = last,
            Email = $"{first}.{last}.{_runId}{index:D5}@example.com".Replace("'", "").ToLowerInvariant(),
            DateOfBirth = join.AddYears(-_dice.Between(19, 78)).AddDays(-_dice.Between(0, 364)),
            Gender = _dice.Weighted((Gender.Female, 49), (Gender.Male, 49), (Gender.Other, 1), (Gender.PreferNotToSay, 1)),
            AwaitingSignUp = true, GenerationRunId = _runId,
        }, join.AddDays(-_dice.Between(0, 10)));
        _db.Customers.Add(customer);

        var isBusiness = _dice.Chance(0.2);
        if (isBusiness)
        {
            Result.Businesses++;
            var industry = _dice.Pick(Places.Industries);
            var staff = _dice.Between(industry.MinStaff, industry.MaxStaff);
            var business = (Name: $"{_dice.Pick(Places.BusinessNamePrefixes)} {_dice.Pick(industry.NameWords)} {_dice.Weighted(("LLC", 60), ("Inc.", 30), ("Co.", 10))}",
                Industry: industry.Name, Staff: staff, Revenue: Dice.Round(staff * industry.RevenuePerStaff * _dice.Between(0.7m, 1.4m), 10000m),
                Payroll: Dice.Round(staff * _dice.Between(32000m, 58000m), 1000m));
            var main = industry.Name is "IT consulting" or "Accounting firm" or "Architecture firm" && _dice.Chance(0.4)
                ? ProductLine.ProfessionalLiability : ProductLine.GeneralLiability;
            var products = new List<ProductLine> { main };
            var extras = _dice.Weighted((0, 40), (1, 35), (2, 18), (3, 7));
            products.AddRange(industry.Extras.Where(p => p != main).Take(extras));
            foreach (var product in products)
            {
                await AddPolicyAsync(customer, product, StartFor(join, product == main), state, towns, business);
            }
        }
        else
        {
            Result.People++;
            var products = _dice.Weighted(
                (new[] { _dice.Weighted((ProductLine.Auto, 60), (ProductLine.Homeowners, 20), (ProductLine.Renters, 15), (ProductLine.Condo, 5)) }, 70),
                (new[] { ProductLine.Auto, _dice.Weighted((ProductLine.Homeowners, 60), (ProductLine.Renters, 25), (ProductLine.Condo, 15)) }, 25),
                (new[] { ProductLine.Auto, ProductLine.Homeowners, ProductLine.DwellingFire }, 5));
            for (var i = 0; i < products.Length; i++)
            {
                await AddPolicyAsync(customer, products[i], StartFor(join, i == 0), state, towns, null);
            }
        }
    }

    // A second or third policy starts with the first half the time, else up to two years later.
    private DateOnly? StartFor(DateOnly join, bool firstPolicy)
    {
        var start = firstPolicy || _dice.Chance(0.5) ? join : join.AddDays(_dice.Between(30, 730));
        return start <= _settings.UpTo ? start : null;
    }

    private async Task AddPolicyAsync(Customer customer, ProductLine product, DateOnly? startOn, string state, (string City, string Zip)[] towns,
        (string Name, string Industry, int Staff, decimal Revenue, decimal Payroll)? business)
    {
        if (startOn is not { } start) return;
        var issued = start.AddDays(-_dice.Between(0, 10));
        var policy = Created(new Policy
        {
            PolicyNumber = $"TMP{_runId}-P{++_policySerial}", ProductLine = product, Customer = customer, State = state,
            Status = PolicyStatus.Active, IsActive = true, GenerationRunId = _runId,
        }, issued);

        // What is insured: cars, a home, or the business.
        var subject = new Products.Subject(state);
        var units = 1;
        if (product is ProductLine.Auto or ProductLine.CommercialAuto)
        {
            var count = product == ProductLine.Auto ? _dice.Weighted((1, 55), (2, 35), (3, 10)) : _dice.Between(2, 8);
            var luxury = false;
            for (var i = 0; i < count; i++)
            {
                var car = AddVehicle(customer, product == ProductLine.Auto ? Places.Cars : Places.WorkVehicles, start, issued);
                luxury |= car.VehicleClass != VehicleClass.Standard;
                policy.PolicyVehicles.Add(Created(new PolicyVehicle { Vehicle = car }, issued));
            }
            subject = subject with { Cars = count, LuxuryOrEv = luxury };
            units = count;
        }
        else if (BusinessNumbers.FamilyOf(product) == ProductFamily.Property)
        {
            var value = product switch
            {
                ProductLine.Condo => Dice.Round(_dice.Between(50000m, 150000m), 1000m),
                ProductLine.Renters => 0m,
                _ => Dice.Round(_dice.Between(220000m, 650000m) * (state is "NJ" or "NY" ? 1.15m : 1m), 1000m),
            };
            policy.InsuredProperty = Created(NewHome(product, value, state, towns), issued);
            subject = subject with { HomeValue = value };
            Result.Homes++;
        }
        if (business is { } b)
        {
            policy.InsuredBusiness = Created(new InsuredBusiness
            {
                LegalName = b.Name, Industry = b.Industry, Employees = b.Staff, AnnualRevenue = b.Revenue, State = state,
                AnnualPayroll = product == ProductLine.WorkersComp ? b.Payroll : null,
            }, issued);
            subject = subject with { Revenue = b.Revenue, Payroll = b.Payroll, Staff = b.Staff };
            if (product == ProductLine.WorkersComp) units = b.Staff;
        }

        var (premium, coverages) = Products.Shape(product, subject, _dice);
        var main = coverages.FirstOrDefault(c => c.Included && c.Limit is not null);
        policy.CoverageLimit = main?.Limit ?? 0m;
        policy.Deductible = main?.Deductible ?? 0m;
        _db.Policies.Add(policy);

        // Term by term: cancelled during a term, else at each term's end renewed, not renewed, or left to expire.
        var claimsMade = Products.IsClaimsMade(product);
        var termCoverages = new List<(PolicyTerm Term, List<PolicyCoverage> Coverages)>();
        for (var number = 1; ; number++)
        {
            var end = start.AddYears(1).AddDays(-1);
            var term = Created(new PolicyTerm
            {
                TermNumber = number, TermType = number == 1 ? TermType.New : TermType.Renewal, EffectiveDate = start, ExpirationDate = end,
                WrittenPremium = premium, RetroactiveDate = claimsMade ? policy.Terms.FirstOrDefault()?.EffectiveDate ?? start : null,
            }, number == 1 ? issued : start.AddDays(-_dice.Between(20, 45)));
            policy.Terms.Add(term);
            var rows = coverages.Select(c => Created(Products.ToCoverage(c, policy, term), number == 1 ? issued : start.AddDays(-30))).ToList();
            _db.PolicyCoverages.AddRange(rows);
            termCoverages.Add((term, rows));
            Result.Terms++;
            Result.Coverages += coverages.Count;
            policy.EffectiveDate = policy.Terms.First().EffectiveDate;
            policy.ExpirationDate = end;

            if (_dice.Chance(0.05) && _dice.Day(start.AddDays(20), end.AddDays(-10)) is var cancelled && cancelled <= _settings.UpTo)
            {
                PolicyStatusRules.Cancel(policy, cancelled,
                    _dice.Weighted((PolicyEndReason.CustomerRequest, 60), (PolicyEndReason.NonPayment, 30), (PolicyEndReason.InsurerDecision, 10)));
                Result.Cancelled++;
                break;
            }
            if (end >= _settings.UpTo)
            {
                Result.ActivePolicies++;
                break;
            }
            var roll = _dice.Next();
            if (roll < 0.86)
            {
                start = end.AddDays(1);
                premium = Dice.Round(premium * _dice.Between(1.03m, 1.08m), 10m);
                continue;
            }
            if (roll < 0.92)
            {
                PolicyStatusRules.MarkNotRenewed(policy, _dice.Weighted((PolicyEndReason.CustomerRequest, 50), (PolicyEndReason.InsurerDecision, 50)));
                Result.NotRenewed++;
            }
            else
            {
                policy.Status = PolicyStatus.Expired;
                policy.IsActive = false;
                Result.Expired++;
            }
            break;
        }

        // The claims on each term, now that it is known how long the policy stayed in force.
        foreach (var (term, rows) in termCoverages) _claims.ForTerm(policy, term, rows, customer, units);

        Result.Policies++;
        Result.ByProduct[product] = Result.ByProduct.GetValueOrDefault(product) + 1;
    }

    private Vehicle AddVehicle(Customer owner, (string Make, string Model, VehicleClass Class, decimal Value, string Wmi)[] models, DateOnly start, DateOnly issued)
    {
        var (make, model, cls, value, wmi) = _dice.Pick(models);
        var year = start.Year - _dice.Weighted((0, 15), (_dice.Between(1, 4), 50), (_dice.Between(5, 12), 35));
        var vehicle = Created(new Vehicle
        {
            Customer = owner, Year = year, Make = make, Model = model, VehicleClass = cls, VIN = NewVin(wmi, year),
            LicensePlate = $"{(char)('A' + _dice.Between(0, 25))}{(char)('A' + _dice.Between(0, 25))}{(char)('A' + _dice.Between(0, 25))}-{_dice.Between(1000, 9999)}",
            VehicleValue = Dice.Round(value * (decimal)Math.Pow(0.88, Math.Max(0, start.Year - year)), 100m),
        }, issued);
        Result.Vehicles++;
        return vehicle;
    }

    // A VIN-shaped number that no other car has: maker code, random characters, model year, the run, a serial.
    private string NewVin(string wmi, int year)
    {
        const string chars = "ABCDEFGHJKLMNPRSTUVWXYZ0123456789";
        const string years = "ABCDEFGHJKLMNPRSTVWXY123456789";
        while (true)
        {
            var middle = new string(Enumerable.Range(0, 6).Select(_ => chars[_dice.Between(0, chars.Length - 1)]).ToArray());
            var vin = $"{wmi}{middle}{years[(year - 2010 + 30) % years.Length]}{chars[_runId % chars.Length]}{++_serial % 1000000:D6}";
            if (_vins.Add(vin)) return vin;
        }
    }

    private InsuredProperty NewHome(ProductLine product, decimal value, string state, (string City, string Zip)[] towns)
    {
        string street;
        do street = $"{_dice.Between(1, 999)} {_dice.Pick(Places.Streets)} {_dice.Pick(Places.StreetKinds)}";
        while (!_streets.Add(Api.Services.HomeDetails.StreetKey(street)));
        var (city, zip) = _dice.Pick(towns);
        var built = _dice.Between(1950, 2021);
        var mortgaged = product is ProductLine.Homeowners or ProductLine.Condo or ProductLine.DwellingFire && _dice.Chance(0.7);
        return new InsuredProperty
        {
            Street = street, City = city, State = state, Zip = zip, YearBuilt = built,
            ConstructionType = _dice.Weighted((ConstructionType.Frame, 70), (ConstructionType.Masonry, 25), (ConstructionType.Other, 5)),
            SquareFeet = product == ProductLine.Renters ? _dice.Between(550, 1400) : _dice.Between(900, 3600),
            ReplacementCost = value, RoofYear = Math.Max(built, 2026 - _dice.Between(1, 25)),
            RoofMaterial = _dice.Weighted((RoofMaterial.AsphaltShingle, 75), (RoofMaterial.Metal, 8), (RoofMaterial.Slate, 7), (RoofMaterial.Tile, 5), (RoofMaterial.WoodShake, 5)),
            Occupancy = product is ProductLine.Renters or ProductLine.DwellingFire ? Occupancy.Rented : Occupancy.OwnerOccupied,
            MortgageCompany = mortgaged ? _dice.Pick(new[] { "First Garden Bank", "Liberty Home Loans", "Keystone Mortgage", "Harbor Savings" }) : null,
            MortgageLoanNumber = mortgaged ? $"ML-{_dice.Between(100000, 999999)}" : null,
        };
    }
}
