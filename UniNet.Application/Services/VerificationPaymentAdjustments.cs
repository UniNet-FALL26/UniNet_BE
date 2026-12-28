using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

internal static class VerificationPaymentAdjustments
{
    public const string ExcessRefund = "VERIFICATION_OVERPAYMENT";
    public const string ClosedRefund = "VERIFICATION_CLOSED_PAYMENT";
    public const string DuplicateRefund = "VERIFICATION_DUPLICATE_PAYMENT";
    public const string ClosedWithFunds = "CLOSED_PAYMENT_REFUND_REQUIRED";

    public static bool IsAdjustment(string reason) => reason is ExcessRefund or ClosedRefund or DuplicateRefund;
    public static decimal Received(Transaction payment) =>
        payment.PaidAmount ?? (payment.Status == PaymentStatus.Success ? payment.Amount : 0);
    public static bool Refundable(Transaction payment) => payment.Status == PaymentStatus.Success ||
        (payment.VerificationId.HasValue && payment.Status == PaymentStatus.Failed &&
         payment.PaidAmount > 0 && payment.FailureReason == ClosedWithFunds);

    // Called under the same serializable transaction as provider reconciliation.
    public static async Task ReserveAsync(UniNetDbContext db, Transaction payment, string reason, decimal target, DateTimeOffset now, CancellationToken ct)
    {
        if (target <= 0) return;
        var refunds = await db.RefundTransactions.Where(r => r.TransactionId == payment.Id).ToListAsync(ct);
        var balance = target - RefundReservations.Reserved(refunds);
        if (balance <= 0) return;
        db.RefundTransactions.Add(new RefundTransaction
        {
            Id = Guid.NewGuid(), TransactionId = payment.Id, Amount = balance,
            Reason = reason, PaymentProvider = payment.PaymentMethod ?? "Manual",
            RequestSource = RefundRequestSource.System, Approval = RefundApproval.Pending,
            Status = PaymentStatus.Pending, RequestedAt = now, CreatedAt = now, UpdatedAt = now
        });
    }
}
