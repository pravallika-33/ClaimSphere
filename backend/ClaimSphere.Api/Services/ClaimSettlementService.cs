using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Settlement and closure rules (03 Remaining Work §4). Record keeping only — no payment.
//   Approved --start--> SettlementInProgress (settlement Pending)
//            --record--> settlement Settled (amount <= approved; lower needs an internal note)
//            --close---> Closed
//   Denied   --close---> Closed (the denial reason and history are kept as they are)
// The caller checks the claim exists and is assigned to the acting adjuster; each method
// stages its changes and audit row, then saves once.
public class ClaimSettlementService
{
    // Home claims (LOB Phase 4c): how long the customer has to send proof of repair after the first payment.
    public const int ProofOfRepairDays = 180;

    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;

    public ClaimSettlementService(ApplicationDbContext context, IActivityLogger activityLogger)
    {
        _context = context;
        _activityLogger = activityLogger;
    }

    public Task<ClaimSettlement?> GetAsync(int claimId) =>
        _context.ClaimSettlements.AsNoTracking().FirstOrDefaultAsync(s => s.ClaimId == claimId);

    public async Task<string?> StartAsync(Claim claim, int employeeId)
    {
        if (claim.Status != ClaimStatus.Approved)
        {
            return $"Cannot start settlement: claim is in {claim.Status} status, expected Approved.";
        }

        if (claim.PayableAmount is not > 0m)
        {
            return "This claim has no approved amount to settle.";
        }

        if (await _context.ClaimSettlements.AnyAsync(s => s.ClaimId == claim.Id))
        {
            return "Settlement has already been started for this claim.";
        }

        // Finalized versions are the current ones (a revised version supersedes the old).
        var basisIds = await _context.ClaimEvaluations
            .Where(e => e.ClaimId == claim.Id && e.Status == EvaluationStatus.Finalized)
            .OrderBy(e => e.Id)
            .Select(e => e.Id)
            .ToListAsync();

        _context.ClaimSettlements.Add(new ClaimSettlement
        {
            ClaimId = claim.Id,
            ApprovedAmount = claim.PayableAmount.Value,
            DecisionType = claim.DecisionType,
            BasisEvaluationIds = basisIds.Count > 0 ? string.Join(",", basisIds) : null,
            HeldBackAmount = claim.HeldBackAmount is > 0m ? claim.HeldBackAmount : null,
            Status = SettlementStatus.Pending,
            StartedByEmployeeId = employeeId,
        });

        claim.Status = ClaimStatus.SettlementInProgress;
        LogStatusChange(ActivityAction.SettlementStarted, claim, ClaimStatus.Approved,
            $"Approved amount {claim.PayableAmount.Value:0.00}");
        await _context.SaveChangesAsync();
        return null;
    }

    public async Task<string?> RecordAsync(Claim claim, RecordSettlementRequest request, int employeeId)
    {
        if (claim.Status != ClaimStatus.SettlementInProgress)
        {
            return $"Cannot record a settlement: claim is in {claim.Status} status, expected SettlementInProgress.";
        }

        var settlement = await _context.ClaimSettlements.FirstOrDefaultAsync(s => s.ClaimId == claim.Id);
        if (settlement is null)
        {
            return "Settlement has not been started for this claim.";
        }

        if (settlement.Status == SettlementStatus.Settled)
        {
            return "This settlement has already been recorded.";
        }

        if (request.SettlementAmount <= 0m)
        {
            return "The settlement amount must be more than $0.";
        }

        if (request.SettlementAmount > settlement.ApprovedAmount)
        {
            return $"The settlement amount can't be more than the approved amount of ${settlement.ApprovedAmount:N2}.";
        }

        var note = string.IsNullOrWhiteSpace(request.InternalNote) ? null : request.InternalNote.Trim();
        if (request.SettlementAmount < settlement.ApprovedAmount && note is null)
        {
            return "Explain in the internal note why the settlement is less than the approved amount.";
        }

        if (!Enum.IsDefined(request.Method))
        {
            return "Choose how the settlement was made.";
        }

        settlement.SettlementAmount = request.SettlementAmount;
        settlement.Method = request.Method;
        settlement.Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
        settlement.InternalNote = note;
        settlement.Status = SettlementStatus.Settled;
        settlement.RecordedAt = DateTime.UtcNow;
        settlement.RecordedByEmployeeId = employeeId;

        // The note stays out of the audit text; it is on the settlement record for adjusters.
        var summary = $"Settled {request.SettlementAmount:0.00} of {settlement.ApprovedAmount:0.00} by {request.Method}"
            + (settlement.Reference is null ? "" : $", ref {settlement.Reference}");
        _activityLogger.Log(ActivityAction.SettlementCompleted, claim.Id, nameof(ClaimSettlement), settlement.Id,
            SettlementStatus.Pending.ToString(), SettlementStatus.Settled.ToString(), summary);
        await ClaimLedger.AddPaymentAsync(_context, claim, request.SettlementAmount, ClaimLedger.Today, employeeId, "Settlement recorded");

        // Home claims: the held-back amount waits for proof of repair, tracked as a document the customer
        // will send (reminders, due date and overdue as for any promised document).
        if (settlement.HeldBackAmount is > 0m)
        {
            var due = settlement.RecordedAt.Value.AddDays(ProofOfRepairDays);
            _context.ClaimPendingDocuments.Add(new ClaimPendingDocument
            {
                ClaimId = claim.Id,
                DocumentType = ClaimDocumentType.RepairInvoice,
                PromisedAt = settlement.RecordedAt.Value,
                DueAt = due,
            });
            _activityLogger.Log(ActivityAction.DocumentPromised, claim.Id, nameof(ClaimSettlement), settlement.Id,
                newState: $"Final repair invoice due {due:d MMM yyyy} for the held-back {settlement.HeldBackAmount:0.00}");
        }
        await _context.SaveChangesAsync();
        return null;
    }

