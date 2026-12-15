using System.Globalization;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;

namespace ClaimSphere.Api.Services;

// The evidence consistency check (B1): does the customer's story agree with the police report,
// the repair estimate and the photos? Plain C# rules over what was already read from the
// documents; no AI call. The findings are information for the adjuster, never a decision: they
// don't block verification, approval or anything else.
public static class EvidenceCheck
{
    public const string TopicHappened = "What happened";
    public const string TopicArea = "Damaged area";
    public const string TopicWhen = "When";
    public const string TopicWhere = "Where";
    public const string TopicVehicle = "Vehicle";

    // A photo taken this long after the incident may show later damage.
    public const int PhotoLateDays = 30;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly string[] Opposites = { "Front|Rear", "Rear|Front", "Left side|Right side", "Right side|Left side" };

    public static EvidenceCheckResult Run(EvidenceInputs input)
    {
        var claim = input.Claim;
        var findings = new List<EvidenceFinding>();
        var support = new List<EvidenceSupport>();
        var topics = new List<EvidenceTopic>
        {
            Happened(input, findings, support),
            Area(input, findings),
            When(input, findings),
            Where(input, findings),
            Vehicle(input, findings),
        };

        // Every row has a cell per source: the story, police report, estimate, photos and weather records.
        topics = topics.Select(t => t.Cells.Count < 5 ? t with { Cells = t.Cells.Append(EvidenceCell.None).ToList() } : t).ToList();

        var status = findings.Any(f => !f.Minor) ? EvidenceStatus.ToLookAt
            : input.Estimate is null && input.Police is null ? EvidenceStatus.NotEnough
            : EvidenceStatus.Consistent;
        string? note = status != EvidenceStatus.NotEnough ? null
            : input.Photos.Count == 0 ? "No documents have been read yet. ClaimSphere checks the story as soon as one arrives."
            : $"Only photos so far, and they agree with the customer's story. ClaimSphere checks again when {input.AwaitedDocument ?? "a repair estimate or police report"} arrives.";
        return new EvidenceCheckResult(status, note, topics, findings) { Support = support };
    }

    // What happened -----------------------------------------------------------------------------

