using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Controllers;

// "Use a sample VIN" for trying ClaimSphere out: development only, so it never exists in a real setup.
[ApiController]
[Route("api/sample-vin")]
[Authorize(Roles = "Admin,Customer")]
public class SampleVinController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IWebHostEnvironment _environment;

    public SampleVinController(ApplicationDbContext context, IWebHostEnvironment environment)
    {
        _context = context;
        _environment = environment;
    }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        if (!_environment.IsDevelopment()) return NotFound();
        var (vin, car) = await SampleVins.NextAsync(_context);
        return Ok(new { vin, car });
    }
}
