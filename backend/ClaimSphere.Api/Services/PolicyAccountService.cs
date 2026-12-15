using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// A customer's own policies and cars (C1, C2). ClaimSphere doesn't sell or change policies: it
// holds a copy from the insurer's policy system. A customer who signed up adds a policy with its
// number; a car is added or taken off by a request that ClaimSphere checks and applies at once
// when every check passes, or hands to a senior adjuster when one doesn't.
public class PolicyAccountService
{
    public const int MaxDaysAhead = 30;
    public const decimal MinValue = 1000m;
    public const decimal MaxValue = 250000m;
    public const int MinReasonLength = 10;

    public const string CheckVin = "Valid VIN";
    public const string CheckElsewhere = "Not insured by anyone else";
    public const string CheckStart = "Start date";
    public const string CheckValue = "Value";
    public const string CheckOpenClaims = "No open claims";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;
    private readonly IVinDecoder? _decoder;
    private readonly CustomerNotifier? _notifier;

    public PolicyAccountService(ApplicationDbContext context, IActivityLogger activityLogger, IVinDecoder? decoder = null, CustomerNotifier? notifier = null)
    {
        _context = context;
        _activityLogger = activityLogger;
        _decoder = decoder;
        _notifier = notifier;
    }

    private static DateOnly Today => BusinessClock.Today;   // US Eastern (stage 6)

    // Adding a policy ---------------------------------------------------------------------------