    // The payment after the repair (home claims): what the final invoice and receipts show was spent
    // above the worth today already counted, up to the held-back amount. Less needs an internal note.
    public async Task<string?> RecordSecondPaymentAsync(Claim claim, SecondPaymentRequest request, int employeeId)
    {
        var (settlement, error) = await HeldBackSettlementAsync(claim);
        if (settlement is null) return error;

        var proof = await _context.ClaimPendingDocuments
            .Where(p => p.ClaimId == claim.Id && p.DocumentType == ClaimDocumentType.RepairInvoice)
            .OrderByDescending(p => p.Id).FirstOrDefaultAsync();
        if (proof?.ReceivedAt is null)
        {
            return "Wait for the customer's final repair invoice before paying the held-back amount.";
        }
        if (request.InvoiceTotal is null && request.ReceiptsTotal is null)
        {
            return "Enter the final invoice total or the receipts total.";
        }
        if (request.InvoiceTotal is < 0m || request.ReceiptsTotal is < 0m)
        {
            return "Totals can't be negative.";
        }

        var suggested = await SuggestedSecondPaymentAsync(claim, request.InvoiceTotal, request.ReceiptsTotal);
        if (request.Amount <= 0m)
        {
            return "The amount must be more than $0. If nothing is owed, close the claim without the held-back amount.";
        }
        if (request.Amount > suggested)
        {
            return $"The second payment can't be more than {suggested:N2}: what was spent above the worth today already counted, up to the held-back amount.";
        }
        var note = string.IsNullOrWhiteSpace(request.InternalNote) ? null : request.InternalNote.Trim();
        if (request.Amount < suggested && note is null)
        {
            return "Explain in the internal note why the second payment is less than suggested.";
        }
        if (!Enum.IsDefined(request.Method))
        {
            return "Choose how the payment was made.";
        }

        settlement.InvoiceTotal = request.InvoiceTotal;
        settlement.ReceiptsTotal = request.ReceiptsTotal;
        settlement.SecondPaymentAmount = request.Amount;
        settlement.SecondPaymentMethod = request.Method;
        settlement.SecondPaymentReference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
        settlement.SecondPaymentNote = note;
        settlement.SecondPaidAt = DateTime.UtcNow;
        settlement.SecondPaidByEmployeeId = employeeId;

        _activityLogger.Log(ActivityAction.SecondPaymentRecorded, claim.Id, nameof(ClaimSettlement), settlement.Id,
            newState: $"Paid {request.Amount:0.00} of the held-back {settlement.HeldBackAmount:0.00} after the repair by {request.Method}"
                + (settlement.SecondPaymentReference is null ? "" : $", ref {settlement.SecondPaymentReference}"));
        await ClaimLedger.AddPaymentAsync(_context, claim, request.Amount, ClaimLedger.Today, employeeId,
            "Paid after the repair", ReserveBucket.RecoverableDepreciation);
        await _context.SaveChangesAsync();
        return null;
    }

