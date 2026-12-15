using ClaimSphere.Api.Services.ClaimMoney;
using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// What happens when a document reaches a claim after it was submitted (A2): it is read (layout
// rules, then AI), compared with the claim, counted toward a promise only if it really is that
// kind of document, and a repair estimate updates an unknown cost and the severity. Plain rules;
// the AI only reads. Call after the document is saved; the caller saves again.
public class LateDocumentService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApplicationDbContext _context;
    private readonly DraftDocumentReader _reader;
    private readonly AssignmentService _assignment;
    private readonly IActivityLogger _activityLogger;

    public LateDocumentService(ApplicationDbContext context, DraftDocumentReader reader, AssignmentService assignment, IActivityLogger activityLogger)
    {
        _context = context;
        _reader = reader;
        _assignment = assignment;
        _activityLogger = activityLogger;
    }

    public async Task HandleAsync(Claim claim, ClaimDocument document, CancellationToken cancellationToken = default)
    {
        var uploadedAs = document.DocumentType;
        // Car documents are read and compared with the claim; for other families (homes) a document
        // only counts as received for now (LOB Phase 4b).
        if (claim.Auto is null)
        {
            await PendingDocumentTracker.MarkReceivedAsync(_context, claim, document, _activityLogger);
            return;
        }
        var check = await _reader.ReadForClaimAsync(document, claim.CustomerId, cancellationToken);
        var label = Label(uploadedAs);

        if (check == DocumentReadCheck.NotThisKind)
        {
            // Kept as "Other"; a promise for this kind of document stays open.
            document.DocumentType = ClaimDocumentType.Other;
            var promise = await _context.ClaimPendingDocuments
                .Where(p => p.ClaimId == claim.Id && p.DocumentType == uploadedAs && p.ReceivedAt == null && p.WaivedAt == null)
                .FirstOrDefaultAsync(cancellationToken);
            if (promise is not null)
            {
                promise.RejectedDocument = document;
            }
            _activityLogger.Log(ActivityAction.DocumentRead, claim.Id, nameof(ClaimDocument), document.Id,
                previousState: label, newState: $"{document.FileName} doesn't look like a {label.ToLowerInvariant()}; kept as Other");
            return;
        }

        if (check is not null)
        {
            await _context.Entry(claim.Auto!).Reference(a => a.Vehicle).LoadAsync(cancellationToken);
            await _context.Entry(claim).Reference(c => c.Customer).LoadAsync(cancellationToken);
            await _context.Entry(claim).Reference(c => c.Policy).LoadAsync(cancellationToken);
            DocumentReviewService.RecordFromReading(_context, document, claim);
            var rows = document.ReadStatus == DocumentAnalysisStatus.Completed && document.ExtractedJson is not null
                ? LateDocumentComparison.Compare(uploadedAs, document.ExtractedJson, claim)
                : new List<ComparisonRow>();
            document.ComparisonJson = rows.Count > 0 ? JsonSerializer.Serialize(rows, Json) : null;
            var differences = rows.Count(r => r.Result == ComparisonResult.Mismatch);
            _activityLogger.Log(ActivityAction.DocumentRead, claim.Id, nameof(ClaimDocument), document.Id,
                newState: check == DocumentReadCheck.NotChecked
                    ? $"{label} received (not checked automatically)"
                    : $"{label} read · {(differences == 0 ? "matches the claim" : $"{differences} difference{(differences == 1 ? "" : "s")} with the claim")}");
        }

        await PendingDocumentTracker.MarkReceivedAsync(_context, claim, document, _activityLogger);

        if (uploadedAs == ClaimDocumentType.RepairEstimate && check == DocumentReadCheck.Confirmed
            && JsonSerializer.Deserialize<RepairEstimateExtraction>(document.ExtractedJson!, Json) is { } estimate
            && (estimate.Total ?? (estimate.Lines.Count > 0 ? estimate.Lines.Sum(l => l.Amount) : null)) is { } total and > 0)
        {
            await ApplyEstimateAsync(claim, total);
        }
    }

    // The estimate fills in a cost that was "not known yet" and decides severity. A claim that
    // becomes High while still New with a non-senior adjuster moves to a senior one.
    private async Task ApplyEstimateAsync(Claim claim, decimal total)
    {
        if (claim.EstimatedLossAmount is null)
        {
            claim.EstimatedLossAmount = total;
            claim.LossFromEstimate = true;
            await ClaimLedger.SetReserveToAsync(_context, claim, total, ClaimLedger.Today, null, "Repair estimate received");
        }

        var before = claim.Severity;
        var after = ClaimCreationService.CalculateSeverity(total);
        if (after == before)
        {
            return;
        }

        claim.Severity = after;
        var reason = $"Estimate total {total.ToString("C0", Us)}";
        if (after == ClaimSeverity.High && claim.AssignedEmployeeId is { } assignedId)
        {
            var current = await _context.Employees.FindAsync(assignedId);
            if (current is not null && current.AdjusterLevel != AdjusterLevel.Senior)
            {
                if (claim.Status == ClaimStatus.New && await _assignment.AssignAsync(claim) is { } senior && senior.Id != assignedId)
                {
                    claim.AssignedEmployeeId = senior.Id;
                    _activityLogger.Log(ActivityAction.ClaimAssigned, claim.Id, nameof(Employee), senior.Id,
                        previousState: $"{current.FirstName} {current.LastName}", newState: $"{senior.FirstName} {senior.LastName}",
                        reason: "Severity raised to High; High claims go to a senior adjuster");
                }
                else
                {
                    reason += ". A senior adjuster is recommended for High claims";
                }
            }
        }

        _activityLogger.Log(ActivityAction.SeverityChanged, claim.Id, nameof(Claim), claim.Id,
            previousState: before.ToString(), newState: after.ToString(), reason: reason);
    }

    private static string Label(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.PoliceReport => "Police report",
        ClaimDocumentType.RepairEstimate => "Repair estimate",
        ClaimDocumentType.DamagePhoto => "Damage photo",
        _ => "Document",
    };
}
