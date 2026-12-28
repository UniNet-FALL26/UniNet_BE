using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

public enum FinanceTransactionType { Advertisement, ProjectVerification }
public sealed record RefundPaymentSource(Guid TransactionId, Guid RefundId, decimal RefundAmount,
    ProviderPaymentSource? PaymentSource, bool RequiresManualVerification, string? DiagnosticCode);
public sealed record RefundConfirmation(string PayingAccount, string BankReference, string? DestinationBankId = null,
    string? DestinationAccountNumber = null, decimal? TransferredAmount = null, string? SourceEvidenceReference = null);
public sealed record FinanceRefundRequest(Guid RequestKey, Guid TransactionId, decimal Amount, string Reason);
public sealed record FinancePayment(Guid Id, Guid AccountId, string Email, string? FullName, string PackageName, decimal Amount, PaymentStatus Status, string? PaymentMethod, string? PaymentRef, DateTimeOffset CreatedAt, decimal ReservedRefund, FinanceTransactionType? Type = null, Guid? VerificationId = null, Guid? CampaignId = null, short? AppliedCommissionRate = null, decimal? VerificationAssessorAmount = null, decimal? PaidAmount = null, string? DiagnosticCode = null)
{
    public decimal? RemainingAmount => PaidAmount.HasValue ? Math.Max(0, Amount - PaidAmount.Value) : null;
    public decimal? ExcessAmount => PaidAmount.HasValue ? Math.Max(0, PaidAmount.Value - Amount) : null;
}
public sealed record FinanceRefund(Guid Id, Guid TransactionId, decimal Amount, PaymentStatus Status, RefundApproval Approval, string Reason, Guid? RequestedByUserId, DateTimeOffset? RequestedAt, Guid? ReviewedByAccountId, DateTimeOffset? ReviewedAt, string? ReviewReason, string? RefundRef, string? FailureReason, FinanceTransactionType? Type = null, Guid? VerificationId = null, Guid? CampaignId = null, DateTimeOffset? CreatedAt = null, RefundRequestSource RequestSource = RefundRequestSource.LegacyUnknown);
public sealed record FinanceSummary(decimal PaymentsReceived, decimal RefundsPaid, decimal WithdrawalsPaid, decimal WalletIncome, decimal PendingWithdrawals, int RefundsAwaitingReview, decimal VerificationPlatformRevenue, decimal VerificationHeldAmount, decimal VerificationAssessorIncome);
public sealed record FinanceRecipient(Guid AccountId, string Email, string FullName);