    // No proof of repair by the due date: the held-back amount is released and the claim closes.
    public async Task<string?> CloseWithoutHeldBackAsync(Claim claim, string? reason, int employeeId)
    {
        var (settlement, error) = await HeldBackSettlementAsync(claim);
        if (settlement is null) return error;

        var proof = await _context.ClaimPendingDocuments
            .Where(p => p.ClaimId == claim.Id && p.DocumentType == ClaimDocumentType.RepairInvoice)
            .OrderByDescending(p => p.Id).FirstOrDefaultAsync();
        if (proof is { IsOutstanding: true, IsOverdue: false })
        {
            return $"The final repair invoice is due {proof.DueAt:d MMM yyyy}. The held-back amount can be closed without payment once that date has passed.";
        }
        if (proof is { ReceivedAt: not null })
        {
            return "The final repair invoice has arrived: record the payment after the repair.";
        }
        var why = reason?.Trim();
        if (string.IsNullOrEmpty(why) || why.Length < 10)
        {
            return "Explain why the held-back amount isn't paid (at least 10 characters).";
        }
        why = why.Length > 500 ? why[..500] : why;

        var now = DateTime.UtcNow;
        settlement.HeldBackReleasedAt = now;
        settlement.HeldBackReleaseReason = why;
        if (proof is { IsOutstanding: true })
        {
            proof.WaivedAt = now;
            proof.WaivedReason = why;
            proof.WaivedByEmployeeId = employeeId;
        }
        _activityLogger.Log(ActivityAction.HeldBackReleased, claim.Id, nameof(ClaimSettlement), settlement.Id,
            newState: $"Held-back {settlement.HeldBackAmount:0.00} not paid: no proof of repair", reason: why);
        await ClaimLedger.SetReserveToAsync(_context, claim, 0m, ClaimLedger.Today, employeeId,
            "No proof of repair", ReserveBucket.RecoverableDepreciation);
        return await CloseAsync(claim);
    }

    // What the second payment can be at most, from the finalized evaluations of the claim.
    public async Task<decimal> SuggestedSecondPaymentAsync(Claim claim, decimal? invoiceTotal, decimal? receiptsTotal)
    {
        var finalized = await _context.ClaimEvaluations.AsNoTracking()
            .Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .Where(e => e.ClaimId == claim.Id && e.Status == EvaluationStatus.Finalized)
            .ToListAsync();
        var money = finalized.Select(e => new HomeValuation.CoverageMoney(e.ClaimCoverage.PolicyCoverage.CoverageType,
            e.SupportedLossAmount, e.DepreciationTotal ?? 0m, e.ActualCashValueTotal ?? 0m, e.DeductibleApplied ?? 0m,
            e.PayableAmount ?? 0m, e.HeldBackAmount ?? 0m, e.LimitApplied ?? false));
        return HomeValuation.SecondPayment(money, invoiceTotal, receiptsTotal);
    }

    private async Task<(ClaimSettlement?, string?)> HeldBackSettlementAsync(Claim claim)
    {
        if (claim.Status != ClaimStatus.SettlementInProgress)
        {
            return (null, $"Claim is in {claim.Status} status, expected SettlementInProgress.");
        }
        var settlement = await _context.ClaimSettlements.FirstOrDefaultAsync(s => s.ClaimId == claim.Id);
        if (settlement is null || settlement.Status != SettlementStatus.Settled)
        {
            return (null, "Record the first payment first.");
        }
        if (settlement.HeldBackAmount is not > 0m)
        {
            return (null, "Nothing was held back on this claim.");
        }
        if (settlement.SecondPaidAt is not null || settlement.HeldBackReleasedAt is not null)
        {
            return (null, "The held-back amount has already been settled.");
        }
        return (settlement, null);
    }

    public async Task<string?> CloseAsync(Claim claim)
    {
        var previousStatus = claim.Status;
        switch (claim.Status)
        {
            case ClaimStatus.Denied:
                break;
            case ClaimStatus.SettlementInProgress:
                var settlement = await _context.ClaimSettlements.FirstOrDefaultAsync(s => s.ClaimId == claim.Id);
                if (settlement is not { Status: SettlementStatus.Settled })
                {
                    return "Record the settlement before closing the claim.";
                }
                if (settlement.HeldBackAmount is > 0m && settlement.SecondPaidAt is null && settlement.HeldBackReleasedAt is null)
                {
                    return "The held-back amount is waiting for proof of repair: record the payment after the repair, or close without it once the invoice is overdue.";
                }
                break;
            default:
                return $"Cannot close claim: claim is in {claim.Status} status, expected Denied or SettlementInProgress.";
        }

        claim.Status = ClaimStatus.Closed;
        claim.ClosedAt = DateTime.UtcNow;
        await ClaimLedger.ReleaseReserveAsync(_context, claim, ClaimLedger.Today, null, "Claim closed");
        LogStatusChange(ActivityAction.ClaimClosed, claim, previousStatus);
        await _context.SaveChangesAsync();
        return null;
    }

