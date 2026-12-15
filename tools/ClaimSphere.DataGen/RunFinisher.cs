using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.DataGen;

// Stage 8c, after all customers are written: policy and claim numbers handed out in date order (as an insurer would
// have), adjusters hired from the workload (about one per 40 claims a year in a family, at least one each) and given
// the run's claims, and five generated customers given a login, one of each kind. Adjusters and customers sign in with
// the demo password (decision D3: the adjusters also take new claims from the app's automatic assignment).
public static class RunFinisher
{
    public const string Password = "Test@123";
    private const int ClaimsPerAdjusterPerYear = 40;

    public sealed record Login(string Kind, string Name, string Email);
    public sealed record Report(Dictionary<ProductFamily, int> Adjusters, int OpenClaims, List<Login> Logins);

    public static async Task<Report> FinishAsync(ApplicationDbContext db, INumberGenerator numbers, UserManager<AppUser> users, int runId, int seed,
        DateOnly upTo, Action<string>? progress = null, CancellationToken ct = default)
    {
        await RenumberAsync(db, numbers, runId, progress, ct);
        var adjusters = await HireAdjustersAsync(db, users, runId, seed, upTo, ct);
        var logins = await CustomerLoginsAsync(db, users, runId, ct);
        logins.InsertRange(0, adjusters.Logins);
        var open = await db.Claims.CountAsync(c => c.GenerationRunId == runId
            && c.Status != ClaimStatus.Closed && c.Status != ClaimStatus.Denied, ct);
        return new Report(adjusters.Counts, open, logins);
    }

