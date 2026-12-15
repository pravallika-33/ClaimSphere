using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services.ClaimRules;

// Features built for car claims (evidence check, risk signals, automatic document review and approval,
// document readings, the AI summary) that other families don't have yet (LOB Phase 4b).
// Asked for directly on a home claim, they answer with a plain message (FeatureNotAvailableException →
// 409); run in the background after an upload or submit, they skip such claims quietly.
public static class CarOnlyFeatures
{
    public const string RiskChecks = "Evidence checks and risk signals are built for car claims; they aren't available for home claims yet. Review the documents and the story yourself.";
    public const string DocumentReviews = "Automatic document reviews are built for car documents; they aren't available for home claims yet. Review each document yourself.";
    public const string AiSummary = "The AI claim summary is built for car claims; it isn't available for home claims yet.";

    // The products whose claims these features handle (the Auto family).
    public static readonly ProductLine[] AutoProducts = Enum.GetValues<ProductLine>()
        .Where(p => BusinessNumbers.FamilyOf(p) == ProductFamily.Auto).ToArray();

    public static async Task<bool> IsCarClaimAsync(ApplicationDbContext context, int claimId, CancellationToken cancellationToken = default)
    {
        var product = await context.Claims.Where(c => c.Id == claimId).Select(c => (ProductLine?)c.Policy.ProductLine).FirstOrDefaultAsync(cancellationToken);
        return product is null || BusinessNumbers.FamilyOf(product.Value) == ProductFamily.Auto;
    }

    public static async Task RequireCarClaimAsync(ApplicationDbContext context, int claimId, string message, CancellationToken cancellationToken = default)
    {
        if (!await IsCarClaimAsync(context, claimId, cancellationToken)) throw new FeatureNotAvailableException(message);
    }
}

public class FeatureNotAvailableException(string message) : Exception(message);

// Turns FeatureNotAvailableException into 409 Conflict with { message }, which the screens show as is.
public class FeatureNotAvailableFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not FeatureNotAvailableException notAvailable) return;
        context.Result = new ConflictObjectResult(new { message = notAvailable.Message, notAvailable = true });
        context.ExceptionHandled = true;
    }
}