    private static EvidenceTopic Happened(EvidenceInputs input, List<EvidenceFinding> findings, List<EvidenceSupport> support)
    {
        var claim = input.Claim;
        var story = claim.IncidentType is IncidentType.CollisionWithVehicleOrObject or IncidentType.Theft
            or IncidentType.WeatherOrNaturalEvent or IncidentType.Vandalism ? claim.IncidentType : (IncidentType?)null;
        var police = Type(input.Police?.Value.CrashType);
        var estimate = Type(input.Estimate?.Value.TypeOfLoss);

        // What the photos look like: the kind most photos show.
        var kinds = input.Photos.Select(p => p.Value.DamageKind).Where(k => k is not null && k != "Other").Select(k => k!).ToList();
        var photoKind = kinds.GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var photos = KindType(photoKind);
        var weather = input.Weather;

        var storyLabel = claim.IncidentTypeLabel.Length > 0 ? claim.IncidentTypeLabel : IntakeDraftBuilder.IncidentTypeLabels[(int)claim.IncidentType];
        if (story is not null) support.Add(new EvidenceSupport("Customer's story", story, null, false, storyLabel));
        if (police is not null) support.Add(new EvidenceSupport("Police report", police, null, true, $"Police report: {input.Police!.Value.CrashType}"));
        if (estimate is not null) support.Add(new EvidenceSupport("Repair estimate", estimate, null, false, $"Repair estimate: {input.Estimate!.Value.TypeOfLoss}"));
        if (photos is not null) support.Add(new EvidenceSupport("Photos", photos, null, true, $"Photos: {KindWords(photoKind!)} ({kinds.Count(k => k == photoKind)} of {input.Photos.Count})"));
        if (weather is not null)
        {
            support.Add(weather.Day.Storm
                ? new EvidenceSupport("Weather records", IncidentType.WeatherOrNaturalEvent, null, true, $"Weather records: {weather.Day.Summary()}")
                : new EvidenceSupport("Weather records", null, IncidentType.WeatherOrNaturalEvent, true, $"Weather records: {weather.Day.Summary()}"));
        }

        // Sources that point somewhere else than the story. The weather counts against a weather
        // claim on a calm day, and for weather when another source already points there.
        var odd = new List<(string Name, IncidentType? Type, List<int> DocumentIds)>();
        if (story is not null)
        {
            if (police is not null && police != story) odd.Add(("the police report", police, new List<int> { input.Police!.DocumentId }));
            if (estimate is not null && estimate != story) odd.Add(("the estimate", estimate, new List<int> { input.Estimate!.DocumentId }));
            if (photos is not null && photos != story) odd.Add(("the photos", photos, input.Photos.Where(p => p.Value.DamageKind == photoKind).Select(p => p.DocumentId).ToList()));
            if (weather is not null)
            {
                if (story == IncidentType.WeatherOrNaturalEvent && !weather.Day.Storm) odd.Add(("the weather records", null, new List<int>()));
                else if (story != IncidentType.WeatherOrNaturalEvent && weather.Day.Storm && odd.Any(o => o.Type == IncidentType.WeatherOrNaturalEvent))
                    odd.Add(("the weather records", IncidentType.WeatherOrNaturalEvent, new List<int>()));
            }
        }

        if (odd.Count > 0)
        {
            var agree = new List<string> { "the claim" };
            if (police is not null && police == story) agree.Add("the police report");
            if (estimate is not null && estimate == story) agree.Add("the estimate");
            if (photos is not null && photos == story) agree.Add("the photos");

            var parts = odd.GroupBy(o => o.Type).Select(g => g.Key is null
                ? $"{Join(g.Select(o => o.Name))} show no storm that day"
                : $"{Join(g.Select(o => o.Name))} point{(g.Count() == 1 && g.First().Name != "the photos" && g.First().Name != "the weather records" ? "s" : "")} to {Words(g.Key.Value)}");
            var title = $"{Cap(Join(parts))}, but {Join(agree)} say{(agree.Count == 1 ? "s" : "")} {Words(story!.Value)}";

            var reason = new List<string> { $"The customer reported {Words(story.Value)} (“{storyLabel}”)." };
            if (input.Police is { } pr && pr.Value.CrashType is { } crash) reason.Add($"The police report's crash type is “{crash}”.");
            if (input.Estimate is { } est && est.Value.TypeOfLoss is { } loss) reason.Add($"The estimate's type of loss is “{loss}”.");
            if (photoKind is not null) reason.Add($"The photos show {KindWords(photoKind)}.");
            if (weather is not null) reason.Add($"Weather records near {weather.Place} on {Day(claim.IncidentDate)}: {Lower(weather.Day.Summary())}.");

            var alternative = odd.Select(o => o.Type).FirstOrDefault(t => t is not null);
            var money = alternative is null ? null : MoneyAtStake(input, story.Value, alternative.Value, support);

            findings.Add(new EvidenceFinding("happened", TopicHappened, title, string.Join(" ", reason),
                new[] { "Customer's story" }.Concat(odd.Select(o => Cap(o.Name))).ToList(),
                odd.SelectMany(o => o.DocumentIds).Distinct().ToList()) { MoneyAtStake = money });
        }

        EvidenceCell Cell(string? text, IncidentType? type) => text is null ? EvidenceCell.None
            : new EvidenceCell(text, story is null || type is null || type == story ? EvidenceMark.Fits : EvidenceMark.DoesNotFit);
        var weatherCell = weather is null ? EvidenceCell.None
            : new EvidenceCell(weather.Day.Summary(), odd.Any(o => o.Name == "the weather records") ? EvidenceMark.DoesNotFit : EvidenceMark.Fits);

        return new EvidenceTopic(TopicHappened, new List<EvidenceCell>
        {
            new(storyLabel, EvidenceMark.Fits),
            Cell(input.Police?.Value.CrashType, police),
            Cell(input.Estimate?.Value.TypeOfLoss, estimate),
            Cell(photoKind is null ? null : $"{Cap(KindWords(photoKind))} ({kinds.Count(k => k == photoKind)} of {input.Photos.Count})", photos),
            weatherCell,
        });
    }

    // What each version would pay, from the estimate or the reported cost. Null when it's the same.
    private static string? MoneyAtStake(EvidenceInputs input, IncidentType story, IncidentType alternative, List<EvidenceSupport> support)
    {
        var (storyCoverage, storyPays) = Payout(input, story);
        var (otherCoverage, otherPays) = Payout(input, alternative);
        if (storyCoverage == otherCoverage) return null;

        var storyIncluded = Included(input, story);
        var otherIncluded = Included(input, alternative);
        string text;
        if (storyIncluded != otherIncluded)
        {
            var (covered, notCovered) = storyIncluded ? (story, alternative) : (alternative, story);
            text = $"{Cap(Words(notCovered))} isn't covered on this policy ({CoverageWords(input, notCovered)}); {Words(covered)} is ({CoverageWords(input, covered)}).";
        }
        else if (storyPays is not null && otherPays is not null && storyPays != otherPays)
        {
            text = $"As {Words(story)} it pays up to {storyPays.Value.ToString("C0", Us)} ({CoverageWords(input, story)}); as {Words(alternative)}, up to {otherPays.Value.ToString("C0", Us)} ({CoverageWords(input, alternative)}).";
        }
        else if (Deductible(input, story) != Deductible(input, alternative))
        {
            text = $"As {Words(story)}: {CoverageWords(input, story)}. As {Words(alternative)}: {CoverageWords(input, alternative)}.";
        }
        else
        {
            return null;
        }

        // Which version pays the customer more, and is it backed only by their own documents?
        var storyBetter = storyIncluded && !otherIncluded || (storyPays ?? 0) > (otherPays ?? 0);
        var better = storyBetter ? story : alternative;
        var backers = support.Where(s => s.Supports == better).ToList();
        if (backers.Count > 0 && backers.All(s => !s.Independent))
        {
            text += $" Only the customer's own documents ({Join(backers.Select(b => Lower(b.Source)))}) support {Words(better)}.";
        }
        return text;
    }

