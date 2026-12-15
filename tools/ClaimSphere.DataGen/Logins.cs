using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace ClaimSphere.DataGen;

// The app's login store (ASP.NET Core Identity) on the generator's database connection, to create logins the same way
// the app's demo seed does (hashed password, role).
public static class Logins
{
    public static UserManager<AppUser> Manager(ApplicationDbContext db)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db);
        services.AddIdentityCore<AppUser>().AddRoles<IdentityRole<int>>().AddEntityFrameworkStores<ApplicationDbContext>();
        return services.BuildServiceProvider().GetRequiredService<UserManager<AppUser>>();
    }
}
