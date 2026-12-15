using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Keeps a claim's promised documents up to date when a document arrives. Until slice 1f reads
// later uploads, a document of the promised type counts as received.
public static class PendingDocumentTracker
{
    public static async Task MarkReceivedAsync(ApplicationDbContext context, Claim claim, ClaimDocument document, IActivityLogger activityLogger)
    {
        var outstanding = await context.ClaimPendingDocuments
            .Where(p => p.ClaimId == claim.Id && p.DocumentType == document.DocumentType && p.ReceivedAt == null && p.WaivedAt == null)
            .ToListAsync();
        foreach (var pending in outstanding)
        {
            pending.ReceivedAt = DateTime.UtcNow;
            pending.ReceivedDocument = document;
            activityLogger.Log(ActivityAction.PromisedDocumentReceived, claim.Id, nameof(ClaimPendingDocument), pending.Id,
                previousState: "Pending", newState: pending.DueAt < DateTime.UtcNow ? "Received after its due date" : "Received");
        }

        if (document.DocumentType == ClaimDocumentType.PoliceReport && claim.PoliceReportStatus == PoliceReportStatus.Pending)
        {
            claim.PoliceReportStatus = PoliceReportStatus.Available;
        }
    }

    // Outstanding (neither received nor waived) promised documents block approval.
    public static Task<List<ClaimPendingDocument>> OutstandingAsync(ApplicationDbContext context, int claimId) =>
        context.ClaimPendingDocuments
            .Where(p => p.ClaimId == claimId && p.ReceivedAt == null && p.WaivedAt == null)
            .OrderBy(p => p.DueAt)
            .ToListAsync();
}