    // The policy number and the date of birth must match the policyholder, and the account's last
    // name must be theirs. One message for every mismatch, so nobody learns which part was wrong.
    public async Task<string?> LinkPolicyAsync(int customerId, string? policyNumber, DateOnly? dateOfBirth)
    {
        const string noMatch = "We couldn't match that policy number and date of birth to your name. Check them against your policy documents.";
        var number = policyNumber?.Trim();
        if (string.IsNullOrEmpty(number) || dateOfBirth is null)
        {
            return "Enter the policy number and your date of birth.";
        }

        var customer = await _context.Customers.FirstAsync(c => c.Id == customerId);
        var policy = await _context.Policies.Include(p => p.Customer).Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .FirstOrDefaultAsync(p => p.PolicyNumber == number || p.LegacyPolicyNumber == number);   // old emails show the old number
        if (policy is null)
        {
            return noMatch;
        }
        if (policy.CustomerId == customerId)
        {
            return "This policy is already on your account.";
        }
        var holder = policy.Customer;
        if (holder.DateOfBirth != dateOfBirth || !string.Equals(holder.LastName.Trim(), customer.LastName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return noMatch;
        }
        if (!holder.AwaitingSignUp)
        {
            return "This policy is already linked to another account. If that isn't you, contact your insurer.";
        }

        // Stage 6: one record per person. The account takes over everything on the policyholder's record (this
        // policy, any other policy issued to them, their cars), and the old record is marked merged into it.
        var holderPolicies = await _context.Policies.Where(p => p.CustomerId == holder.Id).ToListAsync();
        foreach (var held in holderPolicies)
        {
            held.CustomerId = customer.Id;
        }
        foreach (var vehicle in await _context.Vehicles.Where(v => v.CustomerId == holder.Id).ToListAsync())
        {
            vehicle.CustomerId = customer.Id;
        }
        customer.DateOfBirth ??= holder.DateOfBirth;
        holder.AwaitingSignUp = false;
        holder.MergedIntoCustomerId = customer.Id;
        var others = holderPolicies.Where(p => p.Id != policy.Id).Select(p => p.PolicyNumber).ToList();
        _activityLogger.Log(ActivityAction.PolicyLinked, null, nameof(Policy), policy.Id,
            newState: $"{policy.PolicyNumber} added to {customer.FirstName} {customer.LastName}'s account"
                + (others.Count > 0 ? $", with {string.Join(", ", others)} from the same policyholder record" : ""));
        await _context.SaveChangesAsync();
        return null;
    }

    // Vehicles ----------------------------------------------------------------------------------

    public async Task<VinPreview> PreviewVinAsync(string? vin)
    {
        var normalized = VinRules.Normalize(vin);
        if (!VinRules.IsWellFormed(normalized))
        {
            return new VinPreview(normalized, false, false, null);
        }
        var decoded = _decoder is null ? null : await _decoder.DecodeAsync(normalized);
        return new VinPreview(normalized, true, VinRules.CheckDigitIsRight(normalized), decoded);
    }

    public async Task<(VehicleRequest? Request, string? Error)> RequestAddAsync(int customerId, AddVehicleInput input)
    {
        var policy = await _context.Policies.Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .FirstOrDefaultAsync(p => p.Id == input.PolicyId && p.CustomerId == customerId);
        if (policy is null)
        {
            return (null, "Choose one of your policies.");
        }

        var vin = VinRules.Normalize(input.Vin);
        if (!VinRules.IsWellFormed(vin))
        {
            return (null, "A VIN has 17 letters and numbers, without I, O or Q.");
        }
        if (policy.PolicyVehicles.Any(pv => VinRules.Normalize(pv.Vehicle.VIN) == vin && (pv.CoveredUntil is null || pv.CoveredUntil >= Today)))
        {
            return (null, "This car is already on your policy.");
        }
        // Stage 6: a car keeps one link per policy; one taken off this policy can't be added back here.
        if (policy.PolicyVehicles.FirstOrDefault(pv => VinRules.Normalize(pv.Vehicle.VIN) == vin) is { CoveredUntil: { } ended })
        {
            return (null, $"This car was on this policy until {ended.ToString("MMM d, yyyy", Us)}. To cover it again, contact your insurer.");
        }
        if (string.IsNullOrWhiteSpace(input.LicensePlate))
        {
            return (null, "Enter the license plate.");
        }
        if (input.StartDate is not { } start || start < Today || start > Today.AddDays(MaxDaysAhead))
        {
            return (null, $"Cover can start today or up to {MaxDaysAhead} days ahead, not in the past.");
        }
        if (start < policy.EffectiveDate || start > policy.ExpirationDate)
        {
            return (null, $"Cover must start within the policy period ({policy.EffectiveDate.ToString("MMM d, yyyy", Us)} – {policy.ExpirationDate.ToString("MMM d, yyyy", Us)}).");
        }
        if (input.Value is not > 0)
        {
            return (null, "Enter the car's approximate value.");
        }

        var decoded = _decoder is null ? null : await _decoder.DecodeAsync(vin);
        var year = decoded?.Year ?? input.Year;
        var make = decoded?.Make ?? input.Make?.Trim();
        var model = decoded?.Model ?? input.Model?.Trim();
        if (year is null || string.IsNullOrEmpty(make) || string.IsNullOrEmpty(model))
        {
            return (null, "We couldn't read the car from its VIN: enter the year, make and model.");
        }

        var checks = new List<VehicleCheck>();
        var checkDigit = VinRules.CheckDigitIsRight(vin);
        checks.Add(new VehicleCheck(CheckVin, checkDigit && decoded is not null,
            !checkDigit ? "The VIN's check digit doesn't match: it may be mistyped"
            : decoded is null ? $"Couldn't be decoded; the customer entered a {year} {make} {model}"
            : $"Check digit correct; {year} {make} {model}"));

        var elsewhere = await _context.PolicyVehicles.Include(pv => pv.Policy).ThenInclude(p => p.Customer)
            // Only cover still running on the start date counts (stage 6: an ended or cancelled policy doesn't).
            .Where(pv => pv.Vehicle.VIN == vin && pv.Policy.CustomerId != customerId && (pv.CoveredUntil == null || pv.CoveredUntil >= start)
                && pv.Policy.ExpirationDate >= start && (pv.Policy.CancelledOn == null || pv.Policy.CancelledOn > start))
            .FirstOrDefaultAsync();
        checks.Add(new VehicleCheck(CheckElsewhere, elsewhere is null, elsewhere is null
            ? "This VIN isn't on another customer's policy"
            : $"This VIN is on {elsewhere.Policy.PolicyNumber} ({elsewhere.Policy.Customer.FirstName} {elsewhere.Policy.Customer.LastName}){(elsewhere.CoveredFrom is { } from ? $", covered since {from.ToString("d MMM yyyy", Us)}" : "")}"));

        checks.Add(new VehicleCheck(CheckStart, true, $"{start.ToString("d MMM yyyy", Us)}: today or later, at most {MaxDaysAhead} days ahead"));

        var value = input.Value!.Value;
        var valueOk = value is >= MinValue and <= MaxValue;
        checks.Add(new VehicleCheck(CheckValue, valueOk, valueOk
            ? $"{value.ToString("C0", Us)}: in the usual range"
            : $"{value.ToString("C0", Us)} is outside the usual {MinValue.ToString("C0", Us)}–{MaxValue.ToString("C0", Us)}"));

        var request = new VehicleRequest
        {
            CustomerId = customerId, PolicyId = policy.Id, Kind = VehicleRequestKind.Add,
            Vin = vin, LicensePlate = input.LicensePlate!.Trim().ToUpperInvariant(), Year = year, Make = make, Model = model,
            BodyType = decoded?.BodyType, VehicleClass = decoded?.VehicleClass ?? input.VehicleClass ?? VehicleClass.Standard,
            VehicleValue = value, StartDate = start,
            ChecksJson = JsonSerializer.Serialize(checks, Json),
            Status = checks.All(c => c.Passed) ? VehicleRequestStatus.Applied : VehicleRequestStatus.NeedsReview,
        };
        _context.VehicleRequests.Add(request);
        if (request.Status == VehicleRequestStatus.Applied)
        {
            Apply(request);
        }
        await _context.SaveChangesAsync();
        if (_notifier is not null) await _notifier.VehicleRequestAsync(request.Id);
        return (request, null);
    }

    public async Task<(VehicleRequest? Request, string? Error)> RequestRemoveAsync(int customerId, int policyVehicleId, DateOnly? endDate)
    {
        var link = await _context.PolicyVehicles.Include(pv => pv.Policy).Include(pv => pv.Vehicle)
            .FirstOrDefaultAsync(pv => pv.Id == policyVehicleId && pv.Policy.CustomerId == customerId);
        if (link is null || link.CoveredUntil is not null && link.CoveredUntil < Today)
        {
            return (null, "That car isn't on your policy.");
        }
        if (endDate is not { } end || end < Today || end > Today.AddDays(MaxDaysAhead))
        {
            return (null, $"Cover can end today or up to {MaxDaysAhead} days ahead.");
        }

        var open = await _context.Claims.CountAsync(c => c.Auto!.VehicleId == link.VehicleId && c.PolicyId == link.PolicyId
            && c.Status != ClaimStatus.Closed && c.Status != ClaimStatus.Denied && c.Status != ClaimStatus.Approved);
        var checks = new List<VehicleCheck>
        {
            new(CheckOpenClaims, open == 0, open == 0 ? "No open claim for this car" : $"{open} open claim{(open == 1 ? "" : "s")} for this car"),
        };
        var request = new VehicleRequest
        {
            CustomerId = customerId, PolicyId = link.PolicyId, Kind = VehicleRequestKind.Remove, VehicleId = link.VehicleId, EndDate = end,
            Vin = link.Vehicle.VIN, Year = link.Vehicle.Year, Make = link.Vehicle.Make, Model = link.Vehicle.Model, LicensePlate = link.Vehicle.LicensePlate,
            ChecksJson = JsonSerializer.Serialize(checks, Json),
            Status = open == 0 ? VehicleRequestStatus.Applied : VehicleRequestStatus.NeedsReview,
        };
        _context.VehicleRequests.Add(request);
        if (request.Status == VehicleRequestStatus.Applied)
        {
            link.CoveredUntil = end;
            LogApplied(request);
        }
        await _context.SaveChangesAsync();
        if (_notifier is not null) await _notifier.VehicleRequestAsync(request.Id);
        return (request, null);
    }

    // A senior adjuster decides a request that didn't pass every check.
    public async Task<string?> DecideAsync(int requestId, bool approve, string? reason, int employeeId)
    {
        var employee = await _context.Employees.FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee?.AdjusterLevel != AdjusterLevel.Senior)
        {
            return "Only a senior adjuster can decide vehicle requests.";
        }
        var request = await _context.VehicleRequests.FirstOrDefaultAsync(r => r.Id == requestId);
        if (request is null || request.Status != VehicleRequestStatus.NeedsReview)
        {
            return "This request has already been decided.";
        }
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < MinReasonLength)
        {
            return $"Write the reason the customer will see (at least {MinReasonLength} characters).";
        }

