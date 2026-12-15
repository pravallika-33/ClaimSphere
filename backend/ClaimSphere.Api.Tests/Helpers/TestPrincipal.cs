using System.Security.Claims;

namespace ClaimSphere.Api.Tests.Helpers;

// Builds a ClaimsPrincipal shaped like the real one AppUserClaimsPrincipalFactory issues
// at sign-in (CustomerId/EmployeeId claims + a role claim), so controller code that reads
// User.GetCustomerId()/IsCustomer()/etc. behaves exactly as it does at runtime, without
// needing a real HTTP/cookie pipeline.
public static class TestPrincipal
{
    public static ClaimsPrincipal ForCustomer(int customerId)
    {
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim("CustomerId", customerId.ToString()),
                new Claim(ClaimTypes.Role, "Customer"),
            },
            authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }

    public static ClaimsPrincipal ForEmployee(int employeeId, string role)
    {
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim("EmployeeId", employeeId.ToString()),
                new Claim(ClaimTypes.Role, role),
            },
            authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }
}