    private static PolicyCoverage? CoverageFor(EvidenceInputs input, IncidentType type) => CoverageFor(input.Coverages, type);

    private static bool Included(EvidenceInputs input, IncidentType type) => CoverageFor(input, type)?.IsIncluded == true;

    private static decimal? Deductible(EvidenceInputs input, IncidentType type) => CoverageFor(input, type)?.Deductible;

    private static (CoverageType? Coverage, decimal? Pays) Payout(EvidenceInputs input, IncidentType type) =>
        (CoverageComponents.OwnVehicleCoverage(type), Pays(input.Coverages, input.Estimate?.Value.Total ?? input.Claim.EstimatedLossAmount, type));

    private static string CoverageWords(EvidenceInputs input, IncidentType type) => CoverageWords(input.Coverages, type);

    public static PolicyCoverage? CoverageFor(IEnumerable<PolicyCoverage> coverages, IncidentType type) =>
        CoverageComponents.OwnVehicleCoverage(type) is { } c ? coverages.FirstOrDefault(pc => pc.CoverageType == c) : null;

    // What the own-car damage would pay under this kind of incident: 0 when its coverage isn't
    // on the policy, null when the cost isn't known.
    public static decimal? Pays(IEnumerable<PolicyCoverage> coverages, decimal? loss, IncidentType type)
    {
        var pc = CoverageFor(coverages, type);
        if (pc is null || !pc.IsIncluded) return 0m;
        return loss is null ? null : PayableCalculator.Calculate(loss.Value, pc.Deductible ?? 0, pc.Limit ?? decimal.MaxValue).Payable;
    }

    // e.g. "Collision, $1,000 deductible" or "no Comprehensive".
    public static string CoverageWords(IEnumerable<PolicyCoverage> coverages, IncidentType type)
    {
        var coverage = CoverageComponents.OwnVehicleCoverage(type);
        if (coverage is null) return "no own-vehicle coverage";
        var pc = CoverageFor(coverages, type);
        var label = CoverageComponents.Label(coverage.Value);
        return pc is null || !pc.IsIncluded ? $"no {label}" : $"{label}, {(pc.Deductible ?? 0).ToString("C0", Us)} deductible";
    }

    public static string Words(IncidentType type) => type switch
    {
        IncidentType.CollisionWithVehicleOrObject => "a collision",
        IncidentType.Theft => "a theft",
        IncidentType.WeatherOrNaturalEvent => "weather damage",
        IncidentType.Vandalism => "vandalism",
        _ => "something else",
    };

    // Whether the weather matters for this claim: someone says weather, or the photos show hail.
    public static bool NeedsWeather(EvidenceInputs input) =>
        input.Claim.IncidentType == IncidentType.WeatherOrNaturalEvent
        || Type(input.Estimate?.Value.TypeOfLoss) == IncidentType.WeatherOrNaturalEvent
        || Type(input.Police?.Value.CrashType) == IncidentType.WeatherOrNaturalEvent
        || input.Photos.Any(p => p.Value.DamageKind == "Hail");

    private static IncidentType? KindType(string? kind) => kind switch
    {
        "Hail" => IncidentType.WeatherOrNaturalEvent,
        "Impact" => IncidentType.CollisionWithVehicleOrObject,
        "Break-in" => IncidentType.Theft,
        "Vandalism" => IncidentType.Vandalism,
        _ => null,
    };

    private static string KindWords(string kind) => kind switch
    {
        "Hail" => "a hail pattern (small dents spread over the panels)",
        "Impact" => "impact damage",
        "Break-in" => "signs of a break-in",
        "Vandalism" => "vandalism (scratches, graffiti or slashed tires)",
        _ => "other damage",
    };

