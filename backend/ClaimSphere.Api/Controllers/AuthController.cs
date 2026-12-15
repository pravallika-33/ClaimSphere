using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Messages;
using ClaimSphere.Api.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly ApplicationDbContext _context;

    public AuthController(UserManager<AppUser> userManager, SignInManager<AppUser> signInManager, ApplicationDbContext context)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _context = context;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(SecuritySetup.LoginPolicy)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        // Wrong passwords are counted; the 5th in a row locks the account for 15 minutes, and a locked account is
        // refused even with the right password (decision S2: it is told so, and how to get out).
        var passwordCheck = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (passwordCheck.IsLockedOut)
        {
            return StatusCode(StatusCodes.Status423Locked, new { message = SecuritySetup.LockedMessage });
        }

        if (!passwordCheck.Succeeded)
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        // Checked only AFTER the password is confirmed correct, so a wrong-password guess
        // against an inactive employee's email never reveals that the account is inactive.
        // Employees can be deactivated by an admin; Customers have no equivalent flag today.
        if (user.EmployeeId is not null)
        {
            var employee = await _context.Employees.FindAsync(user.EmployeeId.Value);
            if (employee is null || !employee.IsActive)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { message = "Your account is inactive. Please contact your administrator." });
            }
        }

        var (role, displayName) = await ResolveRoleAndDisplayNameAsync(user);

        // Portal is which login form was used (Customer or Employee) — lets us reject a
        // correct-but-wrong-portal login clearly, instead of silently succeeding and
        // redirecting somewhere the person didn't expect.
        if (!string.IsNullOrEmpty(request.Portal))
        {
            var isEmployeePortal = string.Equals(request.Portal, "Employee", StringComparison.OrdinalIgnoreCase);
            var isEmployeeAccount = user.EmployeeId is not null;

            if (isEmployeePortal && !isEmployeeAccount)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { message = "This login is for employees only. Please use the customer login." });
            }

            if (!isEmployeePortal && isEmployeeAccount)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { message = "This login is for customers only. Please use Employee Access to sign in." });
            }
        }

        // isPersistent controls whether the auth cookie survives closing the browser
        // (Remember Me) or is a session-only cookie that's gone when the browser closes.
        await _signInManager.SignInAsync(user, isPersistent: request.RememberMe);

        return Ok(new LoginResponse(role, displayName));
    }

    // Anyone can create a customer account (C1), with or without a policy: they add their policy
    // later with its number. Signed in straight away.
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(SecuritySetup.RegisterPolicy)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var errors = new Dictionary<string, string>();
        string Clean(string? v) => (v ?? "").Trim();
        var first = Clean(request.FirstName);
        var last = Clean(request.LastName);
        var email = Clean(request.Email).ToLowerInvariant();
        if (first.Length is 0 or > 50) errors["firstName"] = "Enter your first name.";
        if (last.Length is 0 or > 50) errors["lastName"] = "Enter your last name.";
        if (!System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) errors["email"] = "Enter a valid email address.";
        var today = Services.BusinessClock.Today;   // US Eastern (stage 6)
        if (request.DateOfBirth is not { } dob || dob >= today) errors["dateOfBirth"] = "Enter your date of birth.";
        else if (dob > today.AddYears(-16)) errors["dateOfBirth"] = "You must be at least 16 to create an account.";
        if (request.Gender is not { } gender || !Enum.IsDefined(gender)) errors["gender"] = "Choose an option.";
        if ((request.Password ?? "").Length < 8) errors["password"] = "Use at least 8 characters, with an uppercase letter, a number and a symbol.";
        else if (request.Password != request.ConfirmPassword) errors["confirmPassword"] = "The passwords don't match.";
        if (errors.Count == 0 && await _userManager.FindByEmailAsync(email) is not null) errors["email"] = "An account with this email already exists. Sign in instead.";
        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        // Stage 6: the customer record, the login and its role are saved together or not at all.
        Customer customer = null!;
        AppUser user = null!;
        var created = await _context.AllOrNothingAsync(async () =>
        {
            customer = new Customer { FirstName = first, LastName = last, Email = email, DateOfBirth = request.DateOfBirth, Gender = request.Gender };
            _context.Customers.Add(customer);
            await _context.SaveChangesAsync();
            user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, CustomerId = customer.Id };
            var result = await _userManager.CreateAsync(user, request.Password!);
            if (result.Succeeded) await _userManager.AddToRoleAsync(user, "Customer");
            return result;
        }, result => result.Succeeded);
        if (!created.Succeeded)
        {
            var message = string.Join(" ", created.Errors.Select(e => e.Description));
            return BadRequest(new { message, errors = new Dictionary<string, string> { ["password"] = message } });
        }
        await _signInManager.SignInAsync(user, isPersistent: false);
        if (HttpContext?.RequestServices?.GetService<CustomerNotifier>() is { } notifier)
        {
            await notifier.WelcomeAsync(customer.Id);
            await notifier.PoliciesWaitingForAsync(customer.Id);
        }
        return Ok(new LoginResponse("Customer", $"{first} {last}"));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(SecuritySetup.ForgotPasswordPolicy)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, [FromServices] IWebHostEnvironment environment)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);

        // The same answer whether or not the email has an account, so this page can't be used to find out who
        // has one. The link is emailed; in Development it is also returned, to use without the test inbox.
        if (user is null)
        {
            return Ok(new ForgotPasswordResponse("If that email exists, a reset link has been generated.", null));
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var link = $"/reset-password?email={Uri.EscapeDataString(request.Email)}&token={Uri.EscapeDataString(token)}";
        // Emailed (the test inbox by default); still shown on screen in development.
        HttpContext?.RequestServices?.GetService<CustomerNotifier>()?.PasswordReset(request.Email, link);
        var resetLink = environment.IsDevelopment() ? link : null;

        return Ok(new ForgotPasswordResponse("If that email exists, a reset link has been generated.", resetLink));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(SecuritySetup.ResetPasswordPolicy)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return BadRequest(new { message = "This reset link is invalid or has expired." });
        }

        var result = await _userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return BadRequest(new { message = "This reset link is invalid or has expired." });
        }

        // A new password unlocks the account at once (decision S3), so a real user who forgot it isn't stuck.
        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);

        return Ok(new { message = "Your password has been reset." });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return BadRequest(new { message = string.Join(" ", result.Errors.Select(e => e.Description)) });
        }

        return Ok(new { message = "Your password has been changed." });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Unauthorized();
        }

        var (role, displayName) = await ResolveRoleAndDisplayNameAsync(user);
        return Ok(new MeResponse(role, displayName, user.CustomerId, user.EmployeeId));
    }

    private async Task<(string Role, string DisplayName)> ResolveRoleAndDisplayNameAsync(AppUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? string.Empty;

        string displayName;
        if (user.CustomerId is not null)
        {
            var customer = await _context.Customers.FindAsync(user.CustomerId.Value);
            displayName = customer is not null ? $"{customer.FirstName} {customer.LastName}" : user.Email ?? string.Empty;
        }
        else if (user.EmployeeId is not null)
        {
            var employee = await _context.Employees.FindAsync(user.EmployeeId.Value);
            displayName = employee is not null ? $"{employee.FirstName} {employee.LastName}" : user.Email ?? string.Empty;
        }
        else
        {
            displayName = user.Email ?? string.Empty;
        }

        return (role, displayName);
    }
}

public record LoginRequest(string Email, string Password, bool RememberMe = false, string? Portal = null);

public record LoginResponse(string Role, string DisplayName);

public record RegisterRequest(string? FirstName, string? LastName, string? Email, DateOnly? DateOfBirth, Gender? Gender, string? Password, string? ConfirmPassword);

public record MeResponse(string Role, string DisplayName, int? CustomerId, int? EmployeeId);

public record ForgotPasswordRequest(string Email);

public record ForgotPasswordResponse(string Message, string? ResetLink);

public record ResetPasswordRequest(string Email, string Token, string NewPassword);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
