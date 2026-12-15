using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ClaimNotesController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public ClaimNotesController(ApplicationDbContext context)
    {
        _context = context;
    }

    // Claim notes are internal (adjuster/admin only) and must never be returned to customers.
    [HttpGet]
    [Authorize(Roles = "Adjuster,Admin")]
    public async Task<IActionResult> GetClaimNotes()
    {
        // Author included so the review page can show who wrote each note.
        var query = _context.ClaimNotes.AsNoTracking().Include(n => n.Employee).AsQueryable();

        if (User.IsAdjuster())
        {
            query = query.Where(n => n.Claim.AssignedEmployeeId == User.GetEmployeeId());
        }
        else if (!User.IsAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, "Claim notes are internal.");
        }

        var claimNotes = await query.ToListAsync();
        return Ok(claimNotes);
    }

    [HttpPost]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CreateClaimNote(CreateClaimNoteRequest request)
    {
        if (User.GetEmployeeId() is null)
        {
            return BadRequest("Only the assigned adjuster can add notes.");
        }

        var employeeId = User.GetEmployeeId()!.Value;

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadRequest("Text is required.");
        }

        var claim = await _context.Claims.FindAsync(request.ClaimId);
        if (claim is null)
        {
            return BadRequest($"Claim {request.ClaimId} does not exist.");
        }

        if (claim.AssignedEmployeeId != employeeId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");
        }

        var note = new ClaimNote
        {
            ClaimId = request.ClaimId,
            EmployeeId = employeeId,
            Text = request.Text
        };

        _context.ClaimNotes.Add(note);
        await _context.SaveChangesAsync();

        return Created($"api/claimnotes/{note.Id}", note);
    }
}

public record CreateClaimNoteRequest(int ClaimId, string Text);
