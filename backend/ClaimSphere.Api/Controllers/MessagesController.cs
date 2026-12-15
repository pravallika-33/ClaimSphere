using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Services.Messages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// The customer's ClaimSphere inbox: their own messages only.
[ApiController]
[Route("api/customer/messages")]
[Authorize(Roles = "Customer")]
public class MessagesController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public MessagesController(ApplicationDbContext context)
    {
        _context = context;
    }

    private int CustomerId => User.GetCustomerId()!.Value;

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var rows = await _context.CustomerMessages.AsNoTracking()
            .Where(m => m.CustomerId == CustomerId)
            .OrderByDescending(m => m.CreatedAt).Take(100)
            .ToListAsync();
        return Ok(rows.Select(m => new
        {
            m.Id, m.Kind, m.ClaimId, m.CreatedAt, m.ReadAt,
            Content = CustomerNotifier.Read(m.ContentJson),
        }));
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount() =>
        Ok(new { count = await _context.CustomerMessages.CountAsync(m => m.CustomerId == CustomerId && m.ReadAt == null) });

    [HttpPost("{id}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var message = await _context.CustomerMessages.FirstOrDefaultAsync(m => m.Id == id && m.CustomerId == CustomerId);
        if (message is null) return NotFound();
        message.ReadAt ??= DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        await _context.CustomerMessages.Where(m => m.CustomerId == CustomerId && m.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, DateTime.UtcNow));
        return NoContent();
    }
}
