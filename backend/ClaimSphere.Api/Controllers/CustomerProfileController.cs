using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// Separate from CustomersController ([Authorize(Roles = "Admin,Adjuster")] at the class
// level) because a method-level [Authorize(Roles = "Customer")] there would AND with that
// attribute and become unreachable. This one is the customer's own self-service profile.
[ApiController]
[Route("api/customers/me")]
[Authorize(Roles = "Customer")]
public class CustomerProfileController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public CustomerProfileController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetProfile()
    {
        if (User.GetCustomerId() is not int customerId)
        {
            return BadRequest("An acting customer is required.");
        }

        var customer = await _context.Customers
            .AsNoTracking()
            .Include(c => c.Policies).ThenInclude(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .FirstOrDefaultAsync(c => c.Id == customerId);

        if (customer is null)
        {
            return NotFound();
        }

        return Ok(ToProfileResponse(customer));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request)
    {
        if (User.GetCustomerId() is not int customerId)
        {
            return BadRequest("An acting customer is required.");
        }

        var customer = await _context.Customers
            .Include(c => c.Policies).ThenInclude(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .FirstOrDefaultAsync(c => c.Id == customerId);

        if (customer is null)
        {
            return NotFound();
        }

        customer.DateOfBirth = request.DateOfBirth;
        customer.Gender = request.Gender;
        await _context.SaveChangesAsync();

        return Ok(ToProfileResponse(customer));
    }

    private static CustomerProfileResponse ToProfileResponse(Customer customer)
    {
        // One row per insured vehicle on each of the customer's policies.
        var vehicles = customer.Policies
            .SelectMany(p => p.PolicyVehicles.Select(pv => new CustomerVehicleResponse(
                p.Id, p.PolicyNumber, pv.Vehicle.DisplayName, p.IsActive,
                pv.Vehicle.Id, pv.Vehicle.VehicleClass, pv.Vehicle.LicensePlate)))
            .ToList();

        return new CustomerProfileResponse(
            customer.FirstName,
            customer.LastName,
            customer.Email,
            customer.DateOfBirth,
            customer.Gender,
            vehicles);
    }
}

public record UpdateProfileRequest(DateOnly? DateOfBirth, Gender? Gender);

public record CustomerVehicleResponse(
    int PolicyId,
    string PolicyNumber,
    string VehicleName,
    bool IsActive,
    int VehicleId,
    VehicleClass VehicleClass,
    string LicensePlate);

public record CustomerProfileResponse(
    string FirstName,
    string LastName,
    string Email,
    DateOnly? DateOfBirth,
    Gender? Gender,
    List<CustomerVehicleResponse> Vehicles);