    private static IncidentType? Type(string? text) =>
        IntakeDraftBuilder.MapIncidentType(text) is { } t ? Enum.Parse<IncidentType>(t) : null;

    // Damaged area ------------------------------------------------------------------------------

    private static EvidenceTopic Area(EvidenceInputs input, List<EvidenceFinding> findings)
    {
        var claim = input.Claim;
        var sources = new List<AreaSource>();

        var storyAreas = claim.Auto!.DamagedArea is not null ? new HashSet<string> { claim.Auto!.DamagedArea } : AreasInStory(claim.IncidentDescription);
        var story = new AreaSource("Customer's story", "the customer", null, storyAreas, Describe(storyAreas));
        sources.Add(story);

        AreaSource? police = null;
        if (input.Police is { } p)
        {
            var areas = AreasInStory(p.Value.Narrative);
            police = new AreaSource("Police report", "the police report", p.DocumentId, areas, areas.Count == 0 ? null : $"{Describe(areas)} · from the narrative");
            sources.Add(police);
        }

        AreaSource? estimate = null;
        if (input.Estimate is { } e)
        {
            var (areas, parts) = AreasInEstimate(e.Value);
            estimate = new AreaSource("Estimate", "the estimate", e.DocumentId, areas,
                areas.Count == 0 ? null : parts.Count == 0 ? Describe(areas) : $"{Describe(areas)} · {string.Join(", ", parts.Take(4)).ToLowerInvariant()}");
            sources.Add(estimate);
        }

        AreaSource? photos = null;
        var photoAreas = input.Photos.Select(ph => ph.Value.DamagedArea).Where(a => a is not null && a != "Other").Select(a => a!).ToList();
        if (input.Photos.Count > 0)
        {
            var areas = photoAreas.ToHashSet();
            photos = new AreaSource("Photos", "the photos", null, areas,
                areas.Count == 0 ? null : $"{Describe(areas)} ({photoAreas.Count} photo{(photoAreas.Count == 1 ? "" : "s")})");
            sources.Add(photos);
        }

        // A source is odd when it points to the opposite end of the car from a source that more
        // of the evidence agrees with, sharing no area with it (a chain collision with front and
        // rear damage never is). With only the story and one document, the document is the odd
        // one; an even split names nobody.
        var withAreas = sources.Where(s => s.Areas.Count > 0).ToList();
        int Support(AreaSource s) => withAreas.Count(o => o.Areas.Overlaps(s.Areas));
        var odd = withAreas.Where(s => withAreas.Any(o => Conflicts(s, o)
            && (Support(o) > Support(s) || withAreas.Count == 2 && o == story))).ToList();
        var split = odd.Count == 0 && withAreas.Any(s => withAreas.Any(o => Conflicts(s, o)));

        var reason = Sentence(withAreas.Select(s => $"{Cap(s.Name)}: {s.Text}")) + ".";
        if (odd.Count > 0)
        {
            var rest = withAreas.Except(odd).ToList();
            var restAreas = rest.SelectMany(r => r.Areas).GroupBy(a => a).OrderByDescending(g => g.Count()).First().Key;
            var title = $"{Cap(Join(odd.Select(o => o == estimate ? $"{o.Name} repairs the {Lower(Describe(o.Areas))}" : $"{o.Name} show{(o == photos ? "" : "s")} {Lower(Describe(o.Areas))} damage")))}, "
                + $"but {(rest.Count > 1 ? "everything else points" : $"{rest[0].Name} points")} to the {Lower(restAreas)}";
            reason += (odd.Contains(estimate!) ? " The repairs may be for other damage or a different accident." : "")
                + (odd.Contains(photos!) ? " The photos may show other damage or another car." : "");
            findings.Add(new EvidenceFinding("area", TopicArea, title, reason,
                withAreas.Select(s => s.Label).ToList(),
                odd.Where(o => o.DocumentId is not null).Select(o => o.DocumentId!.Value)
                    .Concat(odd.Contains(photos!) ? input.Photos.Select(ph => ph.DocumentId) : Enumerable.Empty<int>()).ToList()));
        }
        else if (split)
        {
            findings.Add(new EvidenceFinding("area", TopicArea, "The evidence disagrees on which end of the car was damaged", reason,
                withAreas.Select(s => s.Label).ToList(),
                withAreas.Where(s => s.DocumentId is not null).Select(s => s.DocumentId!.Value).ToList()));
        }

        EvidenceCell Cell(AreaSource? s) => s?.Text is null ? EvidenceCell.None
            : new EvidenceCell(s.Text, odd.Contains(s) || split && withAreas.Any(o => Conflicts(s, o)) ? EvidenceMark.DoesNotFit : EvidenceMark.Fits);
        return new EvidenceTopic(TopicArea, new List<EvidenceCell> { Cell(story), Cell(police), Cell(estimate), Cell(photos) });
    }

