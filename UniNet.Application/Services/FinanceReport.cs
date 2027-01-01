using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

public sealed record FinanceReportSheet(string Name, string[] Headers, IReadOnlyList<object?[]> Rows);

public sealed partial class FinanceService
{
    private const int MaxReportRows = 50000;
    private static string DateVi(DateTimeOffset? date) => date?.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm:ss") ?? "";
    private static string PaymentVi(PaymentStatus status) => status switch
    {
        PaymentStatus.Success => "Thành công", PaymentStatus.Pending => "Đang xử lý", PaymentStatus.Failed => "Thất bại", _ => "Không xác định"
    };
    private static string ApprovalVi(RefundApproval status) => status switch
    {
        RefundApproval.NotRequired => "Không cần duyệt", RefundApproval.Pending => "Chờ duyệt", RefundApproval.Approved => "Đã duyệt",
        RefundApproval.Rejected => "Từ chối", _ => "Không xác định"
    };
    private static string WithdrawalVi(WithdrawalState status) => status switch
    {
        WithdrawalState.Requested => "Chờ duyệt", WithdrawalState.Approved => "Đã duyệt", WithdrawalState.Ordered => "Chờ xác nhận chuyển khoản",
        WithdrawalState.Paid => "Đã chi trả", WithdrawalState.Rejected => "Từ chối", WithdrawalState.Cancelled => "Đã hủy", _ => "Không xác định"
    };
    private static string TypeVi(bool verification, bool advertisement) => verification ? "Thẩm định dự án" : advertisement ? "Quảng cáo" : "Dữ liệu cũ";
    private static string RefundReasonVi(string reason) => reason switch
    {
        VerificationPaymentAdjustments.ExcessRefund => "Hoàn tiền chuyển dư; không hủy thẩm định",
        VerificationPaymentAdjustments.ClosedRefund => "Hoàn tiền thực nhận của giao dịch đã đóng",
        VerificationPaymentAdjustments.DuplicateRefund => "Hoàn khoản thanh toán trùng",
        _ => reason
    };
    private static decimal Received(Transaction t) => t.PaidAmount ?? (t.Status == PaymentStatus.Success ? t.Amount : 0);
    private static async Task<List<T>> ReportRows<T>(IQueryable<T> query, CancellationToken ct)
    {
        var rows = await query.Take(MaxReportRows + 1).ToListAsync(ct);
        if (rows.Count > MaxReportRows) throw Error("REPORT_TOO_LARGE", "Báo cáo vượt quá 50.000 dòng mỗi nhóm. Vui lòng chọn khoảng thời gian ngắn hơn.", 400);
        return rows;
    }

