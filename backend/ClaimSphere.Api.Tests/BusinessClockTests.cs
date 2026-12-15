using ClaimSphere.Api.Services;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Stage 6: "today" for business rules is the date in New Jersey, whatever clock the server runs on (a cloud server
// runs on UTC, where after 8 pm Eastern it is already tomorrow).
public class BusinessClockTests
{
    [Theory]
    [InlineData("2026-10-24T01:30:00Z", "2026-10-23")]   // 9:30 pm in New Jersey (daylight saving time)
    [InlineData("2026-10-24T04:00:00Z", "2026-10-24")]   // midnight in New Jersey
    [InlineData("2026-12-01T04:59:00Z", "2026-11-30")]   // 11:59 pm in New Jersey (standard time)
    [InlineData("2026-12-01T05:00:00Z", "2026-12-01")]
    public void Today_is_the_date_in_New_Jersey(string utc, string expected)
    {
        var moment = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        Assert.Equal(DateOnly.Parse(expected), BusinessClock.DateOn(moment));
    }
}