    private record AreaSource(string Label, string Name, int? DocumentId, HashSet<string> Areas, string? Text);

    private static bool Conflicts(AreaSource a, AreaSource b) =>
        !a.Areas.Overlaps(b.Areas) && a.Areas.Any(x => b.Areas.Any(y => Opposites.Contains($"{x}|{y}")));

    // Areas named in the customer's or the officer's words (about the car being described).
    public static HashSet<string> AreasInStory(string? text)
    {
        var areas = new HashSet<string>();
        if (string.IsNullOrWhiteSpace(text)) return areas;
        var t = text.ToLowerInvariant();
        if (Regex.IsMatch(t, @"from behind|rear-?ended|rear ended|rear bumper|\btrunk\b|tail ?(lamp|light|gate)|liftgate|back bumper|back of (my|the|our) (car|vehicle)"))
            areas.Add("Rear");
        if (Regex.IsMatch(t, @"front bumper|front end|\bgrille\b|head-?on|headlight|headlamp|vehicle ahead|car ahead|car in front|front of (my|the|our) (car|vehicle)"))
            areas.Add("Front");
        if (Regex.IsMatch(t, @"driver'?s?[- ]side|left side|left (front |rear )?(door|fender|quarter|mirror)"))
            areas.Add("Left side");
        if (Regex.IsMatch(t, @"passenger'?s?[- ]side|right side|right (front |rear )?(door|fender|quarter|mirror)"))
            areas.Add("Right side");
        if (Regex.IsMatch(t, @"\bhail\b|\broof\b"))
            areas.Add("Hood and roof");
        return areas;
    }

    // The estimate's printed point of impact, or else the ends of the car its repair lines are for.
    public static (HashSet<string> Areas, List<string> Parts) AreasInEstimate(RepairEstimateExtraction e)
    {
        var parts = e.Lines.Select(l => l.Description).ToList();
        var areas = new HashSet<string>();
        if (!string.IsNullOrWhiteSpace(e.PointOfImpact))
        {
            var t = e.PointOfImpact.ToLowerInvariant();
            if (Regex.IsMatch(t, @"\bfront\b")) areas.Add("Front");
            if (Regex.IsMatch(t, @"\brear\b|\bback\b")) areas.Add("Rear");
            if (Regex.IsMatch(t, @"\bleft\b|driver")) areas.Add("Left side");
            if (Regex.IsMatch(t, @"\bright\b|passenger")) areas.Add("Right side");
            if (areas.Count == 0 && IntakeDraftBuilder.MapDamagedArea(e.PointOfImpact) is { } mapped && mapped != "Other") areas.Add(mapped);
            if (areas.Count > 0) return (areas, parts);
        }

        var front = parts.Count(d => Regex.IsMatch(d, @"\bfront\b|grille|\bhood\b|headlamp|headlight|radiator", RegexOptions.IgnoreCase));
        var rear = parts.Count(d => Regex.IsMatch(d, @"\brear\b|trunk|tail ?(lamp|light|gate)|liftgate|decklid", RegexOptions.IgnoreCase));
        var tagged = front + rear;
        if (tagged >= 2)
        {
            if (front * 3 >= tagged) areas.Add("Front");
            if (rear * 3 >= tagged) areas.Add("Rear");
        }
        return (areas, parts);
    }

    private static string? Describe(HashSet<string> areas) => areas.Count == 0 ? null
        : string.Join(" and ", IntakeDraftBuilder.DamagedAreas.Where(areas.Contains));

    // When -------------------------------------------------------------------------------------

