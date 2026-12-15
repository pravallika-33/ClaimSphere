using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests.Helpers;

// Gets a verified claim to a finalized line-item evaluation in one call, for tests whose
// subject is what comes after evaluation (decisions, workflow).
public static class TestEvaluation
{
    // A reviewed Repair Estimate document — finalizing requires one.
    public static ClaimDocument AddRepairEstimate(ApplicationDbContext context, int claimId)
    {
        var document = new ClaimDocument
        {
            ClaimId = claimId,
            DocumentType = ClaimDocumentType.RepairEstimate,
            FileName = "estimate.pdf",
            StoragePath = "test/estimate.pdf",
            ReviewStatus = DocumentReviewStatus.Reviewed,
        };
        context.ClaimDocuments.Add(document);
        context.SaveChanges();
        return document;
    }

    // One Body/Exterior line (Standard benchmark $2,500): supported below the estimate is
    // recorded as Reduced with the given reason; otherwise the line is Supported.
    public static async Task FinalizeSingleLineAsync(
        ApplicationDbContext context, ClaimsController controller, Claim claim,
        decimal estimate, decimal? supported = null, string? reason = null)
    {
        AddRepairEstimate(context, claim.Id);
        var reduced = supported is not null && supported < estimate;
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, new EvaluationLineRequest(
            null, "Body repair", RepairCategory.BodyExterior, estimate,
            reduced ? EvaluationLineStatus.Reduced : EvaluationLineStatus.Supported,
            reduced ? supported : null, reason, null, null)));
        Assert.IsType<OkObjectResult>(await controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(null)));
    }
}
