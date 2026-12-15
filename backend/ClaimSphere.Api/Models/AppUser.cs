using Microsoft.AspNetCore.Identity;

namespace ClaimSphere.Api.Models;

public class AppUser : IdentityUser<int>
{
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
}
