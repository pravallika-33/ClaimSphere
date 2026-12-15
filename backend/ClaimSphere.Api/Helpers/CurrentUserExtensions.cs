using System.Security.Claims;

namespace ClaimSphere.Api.Helpers;

// Reads the CustomerId/EmployeeId/role claims established at sign-in
// (see AppUserClaimsPrincipalFactory) off the authenticated ClaimsPrincipal.
public static class CurrentUserExtensions
{
    public static int? GetCustomerId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue("CustomerId"), out var id) ? id : null;

    public static int? GetEmployeeId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue("EmployeeId"), out var id) ? id : null;

    public static bool IsCustomer(this ClaimsPrincipal user) => user.IsInRole("Customer");
    public static bool IsAdjuster(this ClaimsPrincipal user) => user.IsInRole("Adjuster");
    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole("Admin");
}
