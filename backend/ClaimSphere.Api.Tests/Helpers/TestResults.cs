using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests.Helpers;

public static class TestResults
{
    // A customer's claim creation answers with the customer-safe view; tests that check
    // internal fields (severity, assignment) read the saved claim itself.
    public static Claim CreatedClaim(ApplicationDbContext context, IActionResult result) =>
        CreatedClaim(context, Assert.IsType<CreatedResult>(result));

    public static Claim CreatedClaim(ApplicationDbContext context, CreatedResult created)
    {
        var view = Assert.IsType<CustomerClaimDto>(created.Value);
        return context.Claims.Find(view.Id)!;
    }
}
