using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Adjuster")]
public class EmployeesController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public EmployeesController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetEmployees()
    {
        var employees = await _context.Employees.Include(e => e.Specialties).Where(e => !e.IsSystem).ToListAsync();
        return Ok(employees.Select(EmployeeDto.From));
    }

    // Which kinds of claim an adjuster handles (LOB Phase 4b). At least one; new claims follow it at once,
    // claims they already have stay with them.
    [HttpPut("{id}/specialties")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetSpecialties(int id, SetSpecialtiesRequest request)
    {
        var employee = await _context.Employees.Include(e => e.Specialties).FirstOrDefaultAsync(e => e.Id == id && !e.IsSystem);
        if (employee is null)
        {
            return NotFound();
        }
        if (employee.Role != EmployeeRole.Adjuster)
        {
            return BadRequest("Only adjusters handle claims.");
        }
        var families = (request.Families ?? new()).Distinct().ToList();
        if (families.Count == 0)
        {
            return BadRequest("Choose at least one kind of claim this adjuster handles.");
        }
        if (families.Any(f => !Enum.IsDefined(f)))
        {
            return BadRequest("Unknown kind of claim.");
        }

        var before = string.Join(", ", AssignmentService.SpecialtiesOf(employee));
        // Only what changed: removing and re-adding the same specialty in one save would clash on its key.
        foreach (var removed in employee.Specialties.Where(s => !families.Contains(s.Family)).ToList())
        {
            employee.Specialties.Remove(removed);
        }
        foreach (var family in families.Where(f => employee.Specialties.All(s => s.Family != f)).Order())
        {
            employee.Specialties.Add(new EmployeeSpecialty { Family = family });
        }
        var after = string.Join(", ", families.Order());
        if (before != after && HttpContext?.RequestServices?.GetService<IActivityLogger>() is { } logger)
        {
            logger.Log(ActivityAction.SpecialtiesChanged, null, nameof(Employee), employee.Id, previousState: before, newState: after,
                reason: $"{employee.FirstName} {employee.LastName} handles {after}");
        }
        await _context.SaveChangesAsync();

        // A claim that was waiting for someone with this specialty may now find an adjuster.
        if (HttpContext?.RequestServices?.GetService<AssignmentService>() is { } assignment
            && HttpContext.RequestServices.GetService<IActivityLogger>() is { } activityLogger)
        {
            await assignment.RetryUnassignedAsync(activityLogger);
        }
        return Ok(EmployeeDto.From(employee));
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CreateEmployee(CreateEmployeeRequest request)
    {
        var departmentExists = await _context.Departments.AnyAsync(d => d.Id == request.DepartmentId);
        if (!departmentExists)
        {
            return BadRequest($"Department {request.DepartmentId} does not exist.");
        }

        var employee = new Employee
        {
            FirstName = request.FirstName,
            LastName = request.LastName,
            Email = request.Email,
            Role = request.Role,
            AdjusterLevel = request.AdjusterLevel,
            DepartmentId = request.DepartmentId,
            DailyCapacity = request.DailyCapacity,
            IsActive = request.IsActive
        };

        _context.Employees.Add(employee);
        await _context.SaveChangesAsync();

        return Created($"api/employees/{employee.Id}", EmployeeDto.From(employee));
    }

    [HttpPatch("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateEmployee(int id, UpdateEmployeeRequest request)
    {
        var employee = await _context.Employees.Include(e => e.Specialties).FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return NotFound();
        }

        if (request.AdjusterLevel.HasValue)
        {
            employee.AdjusterLevel = request.AdjusterLevel;
        }

        if (request.DailyCapacity.HasValue)
        {
            employee.DailyCapacity = request.DailyCapacity.Value;
        }

        var leaving = employee.IsActive && request.IsActive == false;
        if (request.IsActive.HasValue)
        {
            employee.IsActive = request.IsActive.Value;
        }

        await _context.SaveChangesAsync();

        // Set inactive: their open claims go to colleagues (C3).
        if (leaving && HttpContext?.RequestServices?.GetService<AssignmentService>() is { } assignment
            && HttpContext.RequestServices.GetService<IActivityLogger>() is { } activityLogger)
        {
            await assignment.ReassignFromAsync(employee.Id, activityLogger);
        }

        return Ok(EmployeeDto.From(employee));
    }
}

public record CreateEmployeeRequest(
    string FirstName,
    string LastName,
    string Email,
    EmployeeRole Role,
    AdjusterLevel? AdjusterLevel,
    int DepartmentId,
    int DailyCapacity,
    bool IsActive = true);

public record SetSpecialtiesRequest(List<ProductFamily>? Families);

// An employee for the admin's Employees page, with the kinds of claim they handle.
public record EmployeeDto(int Id, string FirstName, string LastName, string Email, EmployeeRole Role, AdjusterLevel? AdjusterLevel,
    int DepartmentId, int DailyCapacity, bool IsActive, IReadOnlyList<ProductFamily> Specialties)
{
    public static EmployeeDto From(Employee e) => new(e.Id, e.FirstName, e.LastName, e.Email, e.Role, e.AdjusterLevel,
        e.DepartmentId, e.DailyCapacity, e.IsActive, e.Role == EmployeeRole.Adjuster ? AssignmentService.SpecialtiesOf(e) : Array.Empty<ProductFamily>());
}

public record UpdateEmployeeRequest(
    AdjusterLevel? AdjusterLevel,
    int? DailyCapacity,
    bool? IsActive);