public sealed partial class FinanceService
{
    public async Task<IReadOnlyList<FinanceRecipient>> RecipientsAsync(Guid actor, string? search, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.WalletCredit, ct);
        if (string.IsNullOrWhiteSpace(search) || search.Trim().Length < 3) return [];
        var text = Text(search, 255).ToLowerInvariant();
        return await db.Accounts.AsNoTracking().Where(a => a.Status == AccountStatus.Active && a.Role == AccountRole.Assessor &&
            (a.Email.ToLower().Contains(text) || a.Profile != null && a.Profile.FullName.ToLower().Contains(text)))
            .OrderBy(a => a.Email).Select(a => new FinanceRecipient(a.Id, a.Email, a.Profile == null ? "" : a.Profile.FullName)).Take(20).ToListAsync(ct);
    }
    public async Task<FinancePage<WalletEntry>> LedgerAsync(Guid actor, int page, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        page = Math.Clamp(page, 1, 1000000); var query = db.Set<WalletEntry>().AsNoTracking();
        return new(await query.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id).Skip((page - 1) * 30).Take(30).ToListAsync(ct), page, 30, await query.CountAsync(ct));
    }
    private static FinanceRefund Map(RefundTransaction r) => new(r.Id, r.TransactionId, r.Amount, r.Status, r.Approval, r.Reason, r.RequestedByUserId, r.RequestedAt, r.ReviewedByAccountId, r.ReviewedAt, r.ReviewReason, r.RefundRef, r.FailureReason, r.Transaction?.VerificationId != null ? FinanceTransactionType.ProjectVerification : r.Transaction?.AdvertisementTransaction != null ? FinanceTransactionType.Advertisement : null, r.Transaction?.VerificationId, r.Transaction?.AdvertisementTransaction?.CampaignId, r.CreatedAt, r.RequestSource);
    public Task<FinanceSummary> SummaryAsync(Guid actor, CancellationToken ct) => ReadFinanceSnapshot(async () => {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        var settled = AcceptedVerificationPayments().Where(t => t.VerificationAssessorAmount != null &&
            t.Verification!.FinalizedAt != null && (t.Verification.Status == ProjectVerificationStatus.Verified || t.Verification.Status == ProjectVerificationStatus.Failed));
        // Include actual partial/excess funds until refunded; only the service fee is settled.
        var verificationPayments = db.Transactions.Where(t => t.VerificationId != null);
        var heldGross = await Sum(verificationPayments.Select(t => t.PaidAmount ?? (t.Status == PaymentStatus.Success ? t.Amount : 0)), ct)
            - await Sum(settled.Select(t => t.Amount), ct);
        var heldRefunded = await Sum(db.RefundTransactions.Where(r => r.Status == PaymentStatus.Success &&
            r.Transaction.VerificationId != null).Select(r => r.Amount), ct);
        return new FinanceSummary(await Sum(db.Transactions.Select(t => t.PaidAmount ?? (t.Status == PaymentStatus.Success ? t.Amount : 0)), ct),
            await Sum(db.RefundTransactions.Where(t => t.Status == PaymentStatus.Success).Select(t => t.Amount), ct),
            await Sum(db.Set<WalletWithdrawal>().Where(t => t.State == WithdrawalState.Paid).Select(t => t.Amount), ct),
            await Sum(db.Set<WalletEntry>().Where(t => t.Amount > 0).Select(t => t.Amount), ct),
            await Sum(db.Set<WalletWithdrawal>().Where(t => t.State == WithdrawalState.Requested || t.State == WithdrawalState.Approved || t.State == WithdrawalState.Ordered).Select(t => t.Amount), ct),
            await db.RefundTransactions.CountAsync(t => t.Approval == RefundApproval.Pending, ct),
            await Sum(settled.Select(t => t.Amount - t.VerificationAssessorAmount!.Value), ct), heldGross - heldRefunded,
            await Sum(db.Set<WalletEntry>().Where(e => e.Amount > 0 && e.SourceReference.StartsWith(VerificationCommission.WalletReferencePrefix)).Select(e => e.Amount), ct));
    }, ct);
    public async Task<FinancePage<FinancePayment>> PaymentsAsync(Guid actor, int page, CancellationToken ct, FinanceTransactionType? type = null)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        page = Math.Clamp(page, 1, 1000000);
        var query = FilterPayments(db.Transactions.AsNoTracking(), type);
        var rows = await query.Include(t => t.AdvertisementTransaction).Include(t => t.User).ThenInclude(p => p.Account).Include(t => t.Package).Include(t => t.RefundTransactions)
            .OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Skip((page - 1) * 30).Take(30).AsSplitQuery().ToListAsync(ct);
        return new(rows.Select(t => new FinancePayment(t.Id, t.User.AccountId, t.User.Account.Email, t.User.FullName, t.Package.Name, t.Amount, t.Status, t.PaymentMethod, t.PaymentRef, t.CreatedAt, RefundReservations.Reserved(t.RefundTransactions), t.VerificationId != null ? FinanceTransactionType.ProjectVerification : t.AdvertisementTransaction != null ? FinanceTransactionType.Advertisement : null, t.VerificationId, t.AdvertisementTransaction?.CampaignId, t.AppliedCommissionRate, t.VerificationAssessorAmount, t.PaidAmount, t.FailureReason)).ToArray(), page, 30, await query.CountAsync(ct));
    }
    public async Task<FinancePage<FinanceRefund>> RefundsAsync(Guid actor, int page, CancellationToken ct, FinanceTransactionType? type = null, RefundApproval? approval = null, PaymentStatus? status = null)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        page = Math.Clamp(page, 1, 1000000);

        // Compose provider-translatable filters outside the expression tree.
        var payments = FilterPayments(db.Transactions, type);
        var query = db.RefundTransactions.AsNoTracking().Where(r => payments.Any(t => t.Id == r.TransactionId));
        if (approval.HasValue) query = query.Where(r => r.Approval == approval.Value);
        if (status.HasValue) query = query.Where(r => r.Status == status.Value);
        var rows = await query.Include(r => r.Transaction).ThenInclude(t => t.AdvertisementTransaction)
            .OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Skip((page - 1) * 30).Take(30).ToListAsync(ct);
        return new(rows.Select(Map).ToArray(), page, 30, await query.CountAsync(ct));
    }
    private static IQueryable<Transaction> FilterPayments(IQueryable<Transaction> query, FinanceTransactionType? type) => type switch
    {
        null => query,
        FinanceTransactionType.Advertisement => query.Where(t => t.AdvertisementTransaction != null),
        FinanceTransactionType.ProjectVerification => query.Where(t => t.VerificationId != null),
        _ => throw Error("INVALID_TRANSACTION_TYPE", "Invalid transaction type.", 400)
    };

    public async Task<RefundPaymentSource> GetRefundPaymentSourceAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.PayoutConfirm, ct);
        var row = await db.RefundTransactions.AsNoTracking().Include(r => r.Transaction)
            .SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw Error("NOT_FOUND", "Refund not found.", 404);
        if (row.Status != PaymentStatus.Pending || !VerificationPaymentAdjustments.Refundable(row.Transaction))
            throw Error("INVALID_STATE", "Only pending refunds of confirmed received funds may be inspected.");
        return await LookupSourceAsync(row, ct);
    }

    private async Task<RefundPaymentSource> LookupSourceAsync(RefundTransaction row, CancellationToken ct)
    {
        var t = row.Transaction;
        RefundPaymentSource Unknown(string code) => new(t.Id, row.Id, row.Amount, null, true, code);
        if (paymentProvider == null || t.PaymentMethod != paymentProvider.Name || string.IsNullOrEmpty(t.ProviderOrderCode))
            return Unknown("PAYMENT_SOURCE_UNAVAILABLE");
        ProviderPaymentResult result;
        try { result = await paymentProvider.GetPaymentStatusAsync(t.ProviderOrderCode, ct); }
        catch (PaymentProviderException) { return Unknown("PAYMENT_SOURCE_UNAVAILABLE"); }
        var received = VerificationPaymentAdjustments.Received(t);
        if (result.Status != t.Status || result.OrderCode != t.ProviderOrderCode ||
            result.PaymentLinkId != t.ProviderPaymentLinkId || result.Currency != "VND" ||
            result.AmountVnd != t.Amount || result.AmountPaidVnd != received)
            return Unknown("PAYMENT_SOURCE_MISMATCH");
        if (result.Sources is not { Count: > 0 } sources || sources.Sum(s => s.Amount) != received ||
            sources.Any(s => s.Amount <= 0 || string.IsNullOrWhiteSpace(s.Reference) || string.IsNullOrWhiteSpace(s.BankId) ||
                string.IsNullOrWhiteSpace(s.AccountNumber)) ||
            sources.Select(s => s.Reference).Distinct().Count() != sources.Count ||
            (!string.IsNullOrWhiteSpace(t.PaymentRef) && !sources.Any(s => s.Reference == t.PaymentRef)))
            return Unknown("PAYMENT_SOURCE_INCOMPLETE");
        // Multiple transfers may be combined only when the verified original account is identical.
        if ((!t.VerificationId.HasValue && sources.Count > 1) ||
            sources.Any(s => s.BankId != sources[0].BankId || s.AccountNumber != sources[0].AccountNumber))
            return Unknown("PAYMENT_SOURCE_MULTIPLE");
        return new(t.Id, row.Id, row.Amount, sources[0] with { Amount = received }, false, null);
    }

    public async Task<FinanceRefund> CreateRefundAsync(Guid actor, FinanceRefundRequest request, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.RefundCreate, ct);
        Amount(request.Amount); var reason = Text(request.Reason, 2000);
        if (request.RequestKey == Guid.Empty) throw Error("INVALID_REQUEST_KEY", "A request key is required.", 400);
        return await Mutate(request.TransactionId, async () => {
            var actorProfile = await db.UserProfiles.Where(p => p.AccountId == actor).Select(p => p.Id).SingleAsync(ct);
            var old = await db.RefundTransactions.SingleOrDefaultAsync(r => r.RequestKey == request.RequestKey, ct);
            if (old != null)
            {
                if (old.RequestedByUserId != actorProfile || old.TransactionId != request.TransactionId || old.Amount != request.Amount || old.Reason != reason) throw Error("IDEMPOTENCY_CONFLICT", "Refund request key has a different payload.");
                return Map(old);
            }
            var payment = await db.Transactions.Include(t => t.RefundTransactions).Include(t => t.AdvertisementTransaction).ThenInclude(a => a!.Campaign).Include(t => t.Verification).SingleOrDefaultAsync(t => t.Id == request.TransactionId, ct) ?? throw Error("NOT_FOUND", "Payment not found.", 404);
            if (!VerificationPaymentAdjustments.Refundable(payment) || request.Amount > VerificationPaymentAdjustments.Received(payment) - RefundReservations.Reserved(payment.RefundTransactions)) throw Error("INVALID_REFUND_AMOUNT", "Refund exceeds the unreserved confirmed funds.");
            if (payment.Verification is { BookingStatus: VerificationBookingStatus.Confirmed } &&
                payment.FailureReason == null) throw Error("VERIFICATION_ACTIVE", "Cancel the verification before refunding an accepted payment.");
            if (payment.AdvertisementTransaction?.Campaign.StartedAt != null)
                throw Error("CAMPAIGN_ALREADY_STARTED", "A campaign that has started cannot be refunded.");
            var now = DateTimeOffset.UtcNow;
            var row = new RefundTransaction { Id = Guid.NewGuid(), RequestKey = request.RequestKey, TransactionId = payment.Id, Amount = request.Amount, Reason = reason, PaymentProvider = payment.PaymentMethod ?? "Manual", Approval = RefundApproval.Pending,
                Status = PaymentStatus.Pending, RequestSource = RefundRequestSource.Admin, RequestedByUserId = actorProfile, RequestedAt = now, CreatedAt = now, UpdatedAt = now };
            db.Add(row); row.Transaction = payment; payment.UpdatedAt = now; return Map(row);
        }, ct);
    }
    public async Task<FinanceRefund> ReviewRefundAsync(Guid actor, Guid id, FinanceReviewRequest request, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.RefundReview, ct); var reason = Text(request.Reason, 2000);
        var paymentId = await db.RefundTransactions.Where(r => r.Id == id).Select(r => (Guid?)r.TransactionId).SingleOrDefaultAsync(ct) ?? throw Error("NOT_FOUND", "Refund not found.", 404);
        return await Mutate(paymentId, async () => {
            var row = await db.RefundTransactions.Include(r => r.Transaction).ThenInclude(t => t.AdvertisementTransaction).ThenInclude(a => a!.Campaign).SingleAsync(r => r.Id == id, ct);
            var creator = await db.UserProfiles.Where(p => p.Id == row.RequestedByUserId).Select(p => (Guid?)p.AccountId).SingleOrDefaultAsync(ct);
            if (creator == actor) throw Error("SECOND_REVIEWER_REQUIRED", "Another authorized staff member must review this refund.", 403);
            if (row.Approval != RefundApproval.Pending || row.Status != PaymentStatus.Pending || row.DispatchStartedAt != null) throw Error("INVALID_STATE", "Refund cannot be reviewed in its current state.");
            if (!request.Approve && (row.Reason == VerificationDeadlineTasks.AssessorCancellation ||
                (row.RequestSource == RefundRequestSource.System && VerificationPaymentAdjustments.IsAdjustment(row.Reason))))
                throw Error("MANDATORY_REFUND", "Confirmed funds must be refunded; resolve any evidence issues instead of rejecting.");
            row.Approval = request.Approve ? RefundApproval.Approved : RefundApproval.Rejected;
            if (!request.Approve) row.Status = PaymentStatus.Failed;
            row.ReviewedByAccountId = actor; row.ReviewedAt = DateTimeOffset.UtcNow; row.ReviewReason = reason; row.UpdatedAt = row.ReviewedAt.Value; row.Transaction.UpdatedAt = row.UpdatedAt;
            return Map(row);
        }, ct);
    }
    public Task<FinanceRefund> ConfirmRefundAsync(Guid actor, Guid id, PayoutConfirmation request, CancellationToken ct)
        => ConfirmVerifiedRefundAsync(actor, id, new RefundConfirmation(request.PayingAccount, request.BankReference), ct);

    public async Task<FinanceRefund> ConfirmVerifiedRefundAsync(Guid actor, Guid id, RefundConfirmation request, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.PayoutConfirm, ct);
        var paying = Text(request.PayingAccount).ToUpperInvariant(); var reference = Text(request.BankReference).ToUpperInvariant();
        var paymentId = await db.RefundTransactions.Where(r => r.Id == id).Select(r => (Guid?)r.TransactionId).SingleOrDefaultAsync(ct) ?? throw Error("NOT_FOUND", "Refund not found.", 404);
        return await Mutate(paymentId, async () => {
            var row = await db.RefundTransactions.Include(r => r.Transaction).ThenInclude(t => t.AdvertisementTransaction).ThenInclude(a => a!.Campaign).SingleAsync(r => r.Id == id, ct);
            if (string.Equals(row.Transaction.PaymentMethod, "PayOS", StringComparison.OrdinalIgnoreCase))
                paying = "UNINET-MB"; // platform payout alias; never persist the customer's bank account
            if (row.Status == PaymentStatus.Success && row.ManualPayingAccount == paying && row.ManualBankReference == reference) return Map(row);
            if (row.Approval is not (RefundApproval.Approved or RefundApproval.NotRequired) || row.Status != PaymentStatus.Pending || row.DispatchStartedAt != null || !VerificationPaymentAdjustments.Refundable(row.Transaction))
                throw Error("INVALID_STATE", "Only an approved, undispatched manual refund may be confirmed.");
            if (row.Transaction.AdvertisementTransaction?.Campaign.StartedAt != null)
                throw Error("CAMPAIGN_ALREADY_STARTED", "A campaign that has started cannot be refunded.");
            // For PayOS, the staff member attests the actual outgoing payment details; compare to the live original source.
            if (string.Equals(row.Transaction.PaymentMethod, "PayOS", StringComparison.OrdinalIgnoreCase))
            {
                var source = await LookupSourceAsync(row, ct);
                if (request.TransferredAmount != row.Amount) throw Error("REFUND_TRANSFER_MISMATCH", "Refund amount does not match the outgoing transfer.", 400);
                if (source.PaymentSource == null)
                {
                    if (source.DiagnosticCode is "PAYMENT_SOURCE_MISMATCH" or "PAYMENT_SOURCE_MULTIPLE" || row.ReviewedByAccountId == null ||
                        row.ReviewedByAccountId == actor || string.IsNullOrWhiteSpace(request.SourceEvidenceReference) ||
                        string.IsNullOrWhiteSpace(request.DestinationBankId) || string.IsNullOrWhiteSpace(request.DestinationAccountNumber))
                        throw Error("REFUND_SOURCE_UNVERIFIED", "Original bank statement must be independently reviewed before manual confirmation.");
                    // Independent staff attest the original and outgoing bank statements; only the reference is retained.
                    var evidence = Text(request.SourceEvidenceReference, 120);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(evidence, @"^[A-Za-z0-9_-]+$"))
                        throw Error("INVALID_SOURCE_REFERENCE", "Use a bank statement reference, not account information.", 400);
                    var audit = $" | SOURCE_STATEMENT_REF:{evidence}";
                    row.ReviewReason = (row.ReviewReason ?? "");
                    if (row.ReviewReason.Length + audit.Length > 2000)
                        throw Error("INVALID_INPUT", "Review reason exceeds audit length limit.", 400);
                    row.ReviewReason += audit;
                }
                else

                if (source.PaymentSource.BankId != request.DestinationBankId?.Trim() ||
                    source.PaymentSource.AccountNumber != request.DestinationAccountNumber?.Trim())
                    throw Error("REFUND_DESTINATION_MISMATCH", "Outgoing transfer destination must match the original payment source.", 400);
            }
            // Manual-only provider: a real transfer must already have happened outside this application.
            if (await db.RefundTransactions.AnyAsync(r => r.ManualBankReference == reference && (r.ManualPayingAccount == paying || paying == "UNINET-MB"), ct) || await db.Set<WalletWithdrawal>().AnyAsync(w => w.PayingAccount == paying && w.BankReference == reference, ct))
                throw Error("DUPLICATE_TRANSFER", "Bank evidence already records a transfer.");
            row.ManualPayingAccount = paying; row.ManualBankReference = reference; row.RefundRef = reference; row.ConfirmedByAccountId = actor;
            row.Status = PaymentStatus.Success; row.CompletedAt = DateTimeOffset.UtcNow; row.UpdatedAt = row.CompletedAt; row.FailureReason = null; row.NextReconciliationAt = null; row.Transaction.UpdatedAt = row.UpdatedAt;
            var campaign = row.Transaction.AdvertisementTransaction?.Campaign;
            if (campaign != null && row.Amount + await db.RefundTransactions.Where(r => r.TransactionId == row.TransactionId && r.Id != row.Id && r.Status == PaymentStatus.Success).SumAsync(r => r.Amount, ct) >= row.Transaction.Amount)
            {
                campaign.Status = AdCampaignStatus.Refunded;
                campaign.UpdatedAt = row.UpdatedAt;
            }
            return Map(row);
        }, ct);
    }
}