    public Task<IReadOnlyList<FinanceReportSheet>> ExportReportAsync(Guid actor, DateOnly? fromDate, DateOnly? toDate,
        FinanceTransactionType? type, CancellationToken ct = default) => ReadFinanceSnapshot<IReadOnlyList<FinanceReportSheet>>(async () =>
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceExport, ct);
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        if (fromDate.HasValue != toDate.HasValue || fromDate > toDate || toDate == DateOnly.MaxValue)
            throw Error("INVALID_REPORT_PERIOD", "Vui lòng chọn ngày bắt đầu và kết thúc hợp lệ.", 400);
        var now = DateTimeOffset.UtcNow;
        var zone = TimeSpan.FromHours(7);
        DateTimeOffset? start = fromDate.HasValue ? new DateTimeOffset(fromDate.Value.ToDateTime(TimeOnly.MinValue), zone).ToUniversalTime() : null;
        DateTimeOffset? end = toDate.HasValue ? new DateTimeOffset(toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), zone).ToUniversalTime() : null;
        bool InPeriod(DateTimeOffset? date) => date.HasValue && (!start.HasValue || date >= start && date < end);
        bool allTime = !start.HasValue;

        var basePayments = FilterPayments(db.Transactions.AsNoTracking(), type);
        var paymentsQuery = basePayments;
        var refundsQuery = db.RefundTransactions.AsNoTracking().Where(r => basePayments.Any(t => t.Id == r.TransactionId));
        var withdrawalsQuery = db.Set<WalletWithdrawal>().AsNoTracking().Where(w => type == null);
        var ledgerQuery = db.Set<WalletEntry>().AsNoTracking();
        if (type == FinanceTransactionType.Advertisement) ledgerQuery = ledgerQuery.Where(e => false);
        if (type == FinanceTransactionType.ProjectVerification)
            ledgerQuery = ledgerQuery.Where(e => e.SourceReference.StartsWith(VerificationCommission.WalletReferencePrefix));
        if (!allTime && db.Database.IsNpgsql())
        {
            paymentsQuery = paymentsQuery.Where(t => (t.CreatedAt >= start && t.CreatedAt < end) || (t.PaidAt >= start && t.PaidAt < end) ||
                (t.Verification != null && t.Verification.FinalizedAt >= start && t.Verification.FinalizedAt < end));
            refundsQuery = refundsQuery.Where(r => (r.CreatedAt >= start && r.CreatedAt < end) || (r.CompletedAt >= start && r.CompletedAt < end));
            withdrawalsQuery = withdrawalsQuery.Where(w => (w.CreatedAt >= start && w.CreatedAt < end) || (w.ConfirmedAt >= start && w.ConfirmedAt < end));
            ledgerQuery = ledgerQuery.Where(e => e.CreatedAt >= start && e.CreatedAt < end);
        }

        var payments = await ReportRows(paymentsQuery.Include(t => t.User).Include(t => t.Package)
            .Include(t => t.Verification).ThenInclude(v => v!.Project)
            .Include(t => t.Verification).ThenInclude(v => v!.FinalizedByUser)
            .Include(t => t.AdvertisementTransaction).ThenInclude(a => a!.Campaign).Include(t => t.RefundTransactions)
            .AsSplitQuery().OrderBy(t => t.Id), ct);
        var refunds = await ReportRows(refundsQuery.Include(r => r.Transaction).ThenInclude(t => t.AdvertisementTransaction)
            .OrderBy(r => r.Id), ct);
        var withdrawals = await ReportRows(withdrawalsQuery.OrderBy(w => w.Id), ct);
        var ledger = await ReportRows(ledgerQuery.OrderBy(e => e.Id), ct);
        // Keep the portable path equivalent for SQLite tests.
        if (!allTime)
        {
            payments = payments.Where(t => InPeriod(t.CreatedAt) || InPeriod(t.PaidAt) || InPeriod(t.Verification?.FinalizedAt)).ToList();
            refunds = refunds.Where(r => InPeriod(r.CreatedAt) || InPeriod(r.CompletedAt)).ToList();
            withdrawals = withdrawals.Where(w => InPeriod(w.CreatedAt) || InPeriod(w.ConfirmedAt)).ToList();
            ledger = ledger.Where(e => InPeriod(e.CreatedAt)).ToList();
        }
        // Use the same settled eligibility predicate as the dashboard, never the current commission rate.
        var accepted = await ReportRows(AcceptedVerificationPayments().Where(t => paymentsQuery.Any(p => p.Id == t.Id))
            .Select(t => t.Id).OrderBy(id => id), ct);
        var acceptedIds = accepted.ToHashSet();
        bool Settled(Transaction t) => acceptedIds.Contains(t.Id) && t.VerificationAssessorAmount.HasValue && t.Verification?.FinalizedAt != null &&
            t.Verification.Status is ProjectVerificationStatus.Verified or ProjectVerificationStatus.Failed;
        var settled = payments.Where(t => Settled(t) && (allTime || InPeriod(t.Verification!.FinalizedAt))).ToArray();
        var received = payments.Where(t => allTime || InPeriod(t.PaidAt)).ToArray();
        var refunded = refunds.Where(r => r.Status == PaymentStatus.Success && (allTime || InPeriod(r.CompletedAt))).ToArray();
        var paidWithdrawals = withdrawals.Where(w => w.State == WithdrawalState.Paid && (allTime || InPeriod(w.ConfirmedAt))).ToArray();
        var snapshot = await SummaryAsync(actor, ct);
        var pendingCandidates = AcceptedVerificationPayments().Where(t => t.VerificationAssessorAmount != null &&
            t.Verification!.Status == ProjectVerificationStatus.Pending && t.Verification.FinalizedAt == null &&
            t.Verification.Assignments.Any(a => (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue) &&
                a.ReplacedAt == null && EF.Property<Guid?>(a, "ReplacedById") == null && a.Report == null) &&
            !db.Transactions.Any(other => other.Id != t.Id && other.VerificationId == t.VerificationId &&
                other.Status == PaymentStatus.Success && other.FailureReason == null && other.PackageId == t.PackageId &&
                other.UserId == t.UserId && other.VerificationReservationId == t.VerificationReservationId &&
                !other.RefundTransactions.Any(r => (r.Status == PaymentStatus.Pending || r.Status == PaymentStatus.Success) &&
                    !(r.RequestSource == RefundRequestSource.System && r.Reason == VerificationPaymentAdjustments.ExcessRefund))));
        var pendingIncome = await Sum(pendingCandidates.Select(t => t.VerificationAssessorAmount!.Value), ct);
        var accountIds = withdrawals.Select(w => w.AccountId).Concat(ledger.Select(e => e.AccountId)).Distinct().ToArray();
        var accountNames = await db.UserProfiles.AsNoTracking().Where(p => accountIds.Contains(p.AccountId))
            .Select(p => new { p.AccountId, p.FullName }).ToDictionaryAsync(p => p.AccountId, p => p.FullName, ct);
        string Name(Guid id) => accountNames.GetValueOrDefault(id) ?? "Không xác định";

        var overview = new List<object?[]>
        {
            new object?[] { "Thời điểm xuất (UTC+7)", DateVi(now), " " },
            new object?[] { "Kỳ báo cáo", allTime ? "Toàn bộ thời gian" : $"{fromDate:dd/MM/yyyy} – {toDate:dd/MM/yyyy}", "Ngày kết thúc được tính trọn ngày" },
            new object?[] { "Loại giao dịch", type == null ? "Tất cả" : TypeVi(type == FinanceTransactionType.ProjectVerification, type == FinanceTransactionType.Advertisement), "" },
            new object?[] { "Tổng tiền thực nhận theo kỳ (VND)", received.Sum(Received), "PaidAmount lũy kế theo PaidAt; không phải lịch sử từng lần chuyển khoản" },
            new object?[] { "Tiền thực nhận quảng cáo", received.Where(t => t.AdvertisementTransaction != null).Sum(Received), "" },
            new object?[] { "Tiền thực nhận thẩm định", received.Where(t => t.VerificationId != null).Sum(Received), "" },
            new object?[] { "Tiền thực nhận dữ liệu cũ", received.Where(t => t.VerificationId == null && t.AdvertisementTransaction == null).Sum(Received), "" },
            new object?[] { "Tiền hoàn trả thành công theo kỳ", refunded.Sum(r => r.Amount), "Theo thời điểm hoàn tất" },
            new object?[] { "Phần nền tảng từ thẩm định đã quyết toán theo kỳ", settled.Sum(t => t.Amount - t.VerificationAssessorAmount!.Value), "Theo ngày hoàn tất thẩm định" },
            new object?[] { "Thu nhập ví từ thẩm định theo kỳ", ledger.Where(e => e.Amount > 0 && e.SourceReference.StartsWith(VerificationCommission.WalletReferencePrefix)).Sum(e => e.Amount), "Không phải tiền đã chuyển ra ngân hàng" },
            new object?[] { "Tổng ghi có ví theo kỳ", type == FinanceTransactionType.Advertisement ? null : ledger.Where(e => e.Amount > 0).Sum(e => e.Amount), "Theo phạm vi lọc; gồm cả hoa hồng nếu có" },
            new object?[] { "Tiền rút đã chi theo kỳ", type == null ? paidWithdrawals.Sum(w => w.Amount) : null, "Chỉ có ở báo cáo tất cả vì khoản rút không phân loại nguồn" },
            new object?[] { "Số giao dịch trong kỳ thiếu ngày thanh toán", payments.Count(t => Received(t) > 0 && t.PaidAt == null), "Không tự suy diễn ngày thực nhận" },
            new object?[] { "Lưu ý về doanh thu quảng cáo", "Chưa xác định riêng doanh thu ghi nhận", "Tiền thực nhận quảng cáo không mặc nhiên là doanh thu kế toán" },
            new object?[] { "Số dư hiện tại – toàn hệ thống", "", "Chụp lúc xuất, không phải số dư cuối kỳ lịch sử; không áp dụng bộ lọc loại giao dịch" },
            new object?[] { "Phí thẩm định đang tạm giữ hiện tại", snapshot.VerificationHeldAmount, "" },
            new object?[] { "Thu nhập thẩm định viên tạm tính hiện tại", pendingIncome, "Chưa ghi có ví" },
            new object?[] { "Tiền đang chờ rút hiện tại", snapshot.PendingWithdrawals, "" },
            new object?[] { "Số yêu cầu hoàn tiền chờ duyệt hiện tại", snapshot.RefundsAwaitingReview, "" },
            new object?[] { "Lưu ý đối soát", "Số tiền theo giao dịch, không phải sao kê ngân hàng", "Thanh toán nhiều lần qua nhiều kỳ không thể tách chính xác chỉ từ PaidAmount/PaidAt. Các trạng thái chi tiết là trạng thái lúc xuất." }
        };

        var paymentRows = payments.OrderBy(t => t.CreatedAt).Select(t => new object?[]
        {
            t.User.FullName, TypeVi(t.VerificationId != null, t.AdvertisementTransaction != null), t.Package.Name,
            t.Verification?.Project.Title ?? t.AdvertisementTransaction?.Campaign.Title, t.Amount, Received(t),
            Math.Max(0,t.Amount-Received(t)), Math.Max(0,Received(t)-t.Amount),
            t.RefundTransactions.Where(r => r.Status == PaymentStatus.Success).Sum(r => r.Amount),
            t.PaymentMethod, PaymentVi(t.Status), DateVi(t.CreatedAt), DateVi(t.PaidAt)
        }).ToArray();
        var commissionRows = payments.Where(t => t.VerificationId != null).OrderBy(t => t.CreatedAt).Select(t => new object?[]
        {
            t.Verification?.Project.Title, t.Verification?.ProjectVersion, t.Verification?.FinalizedByUser?.FullName,
            t.Amount, Received(t), t.AppliedCommissionRate, t.VerificationAssessorAmount,
            t.VerificationAssessorAmount.HasValue ? t.Amount - t.VerificationAssessorAmount : null,
            Settled(t) ? "Đã quyết toán" : acceptedIds.Contains(t.Id) && t.Verification?.FinalizedAt == null ? "Chưa quyết toán (dự kiến)" : "Chưa đủ điều kiện quyết toán",
            DateVi(t.Verification?.FinalizedAt)
        }).ToArray();
        var refundRows = refunds.OrderBy(r => r.CreatedAt).Select(r => new object?[]
        {
            TypeVi(r.Transaction.VerificationId != null,r.Transaction.AdvertisementTransaction != null),
            r.Amount, RefundReasonVi(r.Reason), ApprovalVi(r.Approval), PaymentVi(r.Status),
            DateVi(r.CreatedAt), DateVi(r.ReviewedAt), r.Status == PaymentStatus.Success ? DateVi(r.CompletedAt) : ""
        }).ToArray();
        var withdrawalRows = withdrawals.OrderBy(w => w.CreatedAt).Select(w => new object?[]
        {
            Name(w.AccountId), w.Amount, WithdrawalVi(w.State), w.BankName,
            DateVi(w.CreatedAt), DateVi(w.ReviewedAt), DateVi(w.ConfirmedAt), w.RejectionReason ?? w.ReviewReason
        }).ToArray();
        var ledgerRows = ledger.OrderBy(e => e.CreatedAt).Select(e => new object?[]
        { Name(e.AccountId), e.Amount,
            e.SourceReference.StartsWith(VerificationCommission.WalletReferencePrefix, StringComparison.OrdinalIgnoreCase) ? "Hoa hồng thẩm định" :
            e.WithdrawalId.HasValue || e.SourceReference.StartsWith("withdrawal:", StringComparison.OrdinalIgnoreCase) ? "Rút tiền" : "Ghi nhận ví",
            e.Reason, DateVi(e.CreatedAt) }).ToArray();
        return new FinanceReportSheet[]
        {
            new("Tổng quan", ["Chỉ số", "Giá trị (VND nếu là tiền)", "Ghi chú"], overview),
            new("Giao dịch thanh toán", ["Người thanh toán","Loại","Gói","Dự án hoặc chiến dịch","Phải trả","Thực nhận","Thiếu","Thừa","Đã hoàn (lũy kế)","Phương thức","Trạng thái","Ngày tạo","Ngày thanh toán"],paymentRows),
            new("Phân chia thẩm định", ["Dự án","Phiên bản","Người hoàn tất","Phí","Thực nhận","Tỷ lệ thẩm định viên (%)","Phần thẩm định viên","Phần nền tảng","Trạng thái quyết toán","Ngày hoàn tất"],commissionRows),
            new("Hoàn tiền", ["Loại","Số tiền","Lý do","Duyệt","Trạng thái","Ngày tạo","Ngày duyệt","Ngày hoàn tất"],refundRows),
            new("Rút tiền", ["Thẩm định viên","Số tiền","Trạng thái","Ngân hàng","Ngày tạo","Ngày duyệt","Ngày chi trả","Ghi chú"],withdrawalRows),
            new("Biến động ví", ["Thẩm định viên","Số tiền (+/-)","Nguồn","Lý do","Thời điểm"],ledgerRows)
        };
    }, ct);
}
