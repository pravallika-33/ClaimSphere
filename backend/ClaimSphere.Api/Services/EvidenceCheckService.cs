using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// Loads what was read from a claim's documents, runs the evidence check (B1), keeps every finding
// on record and closes it: by the adjuster (with an outcome), when a new document fixes it, or
// when the adjuster corrects the incident type. Reading order per document: a confirmed review,
// then the latest ClaimSphere review, then the latest AI review, then what was read at upload.
public class EvidenceCheckService
{
    public const int MinimumNoteLength = 10;
    private const string HappenedKey = "happened";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;
    private readonly IWeatherHistory? _weather;
    private readonly IPlaceLocator? _places;

    public EvidenceCheckService(ApplicationDbContext context, IActivityLogger activityLogger, IWeatherHistory? weather = null, IPlaceLocator? places = null)
    {
        _context = context;
        _activityLogger = activityLogger;
        _weather = weather;
        _places = places;
    }

    public static bool CanResolve(Claim claim) => claim.Status is ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired;

    public async Task<EvidenceCheckResult> GetAsync(int claimId, CancellationToken cancellationToken = default)
    {
        await CarOnlyFeatures.RequireCarClaimAsync(_context, claimId, CarOnlyFeatures.RiskChecks, cancellationToken);
        var claim = await _context.Claims
            .Include(c => c.Auto!.Vehicle)
            .Include(c => c.PendingDocuments)
            .Include(c => c.Policy).ThenInclude(p => p.Coverages)
            .FirstAsync(c => c.Id == claimId, cancellationToken);
        var (inputs, unread) = await InputsAsync(claim, cancellationToken);
        var result = EvidenceCheck.Run(inputs);

        var records = await SyncAsync(claim, result.Findings.Where(f => !f.Minor).ToList(), cancellationToken);
        var requests = await _context.InformationRequests.AsNoTracking()
            .Where(r => r.ClaimId == claimId && r.EvidenceFindingKey != null && r.Status != InformationRequestStatus.Withdrawn)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
        var requestIds = requests.Select(r => r.Id).ToList();
        var answers = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.InformationRequestId != null && requestIds.Contains(d.InformationRequestId.Value))
            .Select(d => new { d.InformationRequestId, d.FileName })
            .ToListAsync(cancellationToken);
        var closers = records.Where(r => r.ClosedByEmployeeId is not null).Select(r => r.ClosedByEmployeeId!.Value).Distinct().ToList();
        var names = await _context.Employees.AsNoTracking()
            .Where(e => closers.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => $"{e.FirstName} {e.LastName}", cancellationToken);

        EvidenceFinding Decorate(EvidenceFinding f)
        {
            var record = records.FirstOrDefault(r => r.FindingKey == f.Key);
            var request = requests.FirstOrDefault(r => r.EvidenceFindingKey == f.Key);
            var requestDto = request is null ? null : new EvidenceRequestDto(Utc(request.CreatedAt), request.ResolvedAt is null ? null : Utc(request.ResolvedAt.Value),
                answers.Where(a => a.InformationRequestId == request.Id).Select(a => a.FileName).ToList());
            return f with
            {
                Resolution = !f.Minor && record is { ClosedAt: not null, Outcome: not null } ? new EvidenceResolutionDto(record.Outcome.Value, record.Note,
                    record.ClosedByEmployeeId is { } id && names.TryGetValue(id, out var name) ? name : null, Utc(record.ClosedAt.Value),
                    record.Outcome is EvidenceOutcome.FixedByNewDocument or EvidenceOutcome.ClaimCorrected) : null,
                Request = requestDto,
                SuggestedOutcome = requestDto?.AnsweredAt is not null ? EvidenceOutcome.ExplainedByCustomer : null,
            };
        }

        // Findings that closed because the documents no longer disagree (or the claim was
        // corrected) stay visible as closed.
        var gone = records.Where(r => r.Outcome is EvidenceOutcome.FixedByNewDocument or EvidenceOutcome.ClaimCorrected
                && result.Findings.All(f => f.Key != r.FindingKey))
            .Select(r => Decorate(new EvidenceFinding(r.FindingKey, "", r.Title, "", new List<string>(), new List<int>()) { Current = false }));
        var findings = result.Findings.Select(Decorate).Concat(gone).ToList();

