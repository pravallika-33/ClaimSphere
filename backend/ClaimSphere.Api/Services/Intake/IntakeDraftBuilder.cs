using System.Globalization;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;

namespace ClaimSphere.Api.Services.Intake;

// Everything the builder works from. Policies are the customer's own, with their vehicles and
// coverages loaded. Readings are the latest completed AI readings of the draft's documents.
public record IntakeSources(
    string CustomerFirstName,
    IReadOnlyList<Policy> Policies,
    RepairEstimateExtraction? Estimate,
    PoliceReportExtraction? PoliceReport,
    IReadOnlyDictionary<string, string> Answers,
    DateOnly Today,
    IReadOnlyList<PhotoExtraction>? Photos = null);

public record IntakeBuildResult(List<IntakeField> Fields, List<string> Coverage, List<string> Blockers)
{
    public IntakeField? Field(string id) => Fields.FirstOrDefault(f => f.Id == id);
    public int QuestionsLeft => Fields.Count(f => f.IsOpen);
}

// Smart intake: turns what was read from the customer's documents, plus their answers, into the
// claim details with a source and status for each. Plain C# rules only: the AI read the documents,
// but which value wins, what is verified and what is asked is decided here (no AI).
public static class IntakeDraftBuilder
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static readonly string[] IncidentTypeLabels =
    {
        "Collision with Vehicle or Object", "Theft", "Weather or Natural Event", "Vandalism",
        "Damage to Another's Property", "Another Person Injured", "Other / Not Sure",
    };

    // The causes the wizard offers (the other two are reported as incident facts).
    private static readonly IncidentType[] CauseTypes =
    {
        IncidentType.CollisionWithVehicleOrObject, IncidentType.Theft, IncidentType.WeatherOrNaturalEvent,
        IncidentType.Vandalism, IncidentType.OtherOrNotSure,
    };

    public static readonly string[] DamagedAreas = { "Front", "Rear", "Left side", "Right side", "Hood and roof", "Glass", "Other" };

    private const string GroupVehicle = "Vehicle and policy";
    private const string GroupIncident = "Incident";
    private const string GroupLocation = "Location";
    private const string GroupInvolved = "Who and what was involved";
    private const string GroupDocuments = "Documents";

    private sealed record Candidate(string Value, string Display, string Source);

    public static IntakeBuildResult Build(IntakeSources s)
    {
        var fields = new List<IntakeField>();
        var blockers = new List<string>();
        var E = s.Estimate;
        var P = s.PoliceReport;
        var photos = s.Photos ?? Array.Empty<PhotoExtraction>();
        string? Answer(string id) => s.Answers.TryGetValue(id, out var a) && !string.IsNullOrWhiteSpace(a) ? a.Trim() : null;

        // Vehicle and policy ---------------------------------------------------------------
        var insured = s.Policies.Where(p => PolicyStatusRules.CanReport(p, BusinessClock.Today))
            .SelectMany(p => p.PolicyVehicles.Select(pv => (Vehicle: pv.Vehicle, Policy: p)))
            .Where(x => x.Vehicle is not null)
            .GroupBy(x => x.Vehicle.Id).Select(g => g.First())
            .ToList();
        var vehicleOptions = insured.Select(x => new IntakeOption(x.Vehicle.Id.ToString(Us), VehicleDisplay(x.Vehicle))).ToList();

        var vehicleCandidates = new List<Candidate>();
        var unknownIds = new List<string>();
        void MatchIdentifier(string? identifier, string what, string source)
        {
            if (identifier is null) return;
            var match = insured.FirstOrDefault(x => Normalize(x.Vehicle.VIN) == Normalize(identifier) || Normalize(x.Vehicle.LicensePlate) == Normalize(identifier));
            if (match.Vehicle is null) unknownIds.Add($"{source} shows {what} {identifier}");
            else vehicleCandidates.Add(new Candidate(match.Vehicle.Id.ToString(Us), VehicleDisplay(match.Vehicle), $"{what} on {source.ToLowerInvariant()}"));
        }
        MatchIdentifier(E?.Vin, "VIN", "Estimate");
        MatchIdentifier(E?.Vin is null ? E?.Plate : null, "plate", "Estimate");
        MatchIdentifier(P?.Vin, "VIN", "Police report");
        MatchIdentifier(P?.Vin is null ? P?.Plate : null, "plate", "Police report");
        // A plate read from a photo only counts when it matches one of the customer's cars: an
        // AI misreading must not flag the claim (a photo of another car is a step-2 check).
        foreach (var plate in photos.Select(p => p.Plate).Where(p => p is not null).Distinct())
        {
            var match = insured.FirstOrDefault(x => Normalize(x.Vehicle.LicensePlate) == Normalize(plate!));
            if (match.Vehicle is not null)
            {
                vehicleCandidates.Add(new Candidate(match.Vehicle.Id.ToString(Us), VehicleDisplay(match.Vehicle), "plate in your photo"));
            }
        }

        var vehicleField = Resolve(Answer(IntakeFieldIds.Vehicle), GroupVehicle, IntakeFieldIds.Vehicle, "Vehicle", IntakeInputs.Choice,
            vehicleCandidates, vehicleOptions,
            missingHelp: insured.Count == 0 ? "No insured vehicle was found on your active policies." : "Which car was it?",
            conflictHelp: "Your documents name different cars. Which one was it?",
            validate: v => vehicleOptions.FirstOrDefault(o => o.Value == v)?.Label);
        if (unknownIds.Count > 0 && vehicleField.Status == IntakeFieldStatus.Verified)
        {
            vehicleField = vehicleField with
            {
                Status = IntakeFieldStatus.PleaseCheck, Options = vehicleOptions,
                Help = $"{string.Join("; ", unknownIds)}, which isn't one of your insured cars. Which car was it?",
            };
        }
        else if (unknownIds.Count > 0 && vehicleField.Status == IntakeFieldStatus.Missing)
        {
            vehicleField = vehicleField with
            {
                Status = IntakeFieldStatus.PleaseCheck,
                Help = $"{string.Join("; ", unknownIds)}, which isn't one of your insured cars. Which car was it?",
            };
        }
        else if (vehicleField.Status == IntakeFieldStatus.Missing && insured.Count == 1)
        {
            vehicleField = vehicleField with
            {
                Value = vehicleOptions[0].Value, Display = vehicleOptions[0].Label, Source = "Your only insured car",
                Status = IntakeFieldStatus.Verified,
            };
        }
        fields.Add(vehicleField);

        Policy? policy = null;
        if (vehicleField.Value is not null && !vehicleField.IsOpen)
        {
            policy = insured.First(x => x.Vehicle.Id.ToString(Us) == vehicleField.Value).Policy;
            fields.Add(new IntakeField(IntakeFieldIds.Policy, GroupVehicle, "Policy", policy.Id.ToString(Us),
                $"{policy.PolicyNumber} · active {policy.EffectiveDate.ToString("d MMM yyyy", Us)} – {policy.ExpirationDate.ToString("d MMM yyyy", Us)}",
                "Your account", IntakeFieldStatus.Verified, IntakeInputs.None));
        }

        // Incident -------------------------------------------------------------------------
        var typeCandidates = new List<Candidate>();
        AddCandidate(typeCandidates, MapIncidentType(P?.CrashType), "Police report", t => IncidentTypeLabels[(int)Enum.Parse<IncidentType>(t)]);
        AddCandidate(typeCandidates, MapIncidentType(E?.TypeOfLoss), "Estimate", t => IncidentTypeLabels[(int)Enum.Parse<IncidentType>(t)]);
        var typeOptions = CauseTypes.Select(t => new IntakeOption(t.ToString(), IncidentTypeLabels[(int)t])).ToList();
        var typeField = Resolve(Answer(IntakeFieldIds.IncidentType), GroupIncident, IntakeFieldIds.IncidentType, "Type of incident", IntakeInputs.Choice,
            typeCandidates, typeOptions, "What happened?", "Your documents describe different kinds of incident. Which is right?",
            v => typeOptions.FirstOrDefault(o => o.Value == v)?.Label);
        fields.Add(typeField);
        var incidentType = typeField.IsOpen || typeField.Value is null ? (IncidentType?)null : Enum.Parse<IncidentType>(typeField.Value);

        var dateCandidates = new List<Candidate>();
        AddCandidate(dateCandidates, P?.Date, "Police report", DateDisplay);
        AddCandidate(dateCandidates, E?.DateOfLoss, "Estimate", DateDisplay);
        var dateField = Resolve(Answer(IntakeFieldIds.IncidentDate), GroupIncident, IntakeFieldIds.IncidentDate, "Date", IntakeInputs.Date,
            dateCandidates, null, "When did it happen?", "Your documents give different dates. Which is right?",
            v => ParseDate(v) is null ? null : DateDisplay(v));
        fields.Add(CheckDate(dateField, policy, s.Today));

        fields.Add(Resolve(Answer(IntakeFieldIds.IncidentTime), GroupIncident, IntakeFieldIds.IncidentTime, "Time", IntakeInputs.Time,
            Single(P?.Time, "Police report", TimeDisplay), null, "About what time? An approximate time is fine.", null,
            v => TimeOnly.TryParseExact(v, "HH:mm", Us, DateTimeStyles.None, out _) ? TimeDisplay(v) : null));

        var areaCandidates = new List<Candidate>();
        AddCandidate(areaCandidates, MapDamagedArea(E?.PointOfImpact), "Estimate", a => a);
        AddCandidate(areaCandidates, photos.Where(p => p.DamagedArea is not null).GroupBy(p => p.DamagedArea)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(), "Photo", a => a);
        var areaOptions = DamagedAreas.Select(a => new IntakeOption(a, a)).ToList();
        fields.Add(Resolve(Answer(IntakeFieldIds.DamagedArea), GroupIncident, IntakeFieldIds.DamagedArea, "Damaged area", IntakeInputs.Choice,
            areaCandidates, areaOptions, "Which part of the car is damaged?", null, v => areaOptions.FirstOrDefault(o => o.Value == v)?.Label));

        // Location -------------------------------------------------------------------------
        fields.Add(Resolve(Answer(IntakeFieldIds.Street), GroupLocation, IntakeFieldIds.Street, "Street or place", IntakeInputs.Text,
            Single(P?.Street, "Police report", v => v), null, "Where did it happen? A street, intersection or road.", null,
            v => v.Length is >= 3 and <= 200 ? v : null));
        fields.Add(Resolve(Answer(IntakeFieldIds.City), GroupLocation, IntakeFieldIds.City, "City", IntakeInputs.Text,
            Single(P?.City, "Police report", v => v), null, "Which town or city?", null, v => v.Length is >= 2 and <= 100 ? v : null));
        fields.Add(Resolve(Answer(IntakeFieldIds.State), GroupLocation, IntakeFieldIds.State, "State", IntakeInputs.State,
            Single(P?.State, "Police report", v => v), null, "Which state? Two letters, e.g. NJ.", null,
            v => Regex.IsMatch(v.ToUpperInvariant(), "^[A-Z]{2}$") ? v.ToUpperInvariant() : null));
        fields.Add(Resolve(Answer(IntakeFieldIds.Zip), GroupLocation, IntakeFieldIds.Zip, "ZIP code", IntakeInputs.Zip,
            Single(P?.Zip, "Police report", v => v), null,
            P is not null && P.Zip is null ? "The police report doesn't give a ZIP code. What is the nearest one?" : "What is the ZIP code? Five digits.", null,
            v => Regex.IsMatch(v, @"^\d{5}$") ? v : null));

        // Who and what was involved -----------------------------------------------------------
        var isWeather = incidentType == IncidentType.WeatherOrNaturalEvent;
        var isTheft = incidentType == IncidentType.Theft;
        fields.Add(Fact(Answer(IntakeFieldIds.OwnVehicleDamaged), IntakeFieldIds.OwnVehicleDamaged, "Your car damaged or stolen",
            E is not null ? (true, "Estimate") : photos.Any(p => p.ShowsVehicleDamage == true) ? (true, "Photo") : isTheft ? (true, "Type of incident") : null,
            "Was your car damaged (or stolen)?"));
        fields.Add(Fact(Answer(IntakeFieldIds.OtherPropertyDamaged), IntakeFieldIds.OtherPropertyDamaged, "Another vehicle or property damaged",
            P?.OtherPropertyDamaged is bool property ? (property, "Police report") : isWeather ? (false, "Weather damage") : null,
            "Was another vehicle or someone else's property damaged?"));
        var injured = Fact(Answer(IntakeFieldIds.OtherPersonInjured), IntakeFieldIds.OtherPersonInjured, "Someone else injured",
            P?.Injuries == false ? (false, "Police report") : null, "Was anyone other than you injured?");
        if (P?.Injuries == true && injured.Status == IntakeFieldStatus.Missing)
        {
            injured = injured with
            {
                Status = IntakeFieldStatus.PleaseCheck,
                Help = $"The police report mentions injuries{(P.InjuryDetails is null ? "" : $": {P.InjuryDetails}")}. Was anyone other than you injured?",
            };
        }
        fields.Add(injured);
        fields.Add(Fact(Answer(IntakeFieldIds.NeededTowingOrRental), IntakeFieldIds.NeededTowingOrRental, "Towing or rental needed",
            P?.Towed is bool towed ? (towed, "Police report") : null,
            "Did the car need towing, or a rental while it is repaired?"));
        if (P?.OtherParty is not null)
        {
            fields.Add(new IntakeField(IntakeFieldIds.OtherParty, GroupInvolved, "Other party", P.OtherParty,
                P.OtherInsurer is null ? P.OtherParty : $"{P.OtherParty} Insured by {P.OtherInsurer}.", "Police report",
                IntakeFieldStatus.Verified, IntakeInputs.None));
        }

        // Documents ----------------------------------------------------------------------------
        fields.Add(DocumentField(IntakeFieldIds.Photos, "Damage photos",
            photos.Count == 0 ? null : $"{photos.Count} photo{(photos.Count == 1 ? "" : "s")}", Answer(IntakeFieldIds.Photos),
            new[] { new IntakeOption(IntakeDocumentAnswers.Pending, "I can't take them now"), new IntakeOption(IntakeDocumentAnswers.NotAvailable, "Not possible (car stolen)") },
            "You didn't add damage photos. Can you add them later?", photos.Count.ToString(Us)));
        fields.Add(DocumentField(IntakeFieldIds.PoliceReport, "Police report", P is null ? null : P.ReportNumber ?? "Uploaded",
            Answer(IntakeFieldIds.PoliceReport),
            new[] { new IntakeOption(IntakeDocumentAnswers.Pending, "I don't have it yet"), new IntakeOption(IntakeDocumentAnswers.NotAvailable, "No report was made") },
            "You didn't add a police report. Was one made?"));
        var estimateTotal = E?.Total ?? (E is { Lines.Count: > 0 } ? E.Lines.Sum(l => l.Amount) : null);
        fields.Add(DocumentField(IntakeFieldIds.Estimate, "Repair estimate",
            E is null ? null : $"{(estimateTotal is null ? "Total not shown" : estimateTotal.Value.ToString("C", Us))}{(E.ShopName is null ? "" : $" · {E.ShopName}")}",
            Answer(IntakeFieldIds.Estimate),
            new[] { new IntakeOption(IntakeDocumentAnswers.Pending, "I don't have it yet"), new IntakeOption(IntakeDocumentAnswers.NotAvailable, "Not needed (car stolen)") },
            "You didn't add a repair estimate. Will you have one later?", estimateTotal?.ToString(Us)));

        // No estimate yet, or one without a readable total: ask for a rough range (severity only).
        if ((E is null && Answer(IntakeFieldIds.Estimate) is not null) || (E is not null && estimateTotal is null))
        {
            var rangeOptions = new List<IntakeOption>
            {
                new(IntakeCostRanges.Under3000, "Under $3,000"), new(IntakeCostRanges.From3000To10000, "$3,000 – $10,000"),
                new(IntakeCostRanges.Over10000, "Over $10,000"), new(IntakeCostRanges.NotSure, "No idea"),
            };
            fields.Add(Resolve(Answer(IntakeFieldIds.CostRange), GroupDocuments, IntakeFieldIds.CostRange, "Rough repair cost", IntakeInputs.Choice,
                new List<Candidate>(), rangeOptions, "Roughly how much do you think the repair will cost? Your estimate will replace this.", null,
                v => rangeOptions.FirstOrDefault(o => o.Value == v)?.Label));
        }

        // Description: a plain template, or the customer's own text --------------------------------
        var ownDescription = Answer(IntakeFieldIds.Description);
        fields.Add(ownDescription is not null
            ? new IntakeField(IntakeFieldIds.Description, GroupIncident, "Description", ownDescription, ownDescription, "Changed by you",
                IntakeFieldStatus.FromCustomer, IntakeInputs.LongText, OriginalValue: Describe(s, fields))
            : new IntakeField(IntakeFieldIds.Description, GroupIncident, "Description", Describe(s, fields), Describe(s, fields),
                "Written from your documents and answers", IntakeFieldStatus.Verified, IntakeInputs.LongText));

        // Coverage and blockers -------------------------------------------------------------------
        var facts = FactsFrom(fields);
        var coverage = new List<string>();
        if (policy is not null && incidentType is not null && facts is not null)
        {
            coverage = CoverageComponents.Derive(incidentType.Value, facts, policy.Coverages)
                .Select(c => c.CoverageType is null ? "Your adjuster decides which coverage applies"
                    : !c.IsIncluded ? $"{CoverageComponents.Label(c.CoverageType.Value)} · not on your policy"
                    : $"{CoverageComponents.Label(c.CoverageType.Value)}{DeductibleText(policy, c.CoverageType.Value)}")
                .Distinct().ToList();
            if (!facts.Any)
            {
                blockers.Add("Tell us at least one thing that happened: your car was damaged, someone else's property was damaged, someone was injured, or you needed towing.");
            }
        }
        AddPhotoSuggestions(fields, photos);

        return new IntakeBuildResult(fields, coverage, blockers);
    }

    // The camera's date, time and place are offered on the questions they could answer, never filled in.
    private static void AddPhotoSuggestions(List<IntakeField> fields, IReadOnlyList<PhotoExtraction> photos)
    {
        var taken = photos.Select(p => p.TakenAt).Where(t => t is not null)
            .Select(t => DateTime.TryParseExact(t, "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var d) ? d : (DateTime?)null)
            .Where(d => d is not null).Min();
        var place = photos.FirstOrDefault(p => p.PlaceStreet is not null || p.PlaceCity is not null);

        void Suggest(string id, string? value, string? display, string source)
        {
            var i = fields.FindIndex(f => f.Id == id);
            if (i < 0 || value is null || fields[i].Status != IntakeFieldStatus.Missing) return;
            fields[i] = fields[i] with { Suggestion = value, SuggestionDisplay = display ?? value, SuggestionSource = source };
        }

        if (taken is { } t)
        {
            Suggest(IntakeFieldIds.IncidentDate, t.ToString("yyyy-MM-dd", Us), t.ToString("d MMM yyyy", Us), "When your photos were taken");
            Suggest(IntakeFieldIds.IncidentTime, t.ToString("HH:mm", Us), t.ToString("h:mm tt", Us).ToLowerInvariant(), "When your photos were taken");
        }
        if (place is not null)
        {
            Suggest(IntakeFieldIds.Street, place.PlaceStreet, null, "Where your photos were taken");
            Suggest(IntakeFieldIds.City, place.PlaceCity, null, "Where your photos were taken");
            Suggest(IntakeFieldIds.State, place.PlaceState, null, "Where your photos were taken");
            Suggest(IntakeFieldIds.Zip, place.PlaceZip, null, "Where your photos were taken");
        }
    }

    // One field from its candidates and the customer's answer. An answer always wins (and is
    // validated); otherwise one value is Verified, disagreeing values are a Conflict, none Missing.
    private static IntakeField Resolve(string? answer, string group, string id, string label, string input,
        List<Candidate> candidates, List<IntakeOption>? options, string missingHelp, string? conflictHelp, Func<string, string?> validate)
    {
        var distinct = candidates.GroupBy(c => c.Value).ToList();
        var documentValue = distinct.Count == 1 ? distinct[0].Key : null;

        if (answer is not null)
        {
            var display = validate(answer);
            if (display is null)
            {
                return new IntakeField(id, group, label, answer, answer, "Your answer", IntakeFieldStatus.PleaseCheck, input,
                    options, $"That doesn't look right. {missingHelp}", documentValue);
            }

            var source = distinct.Count > 1 ? "You chose this; your adjuster sees both documents" : documentValue is not null && documentValue != answer ? "Changed by you" : "Your answer";
            return new IntakeField(id, group, label, answer, display, source, IntakeFieldStatus.FromCustomer, input, options, null,
                documentValue is not null && documentValue != answer ? documentValue : distinct.Count > 1 ? string.Join(" / ", distinct.Select(d => d.Key)) : null);
        }

        if (distinct.Count == 0)
        {
            return new IntakeField(id, group, label, null, null, null, IntakeFieldStatus.Missing, input, options, missingHelp);
        }

        if (distinct.Count > 1)
        {
            var conflictOptions = distinct.Select(d => new IntakeOption(d.Key, d.First().Display, string.Join(" and ", d.Select(c => c.Source)))).ToList();
            return new IntakeField(id, group, label, null, null, null, IntakeFieldStatus.Conflict, input, conflictOptions, conflictHelp);
        }

        var sources = distinct[0].Select(c => c.Source).Distinct().ToList();
        return new IntakeField(id, group, label, distinct[0].Key, distinct[0].First().Display,
            sources.Count > 1 ? $"{string.Join(" and ", sources)} agree" : sources[0], IntakeFieldStatus.Verified, input, options);
    }

    private static IntakeField Fact(string? answer, string id, string label, (bool Value, string Source)? fromDocuments, string help) =>
        Resolve(answer, GroupInvolved, id, label, IntakeInputs.YesNo,
            fromDocuments is null ? new List<Candidate>() : new List<Candidate> { new(fromDocuments.Value.Value ? "true" : "false", fromDocuments.Value.Value ? "Yes" : "No", fromDocuments.Value.Source) },
            null, help, null, v => v is "true" ? "Yes" : v is "false" ? "No" : null);

    private static IntakeField DocumentField(string id, string label, string? readDisplay, string? answer, IntakeOption[] options, string help,
        string? readValue = null)
    {
        if (readDisplay is not null)
        {
            return new IntakeField(id, GroupDocuments, label, readValue ?? readDisplay, readDisplay, "Uploaded", IntakeFieldStatus.Verified, IntakeInputs.None);
        }

        var chosen = options.FirstOrDefault(o => o.Value == answer);
        if (chosen is not null)
        {
            var display = chosen.Value == IntakeDocumentAnswers.Pending ? "Pending · add it when you get it" : chosen.Label;
            return new IntakeField(id, GroupDocuments, label, chosen.Value, display, "You", IntakeFieldStatus.FromCustomer, IntakeInputs.Choice, options.ToList());
        }

        return new IntakeField(id, GroupDocuments, label, null, null, null, IntakeFieldStatus.Missing, IntakeInputs.Choice, options.ToList(), help);
    }

    // The incident date must be a real date, not in the future, and inside the policy period.
    private static IntakeField CheckDate(IntakeField field, Policy? policy, DateOnly today)
    {
        if (field.IsOpen || field.Value is null)
        {
            return field;
        }

        var date = ParseDate(field.Value)!.Value;
        if (date > today)
        {
            return field with { Status = IntakeFieldStatus.PleaseCheck, Help = "This date is in the future. When did it happen?" };
        }

        if (policy is not null && (date < policy.EffectiveDate || date > policy.ExpirationDate))
        {
            return field with
            {
                Status = IntakeFieldStatus.PleaseCheck,
                Help = $"This date is outside your policy period ({policy.EffectiveDate.ToString("d MMM yyyy", Us)} – {policy.ExpirationDate.ToString("d MMM yyyy", Us)}). Please check it.",
            };
        }

        return field;
    }

    private static IncidentFacts? FactsFrom(List<IntakeField> fields)
    {
        bool? Get(string id) => fields.FirstOrDefault(f => f.Id == id) is { IsOpen: false, Value: { } v } ? v == "true" : null;
        var own = Get(IntakeFieldIds.OwnVehicleDamaged);
        var property = Get(IntakeFieldIds.OtherPropertyDamaged);
        var injured = Get(IntakeFieldIds.OtherPersonInjured);
        var towing = Get(IntakeFieldIds.NeededTowingOrRental);
        return own is null || property is null || injured is null || towing is null
            ? null
            : new IncidentFacts(own.Value, property.Value, injured.Value, towing.Value);
    }

    // Plain template from the resolved details, plus the officer's own words when there is a report.
    private static string Describe(IntakeSources s, List<IntakeField> fields)
    {
        string? D(string id) => fields.FirstOrDefault(f => f.Id == id) is { IsOpen: false } f ? f.Display : null;
        var car = D(IntakeFieldIds.Vehicle)?.Split(" · ")[0] ?? "car";
        var type = fields.FirstOrDefault(f => f.Id == IntakeFieldIds.IncidentType) is { IsOpen: false, Value: { } t } ? Enum.Parse<IncidentType>(t) : (IncidentType?)null;
        var area = D(IntakeFieldIds.DamagedArea)?.ToLowerInvariant();
        var where = area is null or "other" ? "" : area is "front" or "rear" ? $" at the {area}" : $" on the {area}";
        var what = type switch
        {
            IncidentType.CollisionWithVehicleOrObject => $"was damaged{where} in a collision",
            IncidentType.WeatherOrNaturalEvent => $"was damaged{where} by weather",
            IncidentType.Vandalism => $"was vandalised{where}",
            IncidentType.Theft => "was stolen",
            _ => $"was damaged{where}",
        };
        var place = string.Join(", ", new[] { D(IntakeFieldIds.Street), D(IntakeFieldIds.City) }.Where(x => x is not null));
        var parts = new List<string>
        {
            $"{s.CustomerFirstName}'s {car} {what}{(D(IntakeFieldIds.IncidentDate) is { } date ? $" on {date}" : "")}{(place.Length > 0 ? $" at {place}" : "")}.",
        };
        if (s.PoliceReport?.Narrative is { } narrative)
        {
            parts.Add($"The police report says: {Regex.Replace(narrative, @"\s+", " ").Trim()}");
        }
        if (s.Estimate is { } e)
        {
            var total = e.Total ?? (e.Lines.Count > 0 ? e.Lines.Sum(l => l.Amount) : null);
            parts.Add($"{e.ShopName ?? "The repair shop"} estimates {(total is null ? "the repair" : total.Value.ToString("C0", Us))}" +
                (e.Lines.Count > 0 ? $" for {e.Lines.Count} repair{(e.Lines.Count == 1 ? "" : "s")}." : "."));
        }
        else
        {
            parts.Add("A repair estimate will follow.");
        }
        return string.Join(" ", parts);
    }

    // Keyword mapping from the shop's or officer's wording to ClaimSphere's incident types.
    public static string? MapIncidentType(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.ToLowerInvariant();
        if (Regex.IsMatch(t, @"theft|stolen")) return IncidentType.Theft.ToString();
        if (Regex.IsMatch(t, @"vandal|keyed|graffiti")) return IncidentType.Vandalism.ToString();
        if (Regex.IsMatch(t, @"hail|storm|flood|weather|wind|tree|lightning|tornado|hurricane")) return IncidentType.WeatherOrNaturalEvent.ToString();
        if (Regex.IsMatch(t, @"collision|crash|rear-?end|sideswipe|angle|fixed object|backing|hit and run|hit-and-run|struck|head-?on|single vehicle|parked"))
            return IncidentType.CollisionWithVehicleOrObject.ToString();
        if (Regex.IsMatch(t, @"glass|windshield")) return null; // glass breakage alone doesn't say why
        return null;
    }

    public static string? MapDamagedArea(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.ToLowerInvariant();
        if (Regex.IsMatch(t, @"windshield|window|glass")) return "Glass";
        if (Regex.IsMatch(t, @"hood|roof")) return "Hood and roof";
        if (Regex.IsMatch(t, @"left|driver")) return "Left side";
        if (Regex.IsMatch(t, @"right|passenger")) return "Right side";
        if (Regex.IsMatch(t, @"rear|back|trunk|tail")) return "Rear";
        if (Regex.IsMatch(t, @"front|grille|bumper")) return "Front";
        return "Other";
    }

    private static void AddCandidate(List<Candidate> list, string? value, string source, Func<string, string> display)
    {
        if (value is not null) list.Add(new Candidate(value, display(value), source));
    }

    private static List<Candidate> Single(string? value, string source, Func<string, string> display) =>
        value is null ? new List<Candidate>() : new List<Candidate> { new(value, display(value), source) };

    private static DateOnly? ParseDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", Us, DateTimeStyles.None, out var d) ? d : null;

    private static string DateDisplay(string iso) => ParseDate(iso)?.ToString("d MMM yyyy", Us) ?? iso;

    private static string TimeDisplay(string hhmm) =>
        TimeOnly.TryParseExact(hhmm, "HH:mm", Us, DateTimeStyles.None, out var t) ? t.ToString("h:mm tt", Us).ToLowerInvariant() : hhmm;

    private static string VehicleDisplay(Vehicle v) => $"{v.DisplayName} · {v.LicensePlate}";

    private static string DeductibleText(Policy policy, CoverageType type) =>
        policy.Coverages.FirstOrDefault(c => c.CoverageType == type)?.Deductible is { } d ? $" · {d.ToString("C0", Us)} deductible" : "";

    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();
}
