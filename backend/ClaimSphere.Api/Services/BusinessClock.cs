namespace ClaimSphere.Api.Services;

// "Today" for business rules (stage 6): the date in New Jersey (US Eastern), whatever clock the server runs
// on. A cloud server runs on UTC, where after 8 pm Eastern it is already tomorrow.
public static class BusinessClock
{
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static DateOnly Today => DateOn(DateTime.UtcNow);

    // The New Jersey date at a moment given in UTC (daylight saving included).
    public static DateOnly DateOn(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, Eastern));
}
