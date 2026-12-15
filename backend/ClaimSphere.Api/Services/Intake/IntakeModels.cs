using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.Intake;

// Smart intake: one claim detail as the customer's form shows it. The backend decides every
// value, source and status, so any screen (wizard, live page, chat) can render the same list.
public enum IntakeFieldStatus
{
    Verified,      // read from the documents and checked against ClaimSphere's records
    FromCustomer,  // answered or changed by the customer
    Missing,       // not in any document: the customer is asked
    Conflict,      // documents disagree: the customer picks one
    PleaseCheck    // a value exists but failed a check (e.g. outside the policy period)
}

public static class IntakeInputs
{
    public const string None = "none";       // display only, never asked
    public const string Choice = "choice";
    public const string YesNo = "yesno";
    public const string Date = "date";       // yyyy-MM-dd
    public const string Time = "time";       // HH:mm
    public const string Text = "text";
    public const string State = "state";     // two letters
    public const string Zip = "zip";         // five digits
    public const string LongText = "longtext";
}

public record IntakeOption(string Value, string Label, string? Source = null);

public record IntakeField(
    string Id,
    string Group,
    string Label,
    string? Value,          // machine value (vehicle id, ISO date, "true"/"false", enum name)
    string? Display,        // what the customer reads
    string? Source,         // where it came from, e.g. "Police report and estimate agree"
    IntakeFieldStatus Status,
    string Input,
    List<IntakeOption>? Options = null,
    string? Help = null,
    string? OriginalValue = null,  // the documents' value when the customer changed it
    // Offered, never assumed: e.g. the date the photos were taken. The customer taps to use it.
    string? Suggestion = null,
    string? SuggestionDisplay = null,
    string? SuggestionSource = null)
{
    public bool IsOpen => Status is IntakeFieldStatus.Missing or IntakeFieldStatus.Conflict or IntakeFieldStatus.PleaseCheck;
}

public record IntakeDocument(int Id, ClaimDocumentType DocumentType, string FileName, DocumentAnalysisStatus? ReadStatus, string? ReadError);

public record IntakeDraftDto(
    int DraftId,
    List<IntakeField> Fields,
    List<IntakeDocument> Documents,
    List<string> Coverage,
    int QuestionsLeft,
    bool ReadyToSubmit,
    List<string> Blockers,
    List<EligibilityCheckItem>? Eligibility = null);

// The customer's answers, keyed by field id. A null value removes an answer.
public record SaveIntakeAnswersRequest(Dictionary<string, string?> Answers);

public static class IntakeFieldIds
{
    public const string Vehicle = "vehicle";
    public const string Policy = "policy";
    public const string IncidentType = "incidentType";
    public const string IncidentDate = "incidentDate";
    public const string IncidentTime = "incidentTime";
    public const string Street = "street";
    public const string City = "city";
    public const string State = "state";
    public const string Zip = "zip";
    public const string DamagedArea = "damagedArea";
    public const string OwnVehicleDamaged = "ownVehicleDamaged";
    public const string OtherPropertyDamaged = "otherPropertyDamaged";
    public const string OtherPersonInjured = "otherPersonInjured";
    public const string NeededTowingOrRental = "neededTowingOrRental";
    public const string OtherParty = "otherParty";
    public const string PoliceReport = "policeReport";
    public const string Estimate = "estimate";
    public const string Photos = "photos";
    public const string CostRange = "costRange";
    public const string Description = "description";

    // Only these can be answered; anything else a client sends is ignored.
    public static readonly HashSet<string> Answerable = new(StringComparer.Ordinal)
    {
        Vehicle, IncidentType, IncidentDate, IncidentTime, Street, City, State, Zip, DamagedArea,
        OwnVehicleDamaged, OtherPropertyDamaged, OtherPersonInjured, NeededTowingOrRental,
        PoliceReport, Estimate, Photos, CostRange, Description,
    };
}

// Answers for the document fields: the customer doesn't have it yet, or there is none.
public static class IntakeDocumentAnswers
{
    public const string Pending = "Pending";
    public const string NotAvailable = "NotAvailable";
}

// Rough cost when there is no estimate yet: used only for severity, never stored as an amount.
public static class IntakeCostRanges
{
    public const string Under3000 = "Under3000";
    public const string From3000To10000 = "From3000To10000";
    public const string Over10000 = "Over10000";
    public const string NotSure = "NotSure";
}
