using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UniNet.Application.Interfaces;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed partial class AssignmentService(UniNetDbContext db) : IAssignmentService
{
    private UniNetDbContext StatisticsDb => db;
    // Preserve existing callers while assignment eligibility no longer needs L1 configuration.
    public AssignmentService(UniNetDbContext db, Microsoft.Extensions.Configuration.IConfiguration configuration,
        TimeProvider? clock = null) : this(db) { statisticsClock = clock ?? TimeProvider.System; }

    public async Task<AssignmentDetailResponse> GetDetailAsync(Guid assignmentId, Guid accountId,
        CancellationToken ct = default)
    {
        var user = await GetActorAsync(accountId, null, ct);
        var assignment = await AssignmentQuery().AsNoTracking()
            .Include(a => a.AssignedToUser)
            .Include(a => a.ProjectVerification).ThenInclude(v => v.Project).ThenInclude(p => p.Creator)
            .Include(a => a.ProjectVerification).ThenInclude(v => v.Project).ThenInclude(p => p.Specialization)
            .Include(a => a.ProjectVerification).ThenInclude(v => v.Project).ThenInclude(p => p.Details)
            .Include(a => a.ProjectVerification).ThenInclude(v => v.Project).ThenInclude(p => p.Recruitment)
            .Include(a => a.ProjectVerification).ThenInclude(v => v.Project)
                .ThenInclude(p => p.Members).ThenInclude(m => m.User)
            .Include(a => a.Report).AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == assignmentId &&
                (user.Account.Role == AccountRole.Admin ||
                 a.AssignedToUserId == user.Id && a.Status != VerificationAssignmentStatus.Cancelled), ct)
            ?? throw NotFound();
        var snapshot = VerificationProjectVersions.Read(assignment.ProjectVerification);
        if (snapshot != null) return AssignmentMapping.ToDetailResponse(assignment, snapshot);
        var project = ProjectHubService.Map(assignment.ProjectVerification.Project, user.Id, null);
        var projects = await ProjectHubService.WithUploadMetadata(db, [project], ct);
        return AssignmentMapping.ToDetailResponse(assignment,
            AssignmentMapping.ToProjectResponse(assignment.ProjectVerification.Project, projects[0]));
    }

    public async Task<AssignmentsResponse> GetMyAssignmentsAsync(Guid accountId,
        VerificationAssignmentStatus? status = null, int page = 1, int pageSize = 10,
        CancellationToken ct = default)
    {
        var user = await GetActorAsync(accountId, AccountRole.Assessor, ct);
        return await ListAsync(AssignmentQuery().AsNoTracking().Where(a => a.AssignedToUserId == user.Id),
            status, page, pageSize, ct);
    }

    public async Task<AssignmentsResponse> GetAllAssignmentsAsync(Guid accountId,
        VerificationAssignmentStatus? status = null, int page = 1, int pageSize = 10,
        CancellationToken ct = default, Guid? assessorId = null)
    {
        await GetActorAsync(accountId, AccountRole.Admin, ct);
        if (assessorId.HasValue)
        {
            Require(await db.UserProfiles.AsNoTracking().AnyAsync(p => p.Id == assessorId.Value &&
                p.Account.Role == AccountRole.Assessor && p.Account.Status != AccountStatus.Deleted, ct),
                "ASSESSOR_NOT_FOUND", "Assessor profile not found. Use profileId, not accountId.", 404);
            return await AssessorHistoryAsync(assessorId.Value, status, page, pageSize, ct);
        }
        return await ListAsync(AssignmentQuery().AsNoTracking(), status, page, pageSize, ct);
    }

    private async Task<AssignmentsResponse> AssessorHistoryAsync(Guid assessorId,
        VerificationAssignmentStatus? status, int page, int pageSize, CancellationToken ct)
    {
        Require(!status.HasValue || Enum.IsDefined(status.Value), "INVALID_ASSIGNMENT_STATUS", "Invalid assignment status.");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.VerificationAssignments.AsNoTracking().Where(a => a.AssignedToUserId == assessorId);
        if (status.HasValue) query = query.Where(a => a.Status == status.Value);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.AssignedAt).ThenBy(a => a.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize)
            .Select(a => new
            {
                Assignment = new AssignmentResponse(a.Id, a.ProjectVerificationId, a.AssignedToUserId,
                    a.AdminId, a.Status, a.AssignedAt, a.AssignmentDueAt, a.ReportDueAt,
                    a.ReplacedAt, a.ReplacementReason, a.ReplacedBy == null ? (Guid?)null : a.ReplacedBy.Id,
                    a.CreatedAt, a.UpdatedAt, a.ProjectVerification.ScheduledStartAt,
                    a.ProjectVerification.ScheduledEndAt, a.ProjectVerification.MeetingStartAt,
                    a.ProjectVerification.MeetingEndAt, a.CompletedAt, a.CancelledReason),
                a.ProjectVerification.ProjectId,
                VerificationStatus = a.ProjectVerification.Status,
                a.ProjectVerification.FinalizedAt,
                ProjectTitle = a.ProjectVerification.Project.Title,
                ReportId = a.Report == null ? (Guid?)null : a.Report.Id,
                Outcome = a.Report == null ? null : a.Report.Outcome,
                AssessmentJson = a.Report == null ? null : a.Report.AssessmentJson
            }).ToListAsync(ct);
        return new(page, pageSize, total, (int)((total + (long)pageSize - 1) / pageSize),
            rows.Select(r => AssignmentMapping.WithDeadline(r.Assignment, r.VerificationStatus, r.FinalizedAt != null, r.ReportId != null) with
            {
                ProjectId = r.ProjectId, ProjectTitle = r.ProjectTitle, ReportId = r.ReportId,
                Outcome = r.Outcome, TotalScore = ProjectAssessmentPolicy.ReadResult(r.AssessmentJson)?.TotalScore
            }).ToList());
    }

    private static async Task<AssignmentsResponse> ListAsync(IQueryable<VerificationAssignment> query,
        VerificationAssignmentStatus? status, int page, int pageSize, CancellationToken ct)
    {
        Require(!status.HasValue || Enum.IsDefined(status.Value), "INVALID_ASSIGNMENT_STATUS", "Invalid assignment status.");
        if (status.HasValue) query = query.Where(a => a.Status == status.Value);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.AssignedAt).ThenBy(a => a.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize).ToListAsync(ct);
        return new(page, pageSize, total, (int)(((long)total + pageSize - 1) / pageSize),
            items.Select(AssignmentMapping.ToResponse).ToList());
    }

    public Task<AssignmentResponse> CreateAsync(Guid accountId, CreateAssignmentRequest request,
        CancellationToken ct = default) => MutateAsync(async () =>
    {
        var admin = await GetActorAsync(accountId, AccountRole.Admin, ct);
        var verification = await GetSchedulableVerificationAsync(request.ProjectVerificationId, ct);
        Require(!await db.VerificationAssignments.AnyAsync(a => a.ProjectVerificationId == verification.Id &&
            a.CancelledReason != null && a.ReplacedBy == null, ct),
            "REPLACEMENT_REQUIRED", "Use the replacement endpoint for a cancelled assignment.", 409);
        Require(!await db.VerificationAssignments.AnyAsync(a => a.ProjectVerificationId == verification.Id &&
            (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue ||
             a.Status == VerificationAssignmentStatus.Completed), ct),
            "ASSIGNMENT_EXISTS", "This verification already has an active or completed assignment.", 409);
        var user = await GetAvailableVerificatorAsync(request.AssignedToUserId, verification, null, ct);
        var assignment = AddAssignment(verification, user, admin, DateTimeOffset.UtcNow);
        await EnqueueAssignmentAsync(assignment, user.AccountId, accountId, ct);
        return AssignmentMapping.ToResponse(assignment);
    }, ct);

    public Task<AssignmentResponse> ReplaceVerificatorAsync(Guid assignmentId, Guid accountId,
        ReplaceVerificatorRequest request, CancellationToken ct = default) => MutateAsync(async () =>
    {
        var admin = await GetActorAsync(accountId, AccountRole.Admin, ct);
        var old = await AssignmentQuery().Include(a => a.Report).FirstOrDefaultAsync(a => a.Id == assignmentId, ct)
            ?? throw NotFound();
        RequireReplaceable(old);
        if (old.CancelledReason != null)
            Require(old.ProjectVerification.ScheduledStartAt > DateTimeOffset.UtcNow &&
                old.UpdatedAt.AddHours(24) > DateTimeOffset.UtcNow &&
                !await db.VerificationAssignments.AnyAsync(a => a.ProjectVerificationId == old.ProjectVerificationId &&
                    a.Id != old.Id && a.Status != VerificationAssignmentStatus.Cancelled, ct),
                "REPLACEMENT_WINDOW_CLOSED", "Replacement window is closed or another assignment exists.", 409);
        Require(old.Report == null && old.ReplacedAt == null && old.ReplacedBy == null,
            "ASSIGNMENT_LOCKED", "An assignment with a report or replacement cannot be replaced.", 409);
        Require(!string.IsNullOrWhiteSpace(request.Reason) && request.Reason.Trim().Length <= 2000,
            "INVALID_REPLACEMENT_REASON", "Replacement reason must contain 1 to 2000 characters.");
        Require(request.AssignedToUserId != old.AssignedToUserId, "SAME_VERIFICATOR", "Select a different verificator.");
        var verification = await GetSchedulableVerificationAsync(old.ProjectVerificationId, ct, replacement: true);
        var user = await GetAvailableVerificatorAsync(request.AssignedToUserId, verification, old.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var replacement = AddAssignment(verification, user, admin, now);
        old.Status = VerificationAssignmentStatus.Cancelled;
        old.ReplacedAt = now;
        old.ReplacementReason = request.Reason.Trim();
        old.ReplacedBy = replacement;
        old.UpdatedAt = now;
        await EnqueueAssignmentAsync(replacement, user.AccountId, accountId, ct);
        if (old.CancelledReason != null)
        {
            var requester = await db.UserProfiles.Where(p => p.Id == verification.RequestByUserId).Select(p => p.AccountId).SingleAsync(ct);
            await NotificationService.EnqueueAsync(db, [requester],
                new("verification.assignment.replaced", "Verification", "Assessment rescheduled",
                    "A replacement assessor has been assigned to your original meeting time.",
                    "ProjectVerification", verification.Id, EventKey: $"verification-assignment:{replacement.Id}:replacement"), ct);
        }
        return AssignmentMapping.ToResponse(replacement);
    }, ct);

    public Task<AssignmentResponse> CancelAsync(Guid assignmentId, Guid accountId, CancelAssignmentRequest request,
        CancellationToken ct = default) => MutateAsync(async () =>
    {
        var actor = await GetActorAsync(accountId, AccountRole.Assessor, ct);
        var assignment = await AssignmentQuery().Include(a => a.Report)

            .FirstOrDefaultAsync(a => a.Id == assignmentId && a.AssignedToUserId == actor.Id, ct) ?? throw NotFound();
        var reason = request.Reason?.Trim();
        Require(reason is { Length: > 0 and <= 2000 }, "INVALID_CANCEL_REASON", "Cancellation reason must contain 1 to 2000 characters.");
        if (assignment.Status == VerificationAssignmentStatus.Cancelled && assignment.CancelledReason == reason)
            return AssignmentMapping.ToResponse(assignment);
        VerificationMeetingLifecycle.RequireActive(assignment);
        var verification = assignment.ProjectVerification;
        Require(assignment.Report == null && verification.MeetingStartAt == null && verification.MeetingEndAt == null &&
            verification.BookingStatus == VerificationBookingStatus.Confirmed,
            "ASSIGNMENT_LOCKED", "Only confirmed assignments before the meeting starts can be cancelled.", 409);
        var now = DateTimeOffset.UtcNow;
        assignment.Status = VerificationAssignmentStatus.Cancelled;
        assignment.CancelledReason = reason;
        assignment.UpdatedAt = now;
        verification.ReservedVerificatorUserId = null;
        verification.MeetingRoomName = null;
        verification.MeetingProvider = verification.MeetingJoinUrl = verification.ExternalMeetingId = null;
        verification.UpdatedAt = now;
        var admins = await NotificationPermissionPolicy.Recipients(db, NotificationPermissionPolicy.EvidenceReview)
            .Where(a => a.Role == AccountRole.Admin).Select(a => a.Id).ToListAsync(ct);
        var requester = await db.UserProfiles.Where(p => p.Id == verification.RequestByUserId).Select(p => p.AccountId).SingleAsync(ct);
        await NotificationService.EnqueueAsync(db, admins.Append(requester).Distinct().ToArray(),
            new("verification.assignment.cancelled", "Verification", "Assessment cancelled",
                "The assessor cancelled the meeting. An administrator will arrange a replacement or refund.",
                "ProjectVerification", verification.Id, EventKey: $"verification-assignment:{assignment.Id}:cancelled", SenderUserId: accountId), ct);
        return AssignmentMapping.ToResponse(assignment);
    }, ct);

    private static void RequireReplaceable(VerificationAssignment assignment)
    {
        if (assignment.Status == VerificationAssignmentStatus.Cancelled && assignment.CancelledReason != null &&
            assignment.ReplacedAt == null && assignment.ReplacedBy == null && assignment.ProjectVerification.MeetingStartAt == null)
            return;
        RequireActive(assignment);
    }

    public Task<AssignmentResponse> UpdateAsync(Guid assignmentId, Guid accountId,
        UpdateAssignmentRequest request, CancellationToken ct = default) => MutateAsync(async () =>
    {
        await GetActorAsync(accountId, AccountRole.Admin, ct);
        var assignment = await AssignmentQuery().Include(a => a.Report)
            .FirstOrDefaultAsync(a => a.Id == assignmentId, ct)
            ?? throw NotFound();
        VerificationMeetingLifecycle.RequireActive(assignment);
        var verification = assignment.ProjectVerification;
        var now = DateTimeOffset.UtcNow;
        switch (request.Action)
        {
            case AssignmentAction.StartMeeting:
            case AssignmentAction.EndMeeting:
                throw new AssignmentException("FORBIDDEN",
                    "Only the assigned Verificator can start or end a meeting through MeetingService.", 403);
            case AssignmentAction.Complete:
                Require(verification.MeetingEndAt.HasValue && assignment.Report != null,
                    "ASSIGNMENT_INCOMPLETE", "End the meeting and submit a report before completing the assignment.", 409);
                assignment.Status = VerificationAssignmentStatus.Completed;
                assignment.CompletedAt = now;
                break;
            default:
                throw new AssignmentException("INVALID_ASSIGNMENT_ACTION", "Invalid assignment action.");
        }
        assignment.UpdatedAt = now;
        verification.UpdatedAt = now;
        return AssignmentMapping.ToResponse(assignment);
    }, ct);

    public async Task<List<SuitableVerificatorResponse>> GetSuitableVerificatorsAsync(Guid projectVerificationId,
        Guid accountId, Guid? replaceAssignmentId = null, CancellationToken ct = default)
    {
        await GetActorAsync(accountId, AccountRole.Admin, ct);
        VerificationAssignment? replaced = null;
        if (replaceAssignmentId.HasValue)
        {
            replaced = await AssignmentQuery().Include(a => a.Report)
                .FirstOrDefaultAsync(a => a.Id == replaceAssignmentId.Value &&
                    a.ProjectVerificationId == projectVerificationId, ct) ?? throw NotFound();
            RequireReplaceable(replaced);
            Require(replaced.Report == null, "ASSIGNMENT_LOCKED",
                "An assignment with a report cannot be replaced.", 409);
        }
        var verification = await GetSchedulableVerificationAsync(projectVerificationId, ct,
            replacement: replaced != null);
        var candidates = await VerificationAvailabilityCalendar.AssignmentCandidatesAsync(db, verification,
            replaced != null, DateTimeOffset.UtcNow, ct);
        var users = await db.UserProfiles.Where(p => candidates.Contains(p.Id))
            .Select(p => new SuitableVerificatorResponse(p.Id, p.FullName)).ToDictionaryAsync(p => p.UserId, ct);
        return candidates.Select(id => users[id]).ToList();
    }

    private IQueryable<VerificationAssignment> AssignmentQuery() => db.VerificationAssignments
        .Include(a => a.ProjectVerification).Include(a => a.ReplacedBy);

    private async Task<UserProfile> GetActorAsync(Guid accountId, AccountRole? role, CancellationToken ct)
    {
        var user = await db.UserProfiles.Include(p => p.Account).FirstOrDefaultAsync(p => p.AccountId == accountId, ct)
            ?? throw new AssignmentException("PROFILE_NOT_FOUND", "User profile not found.", 404);
        Require(user.Account.Status == AccountStatus.Active &&
            (role.HasValue ? user.Account.Role == role.Value :
                user.Account.Role is AccountRole.Admin or AccountRole.Assessor),
            "FORBIDDEN", "An active account with the required assignment role is required.", 403);
        Require(await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.EvidenceReview, ct),
            "FORBIDDEN", "Bạn không có quyền xử lý xác minh dự án.", 403);
        return user;
    }

    private async Task<ProjectVerification> GetSchedulableVerificationAsync(Guid id, CancellationToken ct, bool replacement = false)
    {
        var verification = await db.ProjectVerifications.FirstOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new AssignmentException("VERIFICATION_NOT_FOUND", "Verification not found.", 404);
        Require(verification.Status == ProjectVerificationStatus.Pending && verification.FinalizedAt == null &&
            (replacement || (verification.MeetingStartAt == null && verification.MeetingEndAt == null)),
            "VERIFICATION_LOCKED", "Only pending verifications before the meeting starts can be assigned.", 409);
        Require(!await db.VerificationReports.AnyAsync(r => r.VerificationAssignment.ProjectVerificationId == id, ct),
            "REPORT_EXISTS", "A case with a submitted report cannot be assigned again.", 409);
        Require(verification.BookingStatus == VerificationBookingStatus.Confirmed && verification.BookingConfirmedAt.HasValue,
            "BOOKING_NOT_CONFIRMED", "Only a booking confirmed by payment can be assigned.", 409);
        Require(verification.ScheduledStartAt.HasValue && verification.ScheduledEndAt.HasValue &&
            verification.ScheduledStartAt < verification.ScheduledEndAt &&
            (replacement || verification.ScheduledStartAt > DateTimeOffset.UtcNow),
            "INVALID_VERIFICATION_SCHEDULE", "A valid future meeting schedule is required.", 409);
        await new VerificationEligibility(db).RequireCaseAsync(verification, ct);
        Require(await db.Transactions.AnyAsync(v => v.VerificationId == id &&
            v.Status == PaymentStatus.Success && v.PackageId == verification.PackageId &&
            v.UserId == verification.RequestByUserId &&
            v.FailureReason == null &&
            v.VerificationReservationId == verification.ReservationId &&
            !v.RefundTransactions.Any(r => (r.Status == PaymentStatus.Pending || r.Status == PaymentStatus.Success) && !(r.RequestSource == RefundRequestSource.System && r.Reason == VerificationPaymentAdjustments.ExcessRefund)), ct),
            "PAYMENT_REQUIRED", "A valid payment is required before assignment.", 409);
        return verification;
    }

    private async Task<UserProfile> GetAvailableVerificatorAsync(Guid id, ProjectVerification v,
        Guid? excludeAssignmentId, CancellationToken ct)
    {
        var candidates = await VerificationAvailabilityCalendar.AssignmentCandidatesAsync(db, v,
            excludeAssignmentId.HasValue, DateTimeOffset.UtcNow, ct);
        if (!candidates.Contains(id))
            throw new AssignmentException("VERIFICATOR_UNAVAILABLE", "Verificator is inactive, ineligible or has a conflicting schedule.", 409);
        return await db.UserProfiles.SingleAsync(p => p.Id == id, ct);
    }

    internal async Task AssignConfirmedBookingAsync(ProjectVerification verification, DateTimeOffset now, CancellationToken ct)
    {
        var user = await db.UserProfiles.SingleAsync(p => p.Id == verification.ReservedVerificatorUserId, ct);
        var assignment = AddAssignment(verification, user, null, now);
        await EnqueueAssignmentAsync(assignment, user.AccountId, null, ct);
    }

    internal VerificationAssignment AddAssignment(ProjectVerification v, UserProfile user, UserProfile? admin, DateTimeOffset now)
    {
        var assignment = new VerificationAssignment
        {
            Id = Guid.NewGuid(), ProjectVerificationId = v.Id, ProjectVerification = v,
            AssignedToUserId = user.Id, AssignedToUser = user, AdminId = admin?.Id, AssignedByUser = admin,
            Status = VerificationAssignmentStatus.Assigned, AssignedAt = now,
            AssignmentDueAt = v.MeetingEndAt.HasValue ? now.AddHours(VerificationReportDeadlines.ReportHours) : v.ScheduledEndAt,
            ReportDueAt = v.MeetingEndAt.HasValue ? now.AddHours(VerificationReportDeadlines.ReportHours) : null, CreatedAt = now, UpdatedAt = now
        };
        db.VerificationAssignments.Add(assignment);
        v.ReservedVerificatorUserId = user.Id;
        v.UpdatedAt = now;
        return assignment;
    }

    private Task EnqueueAssignmentAsync(VerificationAssignment assignment, Guid recipientAccountId, Guid? senderAccountId, CancellationToken ct)
        => NotificationService.EnqueueAsync(db, [recipientAccountId],
            new("verification.assignment.created", "Verification", "Bạn được phân công xác minh dự án",
                "Bạn vừa được phân công một hồ sơ xác minh dự án. Mở hồ sơ để xem lịch và chi tiết.",
                "ProjectVerification", assignment.ProjectVerificationId, EventKey: $"verification-assignment:{assignment.Id}:assigned",
                RequiredPermission: NotificationPermissionPolicy.EvidenceReview, SenderUserId: senderAccountId), ct);

    private static void RequireActive(VerificationAssignment assignment) => Require(
        assignment.Status is VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue,
        "ASSIGNMENT_LOCKED", "Only active assignments can be changed.", 409);

    private async Task<T> MutateAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException ||
            ex is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected } })
        {
            throw new AssignmentException("ASSIGNMENT_CONFLICT", "Assignment data changed concurrently. Reload and try again.", 409);
        }
    }

    private static AssignmentException NotFound() => new("ASSIGNMENT_NOT_FOUND", "Assignment not found.", 404);

    private static void Require([DoesNotReturnIf(false)] bool condition, string code, string message, int status = 400)
    {
        if (!condition) throw new AssignmentException(code, message, status);
    }
}
