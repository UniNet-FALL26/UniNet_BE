using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UniNet.Application.Common;
using UniNet.Application.Interfaces;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class ReportService(UniNetDbContext db) : IReportService
{
    public Task<ReportDraftResponse> SaveDraftAsync(Guid accountId, Guid assignmentId, SaveReportDraftRequest request,
        CancellationToken ct = default) => MutateAsync(async () =>
    {
        var assignment = await GetEditableAssignmentAsync(accountId, assignmentId, ct);
        Require(request.Assessment is null || request.Assessment.Value.ValueKind == JsonValueKind.Object,
            "INVALID_DRAFT_ASSESSMENT", "Draft assessment must be a JSON object.");
        var draft = new ReportDraftResponse(assignmentId, request, DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize(draft);
        Require(json.Length <= 256_000, "REPORT_DRAFT_TOO_LARGE", "Report draft exceeds the size limit.", 413);
        assignment.ReportDraftJson = json;
        return draft;
    }, ct);

    public async Task<ReportDraftResponse> GetDraftAsync(Guid accountId, Guid assignmentId, CancellationToken ct = default)
    {
        var actor = await ActorAsync(accountId, false, ct);
        var assignment = await db.VerificationAssignments.AsNoTracking()
            .Include(a => a.ProjectVerification)
            .FirstOrDefaultAsync(a => a.Id == assignmentId, ct)
            ?? throw new ReportException("ASSIGNMENT_NOT_FOUND", "Assignment not found.", 404);
        await AuthorizeReadAsync(assignment, actor, ct);
        if (!HasReadableDraft(assignment, assignment.ProjectVerification))
            throw new ReportException("REPORT_DRAFT_NOT_FOUND", "Report draft not found.", 404);

        return JsonSerializer.Deserialize<ReportDraftResponse>(assignment.ReportDraftJson!)!;
    }

    internal static bool HasReadableDraft(VerificationAssignment assignment, ProjectVerification verification) =>
        assignment.ReportDraftJson != null && assignment.ReplacedAt == null &&
        assignment.Status is VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue &&
        verification.Status == ProjectVerificationStatus.Pending && verification.FinalizedAt == null;

    public Task<ReportResponse> SubmitAsync(Guid accountId, SubmitReportRequest request,
        CancellationToken ct = default) => MutateAsync(async () =>
    {
        var actor = await ActorAsync(accountId, true, ct);
        var assignment = await FindEditableAssignmentAsync(actor.Id, request.AssignmentId, ct);
        var verification = assignment.ProjectVerification;
        Require(verification.MeetingStartAt.HasValue && verification.MeetingStartAt <= DateTimeOffset.UtcNow,
            "MEETING_NOT_STARTED", "The meeting must start before submitting a report.", 409);
        Require(!await db.VerificationReports.AnyAsync(r => r.VerificationAssignment.ProjectVerificationId == verification.Id, ct),
            "REPORT_EXISTS", "This case already has its final report.", 409);
        Validate(request.Findings, request.Recommendations);
        var rubric = ProjectAssessmentPolicy.ReadRubric(verification.AssessmentRubricJson)
            ?? throw new ReportException("RUBRIC_NOT_ASSIGNED", "This case needs a rubric assigned by migration before assessment.", 409);
        var assessment = ProjectAssessmentPolicy.Evaluate(rubric, request.Assessment);
        Require(!request.Outcome.HasValue || request.Outcome == assessment.Outcome,
            "REPORT_OUTCOME_MISMATCH", "Outcome is calculated by the server from scores and mandatory conditions.");
        var now = DateTimeOffset.UtcNow;
        await CreditCommissionAsync(verification, accountId, now, ct);
        if (verification.ProjectSnapshotJson == null)
        {
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == verification.ProjectId, ct);
            Require(project.Version == (verification.ProjectVersion ?? 1), "PROJECT_VERSION_NOT_FOUND",
                "The original version must be available before finalizing a legacy request.", 409);
            var release = await VerificationProjectVersions.EnsureCurrentAsync(db, project.Id, verification.RequestByUserId, ct);
            verification.ProjectVersion = release.VersionNumber;
            verification.ProjectVersionId = release.Id;
            verification.ProjectSnapshotJson = release.SnapshotJson;
            verification.ProjectSnapshotCapturedAt = release.CreatedAt;
        }
        var report = new VerificationReport
        {
            Id = Guid.NewGuid(), AssignmentId = assignment.Id, ProjectVerificationId = verification.Id, VerificationAssignment = assignment,
            Findings = request.Findings.Trim(),
            Recommendations = request.Recommendations.Trim(), Outcome = assessment.Outcome,
            AssessmentJson = JsonSerializer.Serialize(assessment),
            SubmittedByUserId = actor.Id, SubmittetAt = now, CreatedAt = now, UpdatedAt = now
        };
        db.VerificationReports.Add(report);
        Audit(report.Id, 1, "Submitted", actor.Id, now, null);
        assignment.Status = VerificationAssignmentStatus.Completed;
        assignment.ReportDraftJson = null;
        assignment.CompletedAt = now;
        assignment.UpdatedAt = now;
        Finalize(verification, assessment.Outcome, actor.Id, now);
        var ownerAccountId = await db.Projects.Where(p => p.Id == verification.ProjectId).Select(p => p.Creator.AccountId).SingleAsync(ct);
        await NotificationService.EnqueueAsync(db, [ownerAccountId],
            new("verification.project.finalized", "Verification", "Có kết quả xác minh dự án",
                assessment.Outcome switch
                {
                    ProjectVerificationStatus.Verified => "Dự án của bạn đã đạt thẩm định.",
                    _ => "Dự án của bạn chưa đạt thẩm định. Mở hồ sơ để xem kết quả."
                },
                "ProjectVerification", verification.Id, EventKey: $"project-verification:{verification.Id}:finalized", SenderUserId: accountId), ct);
        return ReportMapping.ToResponse(report);
    }, ct);

    public async Task<ReportResponse> GetCurrentAsync(Guid assignmentId, Guid accountId, CancellationToken ct = default)
    {
        var actor = await ActorAsync(accountId, false, ct);
        var report = await Reports().AsNoTracking().FirstOrDefaultAsync(r => r.AssignmentId == assignmentId, ct)
            ?? throw NotFound();
        await AuthorizeReadAsync(report.VerificationAssignment, actor, ct, allowPublicFinal: true);
        return ReportMapping.ToResponse(report);
    }

    public async Task<ReportResponse> GetDetailAsync(Guid reportId, Guid accountId, CancellationToken ct = default)
    {
        var actor = await ActorAsync(accountId, false, ct);
        var report = await Reports().AsNoTracking().FirstOrDefaultAsync(r => r.Id == reportId, ct) ?? throw NotFound();
        await AuthorizeReadAsync(report.VerificationAssignment, actor, ct, allowPublicFinal: true);
        return ReportMapping.ToResponse(report);
    }

    private IQueryable<VerificationReport> Reports() => db.VerificationReports
        .Include(r => r.VerificationAssignment).ThenInclude(a => a.ProjectVerification).ThenInclude(v => v.Project);

    private async Task<VerificationAssignment> GetEditableAssignmentAsync(Guid accountId, Guid assignmentId, CancellationToken ct)
    {
        var actor = await ActorAsync(accountId, true, ct);
        return await FindEditableAssignmentAsync(actor.Id, assignmentId, ct);
    }

    private async Task<VerificationAssignment> FindEditableAssignmentAsync(Guid actorId, Guid assignmentId, CancellationToken ct)
    {
        var assignment = await db.VerificationAssignments.Include(a => a.ProjectVerification)
            .Include(a => a.Report).FirstOrDefaultAsync(a => a.Id == assignmentId && a.AssignedToUserId == actorId, ct)
            ?? throw new ReportException("ASSIGNMENT_NOT_FOUND", "Assignment not found.", 404);
        Require(assignment.Report == null, "REPORT_EXISTS", "A submitted report is immutable.", 409);
        Require(assignment.Status is VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue &&
            assignment.ReplacedAt == null && assignment.ReplacedBy == null &&
            db.Entry(assignment).Property<Guid?>("ReplacedById").CurrentValue == null,
            "ASSIGNMENT_LOCKED", "Only active, unreplaced assignments allow report editing.", 409);
        var verification = assignment.ProjectVerification;
        Require(verification.Status == ProjectVerificationStatus.Pending && verification.FinalizedAt == null,
            "VERIFICATION_LOCKED", "Only pending verifications allow report editing.", 409);
        return assignment;
    }

    private async Task<UserProfile> ActorAsync(Guid accountId, bool write, CancellationToken ct)
    {
        var actor = await db.UserProfiles.Include(p => p.Account).FirstOrDefaultAsync(p => p.AccountId == accountId, ct)
            ?? throw new ReportException("FORBIDDEN", "An active account is required.", 403);
        Require(actor.Account.Status == AccountStatus.Active && (write
            ? actor.Account.Role == AccountRole.Assessor
            : actor.Account.Role is AccountRole.Assessor or AccountRole.Admin or AccountRole.Student or AccountRole.Partner),
            "FORBIDDEN", "Your account cannot access verification reports.", 403);
        if (actor.Account.Role is AccountRole.Admin or AccountRole.Assessor)
            Require(await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.EvidenceReview, ct),
                "FORBIDDEN", "Bạn không có quyền xem hoặc xử lý báo cáo xác minh.", 403);
        return actor;
    }

    private async Task AuthorizeReadAsync(VerificationAssignment a, UserProfile actor, CancellationToken ct,
        bool allowPublicFinal = false) => Require(
        actor.Account.Role == AccountRole.Admin ||
        actor.Account.Role == AccountRole.Assessor && a.AssignedToUserId == actor.Id ||
        allowPublicFinal && PublicVerificationReportAccess.CanRead(actor.Account.Role, a.ProjectVerification) ||
        (actor.Account.Role is AccountRole.Student or AccountRole.Partner) && await ProjectMembership.IsEffectiveMemberAsync(db, a.ProjectVerification.ProjectId, actor.Id, ct),
        "FORBIDDEN", "You cannot access this report.", 403);

    private static void Validate(string findings, string recommendations)
    {
        Require(!string.IsNullOrWhiteSpace(findings) && findings.Trim().Length <= 30000,
            "INVALID_FINDINGS", "Findings must contain 1 to 30000 characters.");
        Require(!string.IsNullOrWhiteSpace(recommendations) && recommendations.Trim().Length <= 10000,
            "INVALID_RECOMMENDATIONS", "Recommendations must contain 1 to 10000 characters.");
    }

    private async Task CreditCommissionAsync(ProjectVerification verification, Guid assessorAccountId,
        DateTimeOffset now, CancellationToken ct)
    {
        if (verification.BookingStatus != VerificationBookingStatus.Confirmed ||
            verification.BookingConfirmedAt == null) return;

        var reference = (VerificationCommission.WalletReferencePrefix + verification.Id.ToString("D")).ToUpperInvariant();
        if (await db.Set<WalletEntry>().AnyAsync(entry => entry.SourceReference == reference, ct)) return;

        var payments = await db.Transactions
            .Where(payment => payment.VerificationId == verification.Id && payment.Status == PaymentStatus.Success &&
                payment.PackageId == verification.PackageId && payment.UserId == verification.RequestByUserId &&
                payment.VerificationReservationId == verification.ReservationId && payment.FailureReason == null &&
                !payment.RefundTransactions.Any(refund => (refund.Status == PaymentStatus.Pending || refund.Status == PaymentStatus.Success) && !(refund.RequestSource == RefundRequestSource.System && refund.Reason == VerificationPaymentAdjustments.ExcessRefund)))
            .Take(2)
            .ToListAsync(ct);
        Require(payments.Count < 2, "VERIFICATION_COMMISSION_PAYMENT_AMBIGUOUS",
            "More than one eligible payment exists for this verification.", 409);
        if (payments.Count == 0) return;

        var payment = payments[0];
        Require(payment.VerificationAssessorAmount.HasValue || payment.AppliedCommissionRate.HasValue,
            "VERIFICATION_COMMISSION_SNAPSHOT_MISSING", "The historical payment has no commission snapshot. Contact finance for reconciliation.", 409);
        await VerificationCommission.CaptureAsync(db, payment, ct);
        var amount = payment.VerificationAssessorAmount!.Value;
        if (amount <= 0) return;

        db.Set<WalletEntry>().Add(new WalletEntry
        {
            AccountId = assessorAccountId,
            ActorAccountId = assessorAccountId,
            Amount = amount,
            SourceReference = reference,
            Reason = "Hoa hồng thẩm định dự án",
            CreatedAt = now
        });
    }

    private static void Finalize(ProjectVerification verification, ProjectVerificationStatus outcome, Guid actorId, DateTimeOffset now)
    {
        verification.Status = outcome;
        verification.FinalizedByUserId = actorId;
        verification.FinalizedAt = now;
        verification.UpdatedAt = now;
    }

    private async Task<T> MutateAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            // Persist the report and any commission in the same transaction.
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (DatabaseWriteConflicts.IsWriteConflict(ex))
        {
            throw new ReportException("REPORT_CONFLICT", "Report data changed concurrently. Reload and try again.", 409);
        }
    }

    private void Audit(Guid reportId, int version, string action, Guid actorId, DateTimeOffset now, string? reason)
        => db.ReportAuditLogs.Add(new ReportAuditLog
        {
            Id = Guid.NewGuid(), ReportId = reportId, Version = version, Action = action,
            ActorUserId = actorId, OccurredAt = now, Reason = reason
        });

    private static ReportException NotFound() => new("REPORT_NOT_FOUND", "Report not found.", 404);
    private static void Require(bool condition, string code, string message, int status = 400)
    {
        if (!condition) throw new ReportException(code, message, status);
    }
}