        (request.Status, request.DecisionReason, request.DecidedAt, request.DecidedByEmployeeId) =
            (approve ? VehicleRequestStatus.Approved : VehicleRequestStatus.Declined, text.Length > 500 ? text[..500] : text, DateTime.UtcNow, employeeId);
        if (approve)
        {
            if (request.Kind == VehicleRequestKind.Add)
            {
                Apply(request);
            }
            else
            {
                var link = await _context.PolicyVehicles.FirstAsync(pv => pv.PolicyId == request.PolicyId && pv.VehicleId == request.VehicleId);
                link.CoveredUntil = request.EndDate;
                LogApplied(request);
            }
        }
        _activityLogger.Log(ActivityAction.VehicleRequestDecided, null, nameof(VehicleRequest), request.Id,
            previousState: "Needs review", newState: approve ? "Approved" : "Declined", reason: request.DecisionReason);
        await _context.SaveChangesAsync();
        if (_notifier is not null) await _notifier.VehicleRequestAsync(request.Id);
        return null;
    }

    public Task<List<VehicleRequestDto>> ForCustomerAsync(int customerId) =>
        Query().Where(r => r.CustomerId == customerId).OrderByDescending(r => r.RequestedAt).Take(20).Select(r => ToDto(r)).ToListAsync();

    public Task<bool> IsSeniorAsync(int employeeId) =>
        _context.Employees.AnyAsync(e => e.Id == employeeId && e.AdjusterLevel == AdjusterLevel.Senior);

    public Task<List<VehicleRequestDto>> NeedingReviewAsync() =>
        Query().Where(r => r.Status == VehicleRequestStatus.NeedsReview).OrderBy(r => r.RequestedAt).Select(r => ToDto(r)).ToListAsync();

    private IQueryable<VehicleRequest> Query() =>
        _context.VehicleRequests.AsNoTracking().Include(r => r.Customer).Include(r => r.Policy).Include(r => r.DecidedByEmployee);

    private static VehicleRequestDto ToDto(VehicleRequest r) => new(
        r.Id, r.Kind, r.Status, r.Policy.PolicyNumber, $"{r.Customer.FirstName} {r.Customer.LastName}",
        $"{r.Year} {r.Make} {r.Model}", r.Vin, r.LicensePlate, r.BodyType, r.VehicleClass, r.VehicleValue, r.StartDate, r.EndDate,
        JsonSerializer.Deserialize<List<VehicleCheck>>(r.ChecksJson, Json) ?? new List<VehicleCheck>(),
        DateTime.SpecifyKind(r.RequestedAt, DateTimeKind.Utc), r.DecisionReason,
        r.DecidedByEmployee == null ? null : r.DecidedByEmployee.FirstName + " " + r.DecidedByEmployee.LastName);

    private void Apply(VehicleRequest request)
    {
        // Stage 6: a car ClaimSphere has seen before (an earlier policy, another owner) keeps its one record.
        var vehicle = _context.Vehicles.FirstOrDefault(v => v.VIN == request.Vin);
        if (vehicle is null)
        {
            vehicle = new Vehicle
            {
                CustomerId = request.CustomerId, Year = request.Year ?? 0, Make = request.Make ?? "", Model = request.Model ?? "",
                VIN = request.Vin ?? "", LicensePlate = request.LicensePlate ?? "", VehicleClass = request.VehicleClass ?? VehicleClass.Standard,
                VehicleValue = request.VehicleValue ?? 0m,
            };
            _context.Vehicles.Add(vehicle);
        }
        else
        {
            vehicle.CustomerId = request.CustomerId;
            vehicle.LicensePlate = request.LicensePlate ?? vehicle.LicensePlate;
            vehicle.VehicleValue = request.VehicleValue ?? vehicle.VehicleValue;
        }
        _context.PolicyVehicles.Add(new PolicyVehicle { PolicyId = request.PolicyId, Vehicle = vehicle, CoveredFrom = request.StartDate });
        request.Vehicle = vehicle;
        LogApplied(request);
    }

    private void LogApplied(VehicleRequest request) =>
        _activityLogger.Log(request.Kind == VehicleRequestKind.Add ? ActivityAction.VehicleAdded : ActivityAction.VehicleRemoved, null, nameof(VehicleRequest), request.Id,
            newState: request.Kind == VehicleRequestKind.Add
                ? $"{request.Year} {request.Make} {request.Model} added from {request.StartDate?.ToString("d MMM yyyy", Us)}"
                : $"{request.Year} {request.Make} {request.Model} covered until {request.EndDate?.ToString("d MMM yyyy", Us)}");
}

public record VehicleCheck(string Name, bool Passed, string Detail);

public record VinPreview(string Vin, bool WellFormed, bool CheckDigitRight, DecodedVin? Decoded);

public record AddVehicleInput(int PolicyId, string? Vin, string? LicensePlate, DateOnly? StartDate, decimal? Value,
    int? Year = null, string? Make = null, string? Model = null, VehicleClass? VehicleClass = null);

public record VehicleRequestDto(int Id, VehicleRequestKind Kind, VehicleRequestStatus Status, string PolicyNumber, string CustomerName,
    string Vehicle, string? Vin, string? LicensePlate, string? BodyType, VehicleClass? VehicleClass, decimal? VehicleValue,
    DateOnly? StartDate, DateOnly? EndDate, List<VehicleCheck> Checks, DateTime RequestedAt, string? DecisionReason, string? DecidedByName);