    private static EvidenceTopic When(EvidenceInputs input, List<EvidenceFinding> findings)
    {
        var claim = input.Claim;
        var incident = claim.IncidentDate;

        var policeCell = EvidenceCell.None;
        var estimateCell = EvidenceCell.None;
        var differentDates = new List<(string Name, DateOnly Date, int DocumentId)>();
        if (input.Police is { } p && Date(p.Value.Date) is { } policeDate)
        {
            var time = p.Value.Time is { Length: 5 } ? $", {Time(p.Value.Time)}" : "";
            policeCell = new EvidenceCell(Day(policeDate) + time, policeDate == incident ? EvidenceMark.Fits : EvidenceMark.DoesNotFit);
            if (policeDate != incident) differentDates.Add(("the police report", policeDate, p.DocumentId));
        }

        if (input.Estimate is { } e)
        {
            var loss = Date(e.Value.DateOfLoss);
            var written = Date(e.Value.EstimateDate);
            var early = written is not null && written < incident;
            var text = string.Join(" · ", new[] { loss is null ? null : $"Loss {Day(loss.Value)}", written is null ? null : $"written {Day(written.Value)}" }.Where(x => x is not null));
            if (text.Length > 0)
            {
                estimateCell = new EvidenceCell(Cap(text), (loss is not null && loss != incident) || early ? EvidenceMark.DoesNotFit : EvidenceMark.Fits);
            }
            if (loss is not null && loss != incident) differentDates.Add(("the estimate", loss.Value, e.DocumentId));
            if (early)
            {
                var days = incident.DayNumber - written!.Value.DayNumber;
                findings.Add(new EvidenceFinding("estimate-date", TopicWhen,
                    $"The estimate is dated {Days(days)} before the incident",
                    $"The shop wrote the estimate on {Day(written.Value)}; the customer says the incident happened on {Day(incident)}. A repair estimate can't normally exist before the damage did.",
                    new List<string> { "Customer's story", "Estimate" }, new List<int> { e.DocumentId }));
            }
        }

        if (differentDates.Count > 0)
        {
            var oneDay = differentDates.All(d => Math.Abs(d.Date.DayNumber - incident.DayNumber) == 1);
            findings.Add(new EvidenceFinding("dates", TopicWhen,
                differentDates.Count == 1
                    ? $"{Cap(differentDates[0].Name)} gives a different date: {Day(differentDates[0].Date)}"
                    : "The documents give a different date from the claim",
                $"The claim says {Day(incident)}. {Sentence(differentDates.Select(d => $"{d.Name} says {Day(d.Date)}"))}.",
                new[] { "Customer's story" }.Concat(differentDates.Select(d => Cap(d.Name))).ToList(),
                differentDates.Select(d => d.DocumentId).ToList()) { Minor = oneDay });
        }

        // Photos: each one's camera date, checked on its own.
        var photoTexts = new List<string>();
        var photoOdd = false;
        foreach (var photo in input.Photos)
        {
            if (!DateTime.TryParseExact(photo.Value.TakenAt ?? "", "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var taken)) continue;
            var day = DateOnly.FromDateTime(taken);
            photoTexts.Add($"{Day(day)}, {Time(taken.ToString("HH:mm", Us))}");
            if (day < incident || day > incident.AddDays(PhotoLateDays)) photoOdd = true;
        }

        var story = new EvidenceCell($"{Day(incident)}, {Time(claim.IncidentTime.ToString("HH:mm", Us))}", EvidenceMark.Fits);
        var photosCell = photoTexts.Count == 0 ? EvidenceCell.None
            : new EvidenceCell(string.Join(" · ", photoTexts), photoOdd ? EvidenceMark.DoesNotFit : EvidenceMark.Fits);
        return new EvidenceTopic(TopicWhen, new List<EvidenceCell> { story, policeCell, estimateCell, photosCell });
    }

    // Where ------------------------------------------------------------------------------------

    private static EvidenceTopic Where(EvidenceInputs input, List<EvidenceFinding> findings)
    {
        var claim = input.Claim;
        var location = claim.IncidentLocation;
        bool Same(string? city, string? zip) =>
            (zip is not null && location.Contains(zip, StringComparison.Ordinal))
            || (city is not null && location.Contains(city, StringComparison.OrdinalIgnoreCase));

        var policeCell = EvidenceCell.None;
        if (input.Police is { } p && (p.Value.City is not null || p.Value.Zip is not null))
        {
            var place = Place(p.Value.City, p.Value.State, p.Value.Zip);
            var same = Same(p.Value.City, p.Value.Zip);
            policeCell = new EvidenceCell(place, same ? EvidenceMark.Fits : EvidenceMark.DoesNotFit);
            if (!same)
            {
                findings.Add(new EvidenceFinding("police-place", TopicWhere,
                    $"The police report places the incident in {place}",
                    $"The claim says it happened at {location}. The police report says {p.Value.LocationText ?? place}.",
                    new List<string> { "Customer's story", "Police report" }, new List<int> { p.DocumentId }));
            }
        }

        var photoTexts = new List<string>();
        var photoOdd = false;
        foreach (var photo in input.Photos)
        {
            var ph = photo.Value;
            var issues = new List<string>();
            var minorOnly = true;
            if (DateTime.TryParseExact(ph.TakenAt ?? "", "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var taken))
            {
                var day = DateOnly.FromDateTime(taken);
                var hoursBefore = (claim.IncidentDate.ToDateTime(claim.IncidentTime) - taken).TotalHours;
                if (hoursBefore > 12)
                {
                    issues.Add($"taken {Days(Math.Max(1, claim.IncidentDate.DayNumber - day.DayNumber))} before the incident ({Day(day)})");
                    minorOnly = false;
                }
                else if (hoursBefore > 0.5)
                {
                    // A rough guess of the time, or the phone's clock: likely nothing.
                    issues.Add($"taken {(hoursBefore < 1 ? $"{hoursBefore * 60:0} minutes" : $"{hoursBefore:0.#} hours")} before the reported time");
                }
                else if (day > claim.IncidentDate.AddDays(PhotoLateDays))
                {
                    issues.Add($"taken {Days(day.DayNumber - claim.IncidentDate.DayNumber)} after the incident ({Day(day)})");
                    minorOnly = false;
                }
            }
            if (ph.PlaceCity is not null || ph.PlaceZip is not null)
            {
                var place = Place(ph.PlaceCity, ph.PlaceState, ph.PlaceZip);
                var same = Same(ph.PlaceCity, ph.PlaceZip);
                photoTexts.Add(place);
                if (!same)
                {
                    photoOdd = true;
                    minorOnly = false;
                    issues.Add($"taken in {place}");
                }
            }

            if (issues.Count > 0)
            {
                findings.Add(new EvidenceFinding($"photo:{photo.DocumentId}", issues.Any(i => i.StartsWith("taken in", StringComparison.Ordinal)) && issues.Count == 1 ? TopicWhere : TopicWhen,
                    $"{photo.FileName} was {Join(issues)}",
                    $"The camera data of {photo.FileName} doesn't fit the claim ({Day(claim.IncidentDate)}, {location}). The photo may show older damage, or damage from somewhere else.",
                    new List<string> { "Customer's story", $"{photo.FileName} (camera data)" }, new List<int> { photo.DocumentId }) { Minor = minorOnly });
            }
        }

        var photosCell = photoTexts.Count == 0 ? EvidenceCell.None
            : new EvidenceCell(string.Join(" · ", photoTexts.Distinct()), photoOdd ? EvidenceMark.DoesNotFit : EvidenceMark.Fits);
        return new EvidenceTopic(TopicWhere, new List<EvidenceCell> { new(location, EvidenceMark.Fits), policeCell, EvidenceCell.None, photosCell });
    }

    // Vehicle ----------------------------------------------------------------------------------

    private static EvidenceTopic Vehicle(EvidenceInputs input, List<EvidenceFinding> findings)
    {
        var vehicle = input.Claim.Auto!.Vehicle;
        var odd = new List<(string Name, string Value, int DocumentId)>();

        EvidenceCell DocumentCell(string name, string? vin, string? plate, int documentId)
        {
            if (vin is not null)
            {
                var same = Normalize(vin) == Normalize(vehicle.VIN);
                if (!same) odd.Add((name, $"VIN {vin}", documentId));
                return new EvidenceCell(same ? "Same VIN" : $"VIN {vin}", same ? EvidenceMark.Fits : EvidenceMark.DoesNotFit);
            }
            if (plate is not null)
            {
                var same = Normalize(plate) == Normalize(vehicle.LicensePlate);
                if (!same) odd.Add((name, $"plate {plate}", documentId));
                return new EvidenceCell(same ? "Same plate" : $"Plate {plate}", same ? EvidenceMark.Fits : EvidenceMark.DoesNotFit);
            }
            return EvidenceCell.None;
        }

        var police = input.Police is { } p ? DocumentCell("the police report", p.Value.Vin, p.Value.Plate, p.DocumentId) : EvidenceCell.None;
        var estimate = input.Estimate is { } e ? DocumentCell("the estimate", e.Value.Vin, e.Value.Plate, e.DocumentId) : EvidenceCell.None;
        // A plate the AI read from a photo counts only when it matches: misreadings never flag a claim.
        var photoPlate = input.Photos.Select(ph => ph.Value.Plate).FirstOrDefault(pl => pl is not null && Normalize(pl) == Normalize(vehicle.LicensePlate));
        var photos = photoPlate is null ? EvidenceCell.None : new EvidenceCell($"Plate {photoPlate}", EvidenceMark.Fits);

        if (odd.Count > 0)
        {
            // One character off (e.g. "1" printed as "I") while everything else matches: a typo.
            var typo = odd.All(o => o.Value.StartsWith("VIN ", StringComparison.Ordinal) && OneOff(Normalize(o.Value[4..]), Normalize(vehicle.VIN)));
            findings.Add(new EvidenceFinding("vehicle", TopicVehicle,
                $"{Cap(Join(odd.Select(o => o.Name)))} {(odd.Count == 1 ? "is" : "are")} for a different car",
                $"The claim is for the {vehicle.Year} {vehicle.Make} {vehicle.Model} (VIN {vehicle.VIN}, plate {vehicle.LicensePlate}). {Sentence(odd.Select(o => $"{o.Name} shows {o.Value}"))}.",
                new[] { "Customer's story" }.Concat(odd.Select(o => Cap(o.Name))).ToList(),
                odd.Select(o => o.DocumentId).ToList()) { Minor = typo });
        }

        return new EvidenceTopic(TopicVehicle, new List<EvidenceCell>
        {
            new($"{vehicle.Make} {vehicle.Model} · {vehicle.LicensePlate}", EvidenceMark.Fits), police, estimate, photos,
        });
    }

    // Helpers ----------------------------------------------------------------------------------

    private static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text ?? "", "yyyy-MM-dd", Us, DateTimeStyles.None, out var d) ? d : null;

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", Us);
    private static string Time(string hhmm) =>
        TimeOnly.TryParseExact(hhmm, "HH:mm", Us, DateTimeStyles.None, out var t) ? t.ToString("h:mm tt", Us).ToLowerInvariant() : hhmm;
    private static string Days(int days) => days == 1 ? "1 day" : $"{days} days";
    private static string Place(string? city, string? state, string? zip) =>
        string.Join(", ", new[] { city, string.Join(" ", new[] { state, zip }.Where(v => v is not null)) }.Where(v => !string.IsNullOrWhiteSpace(v)));
    private static bool OneOff(string a, string b) => a.Length == b.Length && a.Where((c, i) => c != b[i]).Count() == 1;

    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();
    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    private static string Lower(string? text) => (text ?? "").ToLowerInvariant();
    private static string Sentence(IEnumerable<string> parts) => Cap(string.Join("; ", parts));

    private static string Join(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count <= 1 ? string.Concat(list) : $"{string.Join(", ", list.Take(list.Count - 1))} and {list[^1]}";
    }
}

// What the check works from: the claim (Vehicle loaded) and the latest reading of each document.
public record EvidenceInputs(
    Claim Claim,
    EvidenceDocument<RepairEstimateExtraction>? Estimate,
    EvidenceDocument<PoliceReportExtraction>? Police,
    List<EvidenceDocument<PhotoExtraction>> Photos,
    string? AwaitedDocument = null)   // e.g. "the repair estimate (due 22 Oct)"
{
    public WeatherRecord? Weather { get; init; }
    public List<PolicyCoverage> Coverages { get; init; } = new();
}

// The weather where and when it happened, and the place it was looked up for.
public record WeatherRecord(WeatherDay Day, string Place);

public record EvidenceDocument<T>(int DocumentId, string FileName, T Value);

public enum EvidenceStatus
{
    Consistent,     // the documents agree with the story
    ToLookAt,       // at least one finding nobody has resolved yet
    AllExplained,   // every finding is resolved
    NotEnough,      // no estimate or police report to compare with yet
}

public enum EvidenceMark
{
    Fits,
    DoesNotFit,
    NotStated,
}

public record EvidenceCell(string? Value, EvidenceMark Mark)
{
    public static readonly EvidenceCell None = new(null, EvidenceMark.NotStated);
}

// One row of the "what each source says" grid: the customer's story, police report, estimate,
// photos and weather records.
public record EvidenceTopic(string Name, List<EvidenceCell> Cells);

public record EvidenceFinding(string Key, string Topic, string Title, string Reason, List<string> Sources, List<int> DocumentIds)
{
    public bool Minor { get; init; }                 // likely a typo: not counted, nothing to do
    public string? MoneyAtStake { get; init; }       // the versions pay differently
    public EvidenceResolutionDto? Resolution { get; init; }
    public EvidenceRequestDto? Request { get; init; }
    public EvidenceOutcome? SuggestedOutcome { get; init; }
    public bool Current { get; init; } = true;       // false: no longer found, shown as closed
}

public record EvidenceResolutionDto(EvidenceOutcome Outcome, string? Note, string? ByName, DateTime At, bool Automatic);

// An information request about the finding, and what the customer sent for it.
public record EvidenceRequestDto(DateTime SentAt, DateTime? AnsweredAt, List<string> Files);

// One source's view of what happened, for the incident type correction.
public record EvidenceSupport(string Source, IncidentType? Supports, IncidentType? Against, bool Independent, string Text);

public record EvidenceCheckResult(EvidenceStatus Status, string? Note, List<EvidenceTopic> Topics, List<EvidenceFinding> Findings)
{
    // Estimates, police reports and photos nothing has read yet (e.g. uploaded before reading
    // existed): the check can't use them until their ClaimSphere review runs.
    public List<int> UnreadDocumentIds { get; init; } = new();
    public List<EvidenceSupport> Support { get; init; } = new();
    public string? WeatherPlace { get; init; }
}