    private void LogStatusChange(ActivityAction action, Claim claim, ClaimStatus previousStatus, string? reason = null) =>
        _activityLogger.Log(action, claim.Id, nameof(Claim), claim.Id, previousStatus.ToString(), claim.Status.ToString(), reason);
}

public record RecordSettlementRequest(decimal SettlementAmount, SettlementMethod Method, string? Reference, string? InternalNote);

public record SecondPaymentRequest(decimal? InvoiceTotal, decimal? ReceiptsTotal, decimal Amount, SettlementMethod Method, string? Reference, string? InternalNote);

public record CloseWithoutHeldBackRequest(string? Reason);

// What the assigned adjuster (or admin) sees.
public record SettlementDto(
    int Id,
    SettlementStatus Status,
    decimal ApprovedAmount,
    DecisionType? DecisionType,
    string? BasisEvaluationIds,
    decimal? SettlementAmount,
    SettlementMethod? Method,
    string? Reference,
    string? InternalNote,
    DateTime StartedAt,
    DateTime? RecordedAt,
    string? RecordedByName,
    HeldBackDto? HeldBack = null)
{
    public static SettlementDto From(ClaimSettlement s, string? recordedByName) => new(
        s.Id, s.Status, s.ApprovedAmount, s.DecisionType, s.BasisEvaluationIds, s.SettlementAmount, s.Method,
        s.Reference, s.InternalNote, s.StartedAt, s.RecordedAt, recordedByName, HeldBackDto.From(s));
}

// Home claims (LOB Phase 4c): the held-back amount and how it ended, for the adjuster.
public record HeldBackDto(decimal Amount, DateTime? ProofDueAt, decimal? InvoiceTotal, decimal? ReceiptsTotal,
    decimal? SecondPaymentAmount, SettlementMethod? SecondPaymentMethod, string? SecondPaymentReference, string? SecondPaymentNote,
    DateTime? SecondPaidAt, DateTime? ReleasedAt, string? ReleaseReason)
{
    public static HeldBackDto? From(ClaimSettlement s) => s.HeldBackAmount is not > 0m ? null : new(
        s.HeldBackAmount.Value, s.RecordedAt?.AddDays(ClaimSettlementService.ProofOfRepairDays), s.InvoiceTotal, s.ReceiptsTotal,
        s.SecondPaymentAmount, s.SecondPaymentMethod, s.SecondPaymentReference, s.SecondPaymentNote, s.SecondPaidAt,
        s.HeldBackReleasedAt, s.HeldBackReleaseReason);
}

// What the customer sees: no internal note, no approved-vs-settled comparison, no staff names. For a home
// claim also the amount held back until the repair, the proof due date and the payment after the repair
// (never the reasons).
public record CustomerSettlementDto(SettlementStatus Status, decimal? SettlementAmount, DateTime? SettledAt, string? Reference,
    CustomerHeldBackDto? HeldBack = null)
{
    public static CustomerSettlementDto From(ClaimSettlement s) => s.Status == SettlementStatus.Settled
        ? new(s.Status, s.SettlementAmount, s.RecordedAt, s.Reference, CustomerHeldBackDto.From(s))
        : new(s.Status, null, null, null, CustomerHeldBackDto.From(s));
}

public record CustomerHeldBackDto(decimal Amount, DateTime? ProofDueAt, decimal? SecondPaymentAmount, DateTime? SecondPaidAt,
    string? SecondPaymentReference, bool NotPaid)
{
    public static CustomerHeldBackDto? From(ClaimSettlement s) => s.HeldBackAmount is not > 0m ? null : new(
        s.HeldBackAmount.Value, s.RecordedAt?.AddDays(ClaimSettlementService.ProofOfRepairDays), s.SecondPaymentAmount,
        s.SecondPaidAt, s.SecondPaymentReference, s.HeldBackReleasedAt is not null);
}
