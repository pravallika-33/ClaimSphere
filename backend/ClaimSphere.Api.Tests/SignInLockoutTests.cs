using System.Text.Json;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClaimSphere.Api.Tests;

// docs/PRODUCTION-SECURITY-PLAN.md §2.1: 5 wrong passwords in a row lock the account for 15 minutes; a new password
// unlocks it. Uses the real Identity sign-in code with the same lockout settings as Program.cs.
public sealed class SignInLockoutTests : IDisposable
{
    private const string Email = "pat@test.com";
    private const string Password = "Test@123";
    private const string WrongPassword = "Wrong@123";

    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly UserManager<AppUser> _users;
    private readonly AuthController _controller;

    public SignInLockoutTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var databaseName = Guid.NewGuid().ToString();
        services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddIdentity<AppUser, IdentityRole<int>>(SecuritySetup.ConfigureLockout)
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
        services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>();
        services.AddHttpContextAccessor();
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var scoped = _scope.ServiceProvider;
        var http = new DefaultHttpContext { RequestServices = scoped };
        scoped.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        _users = scoped.GetRequiredService<UserManager<AppUser>>();
        var created = _users.CreateAsync(new AppUser { UserName = Email, Email = Email, EmailConfirmed = true }, Password)
            .GetAwaiter().GetResult();
        Assert.True(created.Succeeded);

        _controller = new AuthController(_users, scoped.GetRequiredService<SignInManager<AppUser>>(),
            scoped.GetRequiredService<ApplicationDbContext>())
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }

    private async Task<IActionResult> SignInAsync(string password) =>
        await _controller.Login(new LoginRequest(Email, password));

    private static int? StatusOf(IActionResult result) => result switch
    {
        ObjectResult objectResult => objectResult.StatusCode,
        StatusCodeResult statusResult => statusResult.StatusCode,
        _ => null,
    };

    private static string MessageOf(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value).GetProperty("message").GetString()!;

    [Fact]
    public async Task Four_wrong_passwords_are_refused_as_wrong_and_the_fifth_locks_the_account()
    {
        for (var i = 0; i < 4; i++)
        {
            var wrong = await SignInAsync(WrongPassword);
            Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(wrong));
            Assert.Equal("Invalid email or password.", MessageOf(wrong));
        }

        var fifth = await SignInAsync(WrongPassword);

        Assert.Equal(StatusCodes.Status423Locked, StatusOf(fifth));
        Assert.Equal(SecuritySetup.LockedMessage, MessageOf(fifth));
    }

    [Fact]
    public async Task A_locked_account_is_refused_even_with_the_right_password()
    {
        for (var i = 0; i < 5; i++) await SignInAsync(WrongPassword);

        var right = await SignInAsync(Password);

        Assert.Equal(StatusCodes.Status423Locked, StatusOf(right));
    }

    [Fact]
    public async Task The_lock_lasts_15_minutes()
    {
        for (var i = 0; i < 5; i++) await SignInAsync(WrongPassword);

        var lockEnd = await _users.GetLockoutEndDateAsync((await _users.FindByEmailAsync(Email))!);

        Assert.NotNull(lockEnd);
        Assert.InRange(lockEnd!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task The_right_password_resets_the_count_of_wrong_ones()
    {
        for (var i = 0; i < 4; i++) await SignInAsync(WrongPassword);

        Assert.Equal(StatusCodes.Status200OK, StatusOf(await SignInAsync(Password)));

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(await SignInAsync(WrongPassword)));
        }
    }

    [Fact]
    public async Task A_new_password_unlocks_the_account_at_once()
    {
        for (var i = 0; i < 5; i++) await SignInAsync(WrongPassword);
        var user = (await _users.FindByEmailAsync(Email))!;
        var token = await _users.GeneratePasswordResetTokenAsync(user);

        var reset = await _controller.ResetPassword(new ResetPasswordRequest(Email, token, "Newpass@456"));
        var signIn = await _controller.Login(new LoginRequest(Email, "Newpass@456"));

        Assert.Equal(StatusCodes.Status200OK, StatusOf(reset));
        Assert.Equal(StatusCodes.Status200OK, StatusOf(signIn));
    }
}