        var open = findings.Count(f => f.Current && !f.Minor && f.Resolution is null);
        var status = open > 0 ? EvidenceStatus.ToLookAt
            : findings.Any(f => !f.Minor) ? EvidenceStatus.AllExplained
            : result.Status == EvidenceStatus.ToLookAt ? EvidenceStatus.Consistent : result.Status;
        return result with { Status = status, Findings = findings, UnreadDocumentIds = unread, WeatherPlace = inputs.Weather?.Place };
    }

    // Null on success, or a reason the adjuster can read.
    public async Task<string?> ResolveAsync(Claim claim, string findingKey, EvidenceOutcome outcome, string? note, int employeeId)
    {
        if (!CanResolve(claim))
        {
            return "Start review to resolve findings.";
        }
        if (outcome is not (EvidenceOutcome.HonestMistake or EvidenceOutcome.ExplainedByCustomer or EvidenceOutcome.NotResolved))
        {
            return "Choose how it was resolved.";
        }

        var finding = (await GetAsync(claim.Id)).Findings.FirstOrDefault(f => f.Key == findingKey && f.Current && !f.Minor);
        if (finding is null)
        {
            return "This finding is no longer in the evidence check.";
        }
        if (finding.Resolution is not null)
        {
            return "This finding has already been resolved.";
        }

        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var noteNeeded = outcome == EvidenceOutcome.NotResolved || (outcome == EvidenceOutcome.HonestMistake && finding.MoneyAtStake is not null);
        if (noteNeeded && (text is null || text.Length < MinimumNoteLength))
        {
            return outcome == EvidenceOutcome.NotResolved
                ? $"Write what doesn't hold up (at least {MinimumNoteLength} characters)."
                : $"Money is at stake: write why it's an honest mistake (at least {MinimumNoteLength} characters).";
        }

        var record = await _context.ClaimEvidenceFindings.FirstAsync(r => r.ClaimId == claim.Id && r.FindingKey == findingKey);
        Close(record, outcome, text, employeeId);
        await _context.SaveChangesAsync();
        return null;
    }

    public async Task<string?> ReopenAsync(Claim claim, string findingKey)
    {
        if (!CanResolve(claim))
        {
            return "Findings can only be reopened while the claim is under review.";
        }
        var record = await _context.ClaimEvidenceFindings.FirstOrDefaultAsync(r => r.ClaimId == claim.Id && r.FindingKey == findingKey);
        if (record is null || record.ClosedAt is null || record.Outcome is not (EvidenceOutcome.HonestMistake or EvidenceOutcome.ExplainedByCustomer or EvidenceOutcome.NotResolved))
        {
            return "Only a finding you resolved can be reopened.";
        }

        var was = record.Outcome;
        (record.ClosedAt, record.Outcome, record.Note, record.ClosedByEmployeeId) = (null, null, null, null);
        _activityLogger.Log(ActivityAction.EvidenceExplanationRemoved, claim.Id, nameof(ClaimEvidenceFinding), record.Id,
            previousState: was is null ? null : OutcomeWords(was.Value), newState: $"Reopened: {record.Title}");
        await _context.SaveChangesAsync();
        return null;
    }

    // Incident type correction ------------------------------------------------------------------

    public static readonly IncidentType[] CorrectableTypes =
    {
        IncidentType.CollisionWithVehicleOrObject, IncidentType.Theft, IncidentType.WeatherOrNaturalEvent, IncidentType.Vandalism,
    };

    public async Task<(IncidentTypePreview? Preview, string? Error)> PreviewCorrectionAsync(Claim claim, IncidentType to)
    {
        if (!CorrectableTypes.Contains(to))
        {
            return (null, "Choose a collision, theft, weather or vandalism.");
        }
        var check = await GetAsync(claim.Id);
        var full = await _context.Claims.AsNoTracking().Include(c => c.Policy).ThenInclude(p => p.Coverages).FirstAsync(c => c.Id == claim.Id);
        var coverages = full.Policy.Coverages.ToList();
        var loss = await LossAsync(full);

        var from = full.IncidentType;
        var paysFrom = EvidenceCheck.Pays(coverages, loss, from);
        var paysTo = EvidenceCheck.Pays(coverages, loss, to);
        decimal? difference = paysFrom is null || paysTo is null ? null : paysFrom - paysTo;
        var money = difference switch
        {
            null => "The cost isn't known yet, so the money difference can't be worked out.",
            0 => "No money difference for this claim.",
            > 0 => $"The customer's version would have paid {difference.Value.ToString("C0", Us)} more.",
            _ => $"The corrected version pays {(-difference.Value).ToString("C0", Us)} more than the customer's.",
        };

        // What backs each version; calm weather counts against a weather claim.
        var supportFrom = check.Support.Where(s => s.Supports == from).ToList();
        var supportTo = check.Support.Where(s => s.Supports == to || s.Against == from).ToList();
        var backingTo = check.Support.Where(s => s.Supports == to).ToList();
        string? warning = backingTo.Count > 0 && backingTo.All(s => !s.Independent)
            ? $"Only the customer's own documents support {EvidenceCheck.Words(to)}. Check it independently before correcting."
            : backingTo.Count == 0 ? $"Nothing in the evidence points to {EvidenceCheck.Words(to)} yet." : null;

        return (new IncidentTypePreview(
            from, IntakeDraftBuilder.IncidentTypeLabels[(int)from], EvidenceCheck.CoverageWords(coverages, from), paysFrom,
            to, IntakeDraftBuilder.IncidentTypeLabels[(int)to], EvidenceCheck.CoverageWords(coverages, to), paysTo,
            difference, money, supportFrom, supportTo, warning, await BlockerAsync(full, to)), null);
    }

    public async Task<string?> CorrectIncidentTypeAsync(Claim claim, IncidentType to, string? reason, int employeeId)
    {
        var (preview, error) = await PreviewCorrectionAsync(claim, to);
        if (preview is null)
        {
            return error;
        }
        if (preview.Blocker is not null)
        {
            return preview.Blocker;
        }
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < MinimumNoteLength)
        {
            return $"Write why the type is corrected (at least {MinimumNoteLength} characters).";
        }

        var tracked = await _context.Claims.Include(c => c.Policy).ThenInclude(p => p.Coverages).Include(c => c.ClaimCoverages)
            .FirstAsync(c => c.Id == claim.Id);
        var from = tracked.IncidentType;
        tracked.IncidentType = to;
        tracked.IncidentTypeLabel = IntakeDraftBuilder.IncidentTypeLabels[(int)to];

        // Coverages follow the corrected type, by the same rule as a new claim.
        var included = CoverageComponents.Derive(to, IncidentFacts.From(tracked), tracked.Policy.Coverages)
            .Where(c => c.IsIncluded && c.PolicyCoverageId is not null).Select(c => c.PolicyCoverageId!.Value).Distinct().ToList();
        foreach (var link in tracked.ClaimCoverages.Where(cc => !included.Contains(cc.PolicyCoverageId)).ToList())
        {
            _context.ClaimCoverages.Remove(link);
        }
        foreach (var id in included.Where(id => tracked.ClaimCoverages.All(cc => cc.PolicyCoverageId != id)))
        {
            _context.ClaimCoverages.Add(new ClaimCoverage { ClaimId = tracked.Id, PolicyCoverageId = id });
        }

        var correction = new ClaimIncidentTypeCorrection
        {
            ClaimId = tracked.Id, FromType = from, ToType = to,
            FromCoverage = preview.FromCoverage, ToCoverage = preview.ToCoverage,
            CustomerVersionPaysMore = preview.CustomerVersionPaysMore,
            Reason = text.Length > 500 ? text[..500] : text, CorrectedByEmployeeId = employeeId,
        };
        _context.ClaimIncidentTypeCorrections.Add(correction);

        // The "what happened" finding is closed by the correction (recorded first if it wasn't yet).
        var record = await _context.ClaimEvidenceFindings.FirstOrDefaultAsync(r => r.ClaimId == tracked.Id && r.FindingKey == HappenedKey);
        if (record is null)
        {
            record = new ClaimEvidenceFinding { ClaimId = tracked.Id, FindingKey = HappenedKey, Title = $"Reported as {EvidenceCheck.Words(from)}" };
            _context.ClaimEvidenceFindings.Add(record);
        }
        if (record.IsOpen)
        {
            Close(record, EvidenceOutcome.ClaimCorrected, $"Incident type corrected to {EvidenceCheck.Words(to)}: {correction.Reason}", employeeId, log: false);
        }

        _activityLogger.Log(ActivityAction.IncidentTypeCorrected, tracked.Id, nameof(Claim), tracked.Id,
            previousState: preview.FromLabel,
            newState: $"Incident type corrected: {preview.FromLabel} → {preview.ToLabel} · {preview.FromCoverage} → {preview.ToCoverage} · {preview.MoneyText}",
            reason: correction.Reason);
        await _context.SaveChangesAsync();
        return null;
    }

    // Why the type can't be corrected right now, or null.
    private async Task<string?> BlockerAsync(Claim claim, IncidentType to)
    {
        if (!CanResolve(claim))
        {
            return "The incident type can only be corrected while the claim is under review.";
        }
        if (to == claim.IncidentType)
        {
            return "That is already the claim's incident type.";
        }
        var evaluated = await _context.ClaimEvaluations.AnyAsync(e => e.ClaimId == claim.Id);
        return evaluated
            ? "An evaluation has already been started for the current coverage, so the type can't be corrected any more."
            : null;
    }

    // Bookkeeping ------------------------------------------------------------------------------

    // Keeps a record of every finding raised; closes the ones the documents no longer show and
    // reopens one that comes back after a new document had fixed it.
    private async Task<List<ClaimEvidenceFinding>> SyncAsync(Claim claim, List<EvidenceFinding> current, CancellationToken cancellationToken)
    {
        var records = await _context.ClaimEvidenceFindings.Where(r => r.ClaimId == claim.Id).ToListAsync(cancellationToken);
        foreach (var finding in current)
        {
            var record = records.FirstOrDefault(r => r.FindingKey == finding.Key);
            if (record is null)
            {
                record = new ClaimEvidenceFinding { ClaimId = claim.Id, FindingKey = finding.Key };
                _context.ClaimEvidenceFindings.Add(record);
                records.Add(record);
            }
            else if (record.Outcome == EvidenceOutcome.FixedByNewDocument)
            {
                (record.ClosedAt, record.Outcome, record.Note) = (null, null, null);
            }
            var title = finding.Title.Length > 300 ? finding.Title[..300] : finding.Title;
            if (record.Title != title) record.Title = title;
            if (record.MoneyAtStake != (finding.MoneyAtStake is not null)) record.MoneyAtStake = finding.MoneyAtStake is not null;
        }
        foreach (var record in records.Where(r => r.IsOpen && current.All(f => f.Key != r.FindingKey)))
        {
            Close(record, EvidenceOutcome.FixedByNewDocument, null, null);
        }
        if (!_context.ChangeTracker.HasChanges())
        {
            return records;
        }
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return records;
        }
        catch (DbUpdateException)
        {
            // The claim page asks for several checks at once: another request recorded the same
            // finding first. Keep its record and carry on with what's in the database.
            foreach (var entry in _context.ChangeTracker.Entries<ClaimEvidenceFinding>().ToList())
            {
                entry.State = EntityState.Detached;
            }
            foreach (var entry in _context.ChangeTracker.Entries<ActivityLog>().Where(e => e.State == EntityState.Added).ToList())
            {
                entry.State = EntityState.Detached;   // the other request logged it
            }
            return await _context.ClaimEvidenceFindings.Where(r => r.ClaimId == claim.Id).ToListAsync(cancellationToken);
        }
    }

    private void Close(ClaimEvidenceFinding record, EvidenceOutcome outcome, string? note, int? employeeId, bool log = true)
    {
        record.ClosedAt = DateTime.UtcNow;
        record.Outcome = outcome;
        record.Note = note is { Length: > 500 } ? note[..500] : note;
        record.ClosedByEmployeeId = employeeId;
        if (log)
        {
            _activityLogger.Log(ActivityAction.EvidenceExplained, record.ClaimId, nameof(ClaimEvidenceFinding), record.Id,
                previousState: "To look at", newState: $"{OutcomeWords(outcome)}: {record.Title}", reason: record.Note);
        }
    }

    public static string OutcomeWords(EvidenceOutcome outcome) => outcome switch
    {
        EvidenceOutcome.HonestMistake => "Honest mistake",
        EvidenceOutcome.ExplainedByCustomer => "Explained by the customer",
        EvidenceOutcome.NotResolved => "Not resolved",
        EvidenceOutcome.FixedByNewDocument => "Fixed by a new document",
        _ => "Claim corrected",
    };

    // Inputs -----------------------------------------------------------------------------------

    private async Task<decimal?> LossAsync(Claim claim)
    {
        var (inputs, _) = await InputsAsync(claim, CancellationToken.None, weather: false);
        return inputs.Estimate?.Value.Total ?? claim.EstimatedLossAmount;
    }

    private async Task<(EvidenceInputs Inputs, List<int> Unread)> InputsAsync(Claim claim, CancellationToken cancellationToken, bool weather = true)
    {
        var readings = await DocumentReadings.LoadAsync(_context, new[] { claim.Id }, cancellationToken);

        EvidenceDocument<T>? Latest<T>(Func<DocumentReading, T?> pick) where T : class =>
            readings.Select(r => pick(r) is { } value ? new EvidenceDocument<T>(r.Document.Id, r.Document.FileName, value) : null)
                .FirstOrDefault(x => x is not null);

        var photos = readings.Where(r => r.Photo is not null).Reverse()
            .Select(r => new EvidenceDocument<PhotoExtraction>(r.Document.Id, r.Document.FileName, r.Photo!)).ToList();
        var awaited = claim.PendingDocuments
            .Where(p => p.IsOutstanding && p.DocumentType is ClaimDocumentType.RepairEstimate or ClaimDocumentType.PoliceReport)
            .OrderBy(p => p.DueAt)
            .Select(p => $"the {(p.DocumentType == ClaimDocumentType.RepairEstimate ? "repair estimate" : "police report")} (due {p.DueAt.ToString("d MMM", Us)})")
            .FirstOrDefault();

        var unread = readings.Where(r => r.Unread).Select(r => r.Document.Id).ToList();
        var inputs = new EvidenceInputs(claim, Latest(r => r.Estimate), Latest(r => r.Police), photos, awaited)
        {
            Coverages = claim.Policy?.Coverages.ToList() ?? new List<PolicyCoverage>(),
        };
        if (weather && EvidenceCheck.NeedsWeather(inputs))
        {
            inputs = inputs with { Weather = await WeatherAsync(claim, inputs, cancellationToken) };
        }
        return (inputs, unread);
    }

    // The weather where and when it happened, looked up once per place and date. The place is the
    // claim's location, else the police report's town, else where the photos were taken. Only a
    // position and a date leave ClaimSphere.
    private async Task<WeatherRecord?> WeatherAsync(Claim claim, EvidenceInputs inputs, CancellationToken cancellationToken)
    {
        var police = inputs.Police?.Value;
        var policePlace = police is null ? null : string.Join(", ", new[] { police.City, police.State, police.Zip }.Where(v => !string.IsNullOrWhiteSpace(v)));
        var photo = inputs.Photos.Select(p => p.Value).FirstOrDefault(p => p.Latitude is not null && p.Longitude is not null);
        var key = FormattableString.Invariant($"{claim.IncidentDate:yyyy-MM-dd}|{claim.IncidentLocation}|{policePlace}|{photo?.Latitude:0.###},{photo?.Longitude:0.###}");

        // A lookup that found nothing is remembered for an hour, so pages don't wait on it again.
        if (Read<CachedWeather>(claim.WeatherJson ?? "") is { } cached && cached.Key == key
            && (cached.Day is not null || cached.CheckedAt > DateTime.UtcNow.AddHours(-1)))
        {
            return cached.Day is null ? null : new WeatherRecord(cached.Day, cached.Place);
        }
        if (_weather is null)
        {
            return null;
        }

        PlaceLocation? place = null;
        if (_places is not null)
        {
            place = await _places.LocateAsync(claim.IncidentLocation, cancellationToken);
            if (place is null && !string.IsNullOrEmpty(policePlace)) place = await _places.LocateAsync(policePlace, cancellationToken);
        }
        if (place is null && photo is not null)
        {
            var label = string.Join(", ", new[] { photo.PlaceCity, photo.PlaceState }.Where(v => !string.IsNullOrWhiteSpace(v)));
            place = new PlaceLocation(photo.Latitude!.Value, photo.Longitude!.Value, label.Length > 0 ? $"{label} (where the photos were taken)" : "where the photos were taken");
        }
        var day = place is null ? null : await _weather.GetDayAsync(place.Latitude, place.Longitude, claim.IncidentDate, cancellationToken);
        claim.WeatherJson = JsonSerializer.Serialize(new CachedWeather(key, place?.Label ?? "", day, DateTime.UtcNow), Json);
        await _context.SaveChangesAsync(cancellationToken);
        return day is null ? null : new WeatherRecord(day, place!.Label);
    }

    private record CachedWeather(string Key, string Place, WeatherDay? Day, DateTime CheckedAt);

    private static T? Read<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

public record IncidentTypePreview(
    IncidentType From, string FromLabel, string FromCoverage, decimal? FromPays,
    IncidentType To, string ToLabel, string ToCoverage, decimal? ToPays,
    decimal? CustomerVersionPaysMore, string MoneyText,
    List<EvidenceSupport> SupportFrom, List<EvidenceSupport> SupportTo,
    string? Warning,
    string? Blocker);
