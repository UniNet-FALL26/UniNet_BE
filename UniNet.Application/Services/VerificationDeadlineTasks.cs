using System.Data;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class VerificationDeadlineTasks(UniNetDbContext db, ILogger<VerificationDeadlineTasks>? logger = null)
{
    public VerificationDeadlineTasks(UniNetDbContext db, Microsoft.Extensions.Configuration.IConfiguration configuration,
        ILogger<VerificationDeadlineTasks>? logger = null) : this(db, logger) { }

    public const string AssignmentTimeout = "SYSTEM_TIMEOUT:ASSIGNMENT";
    public const string ReplacementTimeout = "SYSTEM_TIMEOUT:REPLACEMENT";
    public const string AssessorCancellation = "ASSESSOR_CANCELLED_NO_REPLACEMENT";

    public async Task RefundTimeoutsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var assignmentCutoff = now.AddHours(-24);
        var replacementCutoff = now.AddHours(-48);
        var ids = await db.ProjectVerifications.AsNoTracking().Where(v =>
            (v.Status == ProjectVerificationStatus.Pending && v.FinalizedAt == null &&
                ((!v.Assignments.Any(a => a.Status != VerificationAssignmentStatus.Cancelled) &&
                  v.BookingStatus == VerificationBookingStatus.Confirmed &&
                  (v.Assignments.Any(a => a.CancelledReason != null && a.ReplacedBy == null &&
                      (a.UpdatedAt <= assignmentCutoff || v.ScheduledStartAt <= now)) ||
                   (!v.Assignments.Any(a => a.CancelledReason != null && a.ReplacedBy == null) && v.AssignmentEligibleAt <= assignmentCutoff)))  ||
                 v.Assignments.Any(old => old.ReplacedBy != null && old.CancelledReason == null && old.ReplacedBy.AssignedAt <= replacementCutoff &&
                     (old.ReplacedBy.Status == VerificationAssignmentStatus.Assigned || old.ReplacedBy.Status == VerificationAssignmentStatus.Overdue) && old.ReplacedBy.Report == null))) ||
            (v.Status == ProjectVerificationStatus.Cancelled &&
                (v.CancellationReason == AssignmentTimeout || v.CancellationReason == ReplacementTimeout || v.CancellationReason == AssessorCancellation) &&
                v.Transactions.Any(p => p.Status == PaymentStatus.Success &&
                    !p.RefundTransactions.Any(r => !(r.RequestSource == RefundRequestSource.System && r.Reason == VerificationPaymentAdjustments.ExcessRefund)))))
            .OrderBy(v => v.UpdatedAt).Select(v => v.Id).Take(100).ToListAsync(ct);
        foreach (var id in ids) await RefundTimeoutAsync(id, now, ct);
    }

    public async Task RefundTimeoutAsync(Guid id, DateTimeOffset now, CancellationToken ct, Guid? adminAccountId = null)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var v = await db.ProjectVerifications.Include(v => v.Assignments).ThenInclude(a => a.Report)
            .Include(v => v.Assignments).ThenInclude(a => a.ReplacedBy)
            .Include(v => v.Transactions).ThenInclude(p => p.RefundTransactions)
            .AsSplitQuery().SingleOrDefaultAsync(v => v.Id == id, ct) ?? throw new ProjectVerificationException("VERIFICATION_NOT_FOUND", "Verification not found.", 404);
        if (adminAccountId.HasValue)
        {
            await NotificationPermissionPolicy.RequireAsync(db, adminAccountId.Value, NotificationPermissionPolicy.EvidenceReview, ct);
            if (!await db.Accounts.AnyAsync(a => a.Id == adminAccountId && a.Role == AccountRole.Admin && a.Status == AccountStatus.Active, ct))
                throw new ProjectVerificationException("FORBIDDEN", "Admin access required.", 403);
            if (v.Status == ProjectVerificationStatus.Cancelled && v.CancellationReason == AssessorCancellation) return;
            if (v.Status != ProjectVerificationStatus.Pending || v.FinalizedAt != null || v.MeetingStartAt != null ||
                v.Assignments.Any(a => a.Status != VerificationAssignmentStatus.Cancelled || a.Report != null) ||
                !v.Assignments.Any(a => a.CancelledReason != null && a.ReplacedBy == null))
                throw new ProjectVerificationException("INVALID_CANCEL_STATE", "No cancelled assessment is waiting for replacement.", 409);
            if (v.ScheduledStartAt > now &&
                (await VerificationAvailabilityCalendar.AssignmentCandidatesAsync(db, v, true, now, ct)).Count > 0)
                throw new ProjectVerificationException("REPLACEMENT_AVAILABLE", "An eligible replacement is available.", 409);
        }
        var payments = v.Transactions.Where(p => p.Status == PaymentStatus.Success).ToList();
        var reason = v.CancellationReason;
        var alreadyTimedOut = v.Status == ProjectVerificationStatus.Cancelled && reason is AssignmentTimeout or ReplacementTimeout or AssessorCancellation;
        if (!alreadyTimedOut)
        {
            if (v.Status != ProjectVerificationStatus.Pending || v.FinalizedAt != null || payments.Count == 0 ||
                v.Assignments.Any(a => a.Report != null)) return;
            if (!v.Assignments.Any(a => a.Status != VerificationAssignmentStatus.Cancelled) &&
                v.BookingStatus == VerificationBookingStatus.Confirmed)
            {
                var cancelled = v.Assignments.Where(a => a.CancelledReason != null && a.ReplacedBy == null).OrderByDescending(a => a.UpdatedAt).FirstOrDefault();
                if (cancelled != null)
                {
                    if (!adminAccountId.HasValue && cancelled.UpdatedAt.AddHours(24) > now && v.ScheduledStartAt > now) return;
                    reason = AssessorCancellation;
                }
                else if (v.AssignmentEligibleAt <= now.AddHours(-24)) reason = AssignmentTimeout;
                else return;
            }
            else if (v.Assignments.Any(old => old.CancelledReason == null && old.ReplacedBy != null &&
                (old.ReplacedBy.Status == VerificationAssignmentStatus.Assigned || old.ReplacedBy.Status == VerificationAssignmentStatus.Overdue) && old.ReplacedBy.Report == null &&
                old.ReplacedBy.AssignedAt <= now.AddHours(-48))) reason = ReplacementTimeout;
            else return;
            v.BookingStatus = VerificationBookingStatus.Cancelled;
            v.Status = ProjectVerificationStatus.Cancelled;
            v.CancellationReason = reason; v.CancelledAt = now; v.UpdatedAt = now; v.ReservedVerificatorUserId = null;
            foreach (var a in v.Assignments.Where(a => a.Status is VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue))
            { a.Status = VerificationAssignmentStatus.Cancelled; a.UpdatedAt = now; }
        }
        foreach (var payment in payments)
        {
            // Failed automatic refunds also retain their reservation until an operator resolves them.
            // Never silently generate a new provider request after a definitive failure.
            var reserved = RefundReservations.Reserved(payment.RefundTransactions);
            var balance = VerificationPaymentAdjustments.Received(payment) - reserved;
            if (balance <= 0) continue;
            db.RefundTransactions.Add(new() { Id = Guid.NewGuid(), TransactionId = payment.Id, Amount = balance,
                Status = PaymentStatus.Pending, Approval = reason == AssessorCancellation ? RefundApproval.Pending : RefundApproval.NotRequired, PaymentProvider = payment.PaymentMethod ?? "Manual", Reason = reason!,
                RequestedAt = now, RequestSource = RefundRequestSource.System, CreatedAt = now, UpdatedAt = now });
            // Serialize with concurrent manual refunds and webhook updates on the same payment.
            payment.UpdatedAt = now;
        }
        if (!alreadyTimedOut && reason == AssessorCancellation)
        {
            var requester = await db.UserProfiles.Where(p => p.Id == v.RequestByUserId).Select(p => p.AccountId).SingleAsync(ct);
            await NotificationService.EnqueueAsync(db, [requester],
                new("verification.refund.requested", "Verification", "Assessment refund requested",
                    "A replacement assessor could not be assigned. Your refund is being processed.",
                    "ProjectVerification", v.Id, EventKey: $"verification:{v.Id}:cancel-refund"), ct);
        }
        logger?.LogWarning("Verification {VerificationId} timed out; refund balance reserved: {Reason}", v.Id, reason);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task MarkOverdueAndEscalateAsync(DateTimeOffset now, CancellationToken ct)
    {
        var meetingCutoff = now.AddHours(-VerificationReportDeadlines.ReportHours);
        var reminderCutoff = now.AddHours(-24);
        var ids = await db.VerificationAssignments.AsNoTracking().Where(a => a.ProjectVerification.Status == ProjectVerificationStatus.Pending &&
            a.ProjectVerification.FinalizedAt == null && a.Report == null && a.ReplacedAt == null && a.CompletedAt == null &&
            (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue) &&
            !db.VerificationAssignments.Any(old => old.CancelledReason == null && old.ReplacedBy != null && old.ReplacedBy.Id == a.Id) &&
            ((a.OverdueMarkedAt == null && ((a.ReportDueAt != null && a.ReportDueAt <= now) ||
                (a.ReportDueAt == null && a.ProjectVerification.MeetingEndAt <= meetingCutoff && a.AssignedAt <= meetingCutoff))) ||
                a.OverdueMarkedAt <= reminderCutoff))
            .OrderBy(a => a.AssignedAt).Select(a => a.Id).Take(100).ToListAsync(ct);
        foreach (var id in ids) await MarkOverdueOrReplaceAsync(id, now, ct);
    }

    public async Task MarkOverdueOrReplaceAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var a = await db.VerificationAssignments.Include(a => a.ProjectVerification).ThenInclude(v => v.Project)
            .Include(a => a.Report).Include(a => a.ReplacedBy)
            .SingleAsync(a => a.Id == id, ct);
        var v = a.ProjectVerification;
        if (v.Status != ProjectVerificationStatus.Pending || v.FinalizedAt != null || a.Report != null || a.ReplacedAt != null ||
            a.CompletedAt != null || a.Status is not (VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue) ||
            await db.VerificationAssignments.AnyAsync(old => old.CancelledReason == null && old.ReplacedBy != null && old.ReplacedBy.Id == a.Id, ct)) return;
        var deadline = VerificationReportDeadlines.ForAssignment(a, now);
        if (deadline.IsEstimated || deadline.DueAt == null || deadline.DueAt > now) return;
        a.ReportDueAt = deadline.DueAt;
        if (a.OverdueMarkedAt == null)
        {
            a.Status = VerificationAssignmentStatus.Overdue; a.OverdueMarkedAt = now;
            logger?.LogWarning("Report for assignment {AssignmentId} became overdue at {MarkedAt}", a.Id, a.OverdueMarkedAt);
        }
        else if (a.OverdueMarkedAt <= now.AddHours(-24))
        {
            a.EscalatedAt ??= now;
            logger?.LogWarning("Report for assignment {AssignmentId} escalated at {EscalatedAt}", a.Id, a.EscalatedAt);
            var admin = await db.UserProfiles.Where(p => p.Account.Role == AccountRole.Admin && p.Account.Status == AccountStatus.Active)
                .OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
            var candidates = await VerificationAvailabilityCalendar.AssignmentCandidatesAsync(db, v, true, now, ct);
            var replacement = candidates.Count == 0 ? null : await db.UserProfiles.SingleAsync(p => p.Id == candidates[0], ct);
            var eligible = true;
            try { await new VerificationEligibility(db).RequireCaseAsync(v, ct); }
            catch (UniNet.Application.ProjectVerificationException) { eligible = false; }
            eligible = eligible && await db.Transactions.AnyAsync(t => t.VerificationId == v.Id &&
                t.Status == PaymentStatus.Success && t.PackageId == v.PackageId &&
                t.UserId == v.RequestByUserId && t.FailureReason == null &&
                t.VerificationReservationId == v.ReservationId && v.BookingStatus == VerificationBookingStatus.Confirmed &&
                !t.RefundTransactions.Any(r => (r.Status == PaymentStatus.Pending || r.Status == PaymentStatus.Success) && !(r.RequestSource == RefundRequestSource.System && r.Reason == VerificationPaymentAdjustments.ExcessRefund)), ct);
            if (eligible && admin != null && replacement != null)
            {
                var assignments = new AssignmentService(db);
                var next = assignments.AddAssignment(v, replacement, admin, now);
                a.Status = VerificationAssignmentStatus.Cancelled; a.ReplacedAt = now; a.ReplacedBy = next;
                a.ReplacementReason = "SYSTEM: report missing after deadline and overdue escalation";
                logger?.LogWarning("Assignment {AssignmentId} replaced by {ReplacementId} after overdue escalation", a.Id, next.Id);
            }
            else logger?.LogWarning("No eligible replacement available for assignment {AssignmentId}, verification {VerificationId}", a.Id, v.Id);
        }
        a.UpdatedAt = now; v.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
