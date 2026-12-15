using System.Security.Claims;
using ClaimSphere.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services;

// Extends Identity's default claims with CustomerId/EmployeeId, so controllers can
// read scoping identity straight off HttpContext.User without a DB round-trip.
public class AppUserClaimsPrincipalFactory : UserClaimsPrincipalFactory<AppUser, IdentityRole<int>>
{
    public AppUserClaimsPrincipalFactory(
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole<int>> roleManager,
        IOptions<IdentityOptions> optionsAccessor)
        : base(userManager, roleManager, optionsAccessor)
    {
    }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        if (user.CustomerId is not null)
        {
            identity.AddClaim(new System.Security.Claims.Claim("CustomerId", user.CustomerId.Value.ToString()));
        }

        if (user.EmployeeId is not null)
        {
            identity.AddClaim(new System.Security.Claims.Claim("EmployeeId", user.EmployeeId.Value.ToString()));
        }

        return identity;
    }
}