    private static async Task RenumberAsync(ApplicationDbContext db, INumberGenerator numbers, int runId, Action<string>? progress, CancellationToken ct)
    {
        var policyIds = await db.Policies.Where(p => p.GenerationRunId == runId).OrderBy(p => p.EffectiveDate).ThenBy(p => p.Id)
            .Select(p => p.Id).ToListAsync(ct);
        foreach (var chunk in policyIds.Chunk(500))
        {
            var policies = (await db.Policies.Where(p => chunk.Contains(p.Id)).ToListAsync(ct)).ToDictionary(p => p.Id);
            foreach (var id in chunk) policies[id].PolicyNumber = await numbers.NextPolicyNumberAsync(policies[id].ProductLine);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        progress?.Invoke($"{policyIds.Count} policies numbered in date order");

        var claimIds = await db.Claims.Where(c => c.GenerationRunId == runId).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => c.Id).ToListAsync(ct);
        foreach (var chunk in claimIds.Chunk(500))
        {
            var claims = (await db.Claims.Where(c => chunk.Contains(c.Id)).ToListAsync(ct)).ToDictionary(c => c.Id);
            foreach (var id in chunk) claims[id].ClaimNumber = await numbers.NextClaimNumberAsync();
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        progress?.Invoke($"{claimIds.Count} claims numbered in date order");
    }

    private static async Task<(Dictionary<ProductFamily, int> Counts, List<Login> Logins)> HireAdjustersAsync(ApplicationDbContext db,
        UserManager<AppUser> users, int runId, int seed, DateOnly upTo, CancellationToken ct)
    {
        var dice = new Dice(seed + 1);
        var years = Math.Max(1.0, (upTo.DayNumber - HistoryGenerator.HistoryStart.DayNumber) / 365.0);
        var claims = await db.Claims.Where(c => c.GenerationRunId == runId)
            .Select(c => new { c.Id, c.Policy.ProductLine, c.DepartmentId, c.CreatedAt }).ToListAsync(ct);
        var taken = (await db.Employees.Select(e => e.Email).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<ProductFamily, int>();
        var logins = new List<Login>();

        foreach (var group in claims.GroupBy(c => BusinessNumbers.FamilyOf(c.ProductLine)).OrderBy(g => g.Key))
        {
            var family = group.Key;
            var needed = Math.Max(1, (int)Math.Round(group.Count() / years / ClaimsPerAdjusterPerYear));
            var team = new List<Employee>();
            for (var i = 0; i < needed; i++)
            {
                string first, last, email;
                do
                {
                    first = dice.Pick(Places.FirstNames);
                    last = dice.Pick(Places.LastNames);
                    email = $"{first}.{last}@test.com".Replace("'", "").ToLowerInvariant();
                } while (!taken.Add(email));
                var adjuster = new Employee
                {
                    FirstName = first, LastName = last, Email = email, Role = EmployeeRole.Adjuster,
                    AdjusterLevel = i == 0 ? AdjusterLevel.Senior : AdjusterLevel.Junior, DepartmentId = group.First().DepartmentId,
                    DailyCapacity = 10, IsActive = true, GenerationRunId = runId, Specialties = { new EmployeeSpecialty { Family = family } },
                };
                db.Employees.Add(adjuster);
                db.Entry(adjuster).Property("CreatedAt").CurrentValue = HistoryGenerator.HistoryStart.AddDays(-dice.Between(30, 900)).ToDateTime(new TimeOnly(14, 0), DateTimeKind.Utc);
                team.Add(adjuster);
            }
            await db.SaveChangesAsync(ct);
            foreach (var adjuster in team)
            {
                await CreateLoginAsync(users, adjuster.Email, "Adjuster", u => u.EmployeeId = adjuster.Id);
                logins.Add(new Login($"Adjuster ({FamilyName(family)})", $"{adjuster.FirstName} {adjuster.LastName}", adjuster.Email));
            }

            // Their claims, in turn by date, so each carries a fair share of old and new, open and closed.
            var ordered = group.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Select(c => c.Id).ToList();
            for (var start = 0; start < ordered.Count; start += 500)
            {
                var chunk = ordered.Skip(start).Take(500).ToList();
                var rows = (await db.Claims.Where(c => chunk.Contains(c.Id)).ToListAsync(ct)).ToDictionary(c => c.Id);
                for (var i = 0; i < chunk.Count; i++) rows[chunk[i]].AssignedEmployeeId = team[(start + i) % team.Count].Id;
                await db.SaveChangesAsync(ct);
            }
            db.ChangeTracker.Clear();
            counts[family] = team.Count;
        }
        return (counts, logins);
    }

    // One generated customer of each kind gets a login, so their side of the app can be tried.
    private static async Task<List<Login>> CustomerLoginsAsync(ApplicationDbContext db, UserManager<AppUser> users, int runId, CancellationToken ct)
    {
        var withClaims = db.Customers.Where(c => c.GenerationRunId == runId && c.Claims.Any());
        var kinds = new (string Kind, IQueryable<Customer> Who)[]
        {
            ("Customer: car only", withClaims.Where(c => c.Policies.All(p => p.ProductLine == ProductLine.Auto))),
            ("Customer: home", withClaims.Where(c => c.Policies.Count() == 1 && c.Policies.All(p => p.ProductLine == ProductLine.Homeowners))),
            ("Customer: car and home", withClaims.Where(c => c.Policies.Any(p => p.ProductLine == ProductLine.Auto) && c.Policies.Any(p => p.ProductLine == ProductLine.Homeowners))),
            ("Business: General Liability", withClaims.Where(c => c.Policies.Any(p => p.ProductLine == ProductLine.GeneralLiability && p.Claims.Any()))),
            ("Business: Workers' Comp", withClaims.Where(c => c.Policies.Any(p => p.ProductLine == ProductLine.WorkersComp && p.Claims.Any()))),
        };
        var logins = new List<Login>();
        var chosen = new HashSet<int>();
        foreach (var (kind, who) in kinds)
        {
            var customer = await who.Where(c => !chosen.Contains(c.Id)).OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
            if (customer is null) continue;
            chosen.Add(customer.Id);
            customer.AwaitingSignUp = false;
            await db.SaveChangesAsync(ct);
            await CreateLoginAsync(users, customer.Email, "Customer", u => u.CustomerId = customer.Id);
            logins.Add(new Login(kind, $"{customer.FirstName} {customer.LastName}", customer.Email));
        }
        return logins;
    }

    private static async Task CreateLoginAsync(UserManager<AppUser> users, string email, string role, Action<AppUser> link)
    {
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        link(user);
        var created = await users.CreateAsync(user, Password);
        if (!created.Succeeded) throw new InvalidOperationException($"Login for {email}: {string.Join("; ", created.Errors.Select(e => e.Description))}");
        var inRole = await users.AddToRoleAsync(user, role);
        if (!inRole.Succeeded) throw new InvalidOperationException($"Role {role} for {email}: {string.Join("; ", inRole.Errors.Select(e => e.Description))}");
    }

    public static string FamilyName(ProductFamily family) => family switch
    {
        ProductFamily.Auto => "car", ProductFamily.Property => "property", ProductFamily.Liability => "liability", _ => "workers' comp",
    };
}
