using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using UniNet.Application.Common;
using UniNet.Application.Interfaces;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class ProjectVerificationService(UniNetDbContext db, IConfiguration configuration, TransactionService? payments = null) : IProjectVerificationService
{
    public Task<ProjectVerificationDetailResponse> CreateAsync(Guid projectId, Guid accountId,
        CreateProjectVerificationRequest request, CancellationToken ct = default) => MutateAsync(async () =>
    {
        var leader = await GetActiveProfileAsync(accountId, ct);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Projects\" WHERE \"Id\" = {projectId} FOR UPDATE", ct);
        var project = await GetOwnedProjectAsync(projectId, leader.Id, ct);
        Require(project.Status != ProjectStatus.Hidden, "PROJECT_HIDDEN", "Hidden projects cannot request verification.", 409);
        Require(project.Status == ProjectStatus.Completed, "PROJECT_NOT_COMPLETED",
            "Only completed projects can request verification.", 409);
        Require(!await db.ProjectVerifications.AnyAsync(v => v.ProjectId == projectId &&
            v.Status == ProjectVerificationStatus.Pending, ct), "VERIFICATION_EXISTS",
            "This project already has a pending verification request.", 409);
        var package = await db.Packages.FirstOrDefaultAsync(p => p.Id == request.PackageId, ct)
            ?? throw new ProjectVerificationException("PACKAGE_NOT_FOUND", "Verification package not found.", 404);
        Require(package.IsActive && package.Type == PackageType.Verification, "INVALID_VERIFICATION_PACKAGE",
            "Select an active verification package.");
        Require((leader.Account.Role == AccountRole.Student && package.Role == TargetRole.Student) ||
            (leader.Account.Role == AccountRole.Partner && package.Role == TargetRole.Company),
            "INVALID_PACKAGE_ROLE", "The package is not available for your account role.");

        var version = await VerificationProjectVersions.EnsureCurrentAsync(db, project.Id, leader.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var verification = new ProjectVerification
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, Project = project,
            ProjectVersion = version.VersionNumber, ProjectVersionId = version.Id,
            AssessmentRubricJson = ProjectAssessmentPolicy.CurrentSnapshot(),
            ProjectSnapshotJson = version.SnapshotJson,
            // The version may have existed through several edits. Pin its
            // content for this specific request at submission time.
            ProjectSnapshotCapturedAt = now,
            RequestByUserId = leader.Id, RequestByUser = leader, PackageId = package.Id, Package = package,
            Status = ProjectVerificationStatus.Pending, SubmittedAt = now, CreatedAt = now, UpdatedAt = now
        };
        db.ProjectVerifications.Add(verification);
        await NotificationService.EnqueuePermissionAsync(db, NotificationPermissionPolicy.EvidenceReview,
            new("verification.project.submitted", "Verification", "Yêu cầu xác minh dự án mới",
                $"Dự án {project.Title} vừa gửi yêu cầu xác minh.", "ProjectVerification", verification.Id,
                EventKey: $"project-verification:{verification.Id}:submitted", Audience: "Permission",
                RequiredPermission: NotificationPermissionPolicy.EvidenceReview, SenderUserId: accountId), ct);
        // The project remains Completed; AI/payment/final decisions are separate operations.
        return ProjectVerificationMapping.ToDetailResponse(verification);
    }, ct);

    public async Task<ProjectVerificationsResponse> GetMyVerificationsAsync(Guid accountId, Guid? projectId = null,
        ProjectVerificationStatus? status = null, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        var leader = await GetActiveProfileAsync(accountId, ct);
        if (projectId.HasValue) await RequireReadableProjectAsync(projectId.Value, leader.Id, ct);
        Require(!status.HasValue || Enum.IsDefined(status.Value), "INVALID_VERIFICATION_STATUS", "Invalid verification status.");
        var query = db.ProjectVerifications.AsNoTracking().Include(v => v.Project)
            .Where(v => ProjectMembership.EffectiveProjectIds(db, leader.Id).Contains(v.ProjectId));
        if (projectId.HasValue) query = query.Where(v => v.ProjectId == projectId.Value);
        if (status.HasValue) query = query.Where(v => v.Status == status.Value);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(v => v.CreatedAt).ThenBy(v => v.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize).ToListAsync(ct);
        return new(page, pageSize, total, (int)(((long)total + pageSize - 1) / pageSize),
            items.Select(ProjectVerificationMapping.ToResponse).ToList());
    }

    public async Task<ProjectVerificationDetailResponse> GetDetailAsync(Guid verificationId, Guid accountId,
        CancellationToken ct = default) => ProjectVerificationMapping.ToDetailResponse(
            await GetOwnedVerificationAsync(verificationId, accountId, false, ct, allowMembers: true));

    public async Task<VerificationMeetingSlotsResponse> GetAvailableMeetingSlotsAsync(Guid verificationId, Guid accountId,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var verification = await GetOwnedVerificationAsync(verificationId, accountId, false, ct);
        await new VerificationEligibility(db).RequireCaseAsync(verification, ct);
        RequireSchedulable(verification);
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        Require(to > from && to - from <= TimeSpan.FromDays(31), "INVALID_SLOT_RANGE",
            "Provide a date range of at most 31 days.");
        var policy = ProjectVerificationPolicy.Load(configuration);
        var zone = policy.RequireMeetingPolicy();
        var now = DateTimeOffset.UtcNow;
        var calendar = await VerificationAvailabilityCalendar.LoadAsync(db, verification, from, to, ct);
        var slots = calendar.GenerateSlots(policy, from, to, now, zone)
            .Select(s => new VerificationMeetingSlotResponse(s.Start, s.End,
                calendar.Remaining(verification.Project.CreatorId, s.Start, s.End, s.Candidates.Count)))
            .Where(s => s.RemainingCapacity > 0).ToList();
        return new(zone.Id, slots);
    }

    public async Task<ProjectVerificationDetailResponse> ScheduleMeetingAsync(Guid verificationId, Guid accountId,
        ScheduleProjectVerificationRequest request, CancellationToken ct = default)
    {
        if (payments != null)
        {
            var current = await GetOwnedVerificationAsync(verificationId, accountId, false, ct);
            await new VerificationEligibility(db).RequireCaseAsync(current, ct);
            RequireSchedulable(current);
            var pending = current.Transactions.Where(t => t.Status == PaymentStatus.Pending).ToArray();
            if (pending.Length > 0)
            {
                if (current.BookingStatus == VerificationBookingStatus.Held && current.ReservedUntil > DateTimeOffset.UtcNow &&
                    current.ScheduledStartAt == request.StartAt && current.ScheduledEndAt == request.EndAt)
                    return ProjectVerificationMapping.ToDetailResponse(current);
                var available = await GetAvailableMeetingSlotsAsync(verificationId, accountId, request.StartAt, request.EndAt, ct);
                Require(available.Slots.Any(s => s.StartAt == request.StartAt && s.EndAt == request.EndAt),
                    "MEETING_SLOT_UNAVAILABLE", "The requested slot is no longer available.", 409);
                foreach (var payment in pending)
                {
                    var closed = await payments.CloseForRescheduleAsync(verificationId, payment.Id, accountId, ct);
                    Require(closed.Status != PaymentStatus.Success, "BOOKING_ALREADY_PAID", "The schedule cannot be changed after payment.", 409);
                    Require(closed.Status == PaymentStatus.Failed && !closed.RequiresReview && !closed.ReconciliationRequired,
                        "PAYMENT_RECONCILIATION_REQUIRED", "The previous checkout must be closed with a confirmed payment amount before changing the schedule.", 409);
                }
            }
            // A previous reconcile/checkout may have left tracked state in this request scope.
            // Re-read the payment and capacity state inside the final serializable transaction.
            db.ChangeTracker.Clear();
        }
        return await ReserveMeetingAsync(verificationId, accountId, request, ct);
    }

    private Task<ProjectVerificationDetailResponse> ReserveMeetingAsync(Guid verificationId, Guid accountId,
        ScheduleProjectVerificationRequest request, CancellationToken ct) => MutateAsync(async () =>
    {
        var verification = await GetOwnedVerificationAsync(verificationId, accountId, true, ct);
        await new VerificationEligibility(db).RequireCaseAsync(verification, ct);
        RequireSchedulable(verification);
        var start = request.StartAt.ToUniversalTime();
        var end = request.EndAt.ToUniversalTime();
        Require(end > start && end - start <= TimeSpan.FromHours(8), "INVALID_MEETING_SLOT", "Invalid meeting interval.");
        var policy = ProjectVerificationPolicy.Load(configuration);
        var zone = policy.RequireMeetingPolicy();
        var now = DateTimeOffset.UtcNow;
        var holdMinutes = policy.RequireReservationMinutes();
        Require(!verification.Transactions.Any(t => t.Status == PaymentStatus.Pending),
            "PAYMENT_PENDING", "Reconcile the existing checkout before changing or renewing a reservation.", 409);
        Require(policy.GenerateSlots(start, end, now, zone, start, end).Any(s => s.Start == start && s.End == end),
            "INVALID_MEETING_SLOT", "The interval does not match an available slot in the meeting policy.");
        var calendar = await VerificationAvailabilityCalendar.LoadAsync(db, verification, start, end, ct);
        Require(calendar.Remaining(verification.Project.CreatorId, start, end) > 0,
            "MEETING_SLOT_UNAVAILABLE", "The slot is full or conflicts with another meeting of this leader.", 409);
        // Repeating the same active hold cannot extend its deadline indefinitely.
        if (verification.BookingStatus == VerificationBookingStatus.Held && verification.ReservedUntil > now &&
            verification.ScheduledStartAt == start && verification.ScheduledEndAt == end)
            return ProjectVerificationMapping.ToDetailResponse(verification);
        var offered = calendar.GenerateSlots(policy, start, end, now, zone).SingleOrDefault(s => s.Start == start && s.End == end);
        Require(offered.Candidates is { Count: > 0 },
            "INVALID_MEETING_SLOT", "The interval does not match an offered assessor slot.");
        Require(calendar.Remaining(verification.Project.CreatorId, start, end, offered.Candidates.Count) > 0,
            "MEETING_SLOT_UNAVAILABLE", "The slot is no longer available.", 409);
        verification.ReservedVerificatorUserId = offered.Candidates.First();
        verification.ReservationId = Guid.NewGuid();
        verification.BookingStatus = VerificationBookingStatus.Held;
        var expires = now.AddMinutes(holdMinutes);
        verification.ReservedUntil = DateTimeOffset.FromUnixTimeSeconds((expires < start ? expires : start).ToUnixTimeSeconds());
        verification.BookingConfirmedAt = null;
        verification.AssignmentEligibleAt = null;
        verification.ScheduledStartAt = start;
        verification.ScheduledEndAt = end;
        verification.UpdatedAt = now;
        return ProjectVerificationMapping.ToDetailResponse(verification);
    }, ct);

    public Task<ProjectVerificationDetailResponse> CancelAsync(Guid verificationId, Guid accountId,
        CancelProjectVerificationRequest request, CancellationToken ct = default) => MutateAsync(async () =>
    {
        var verification = await GetOwnedVerificationAsync(verificationId, accountId, true, ct);
        RequireMutable(verification);
        Require(!string.IsNullOrWhiteSpace(request.Reason) && request.Reason.Trim().Length <= 2000,
            "INVALID_CANCELLATION_REASON", "Cancellation reason must be between 1 and 2000 characters.");
        verification.BookingStatus = VerificationBookingStatus.Cancelled;
        verification.Status = ProjectVerificationStatus.Cancelled;
        verification.CancellationReason = request.Reason.Trim();
        verification.CancelledAt = DateTimeOffset.UtcNow;
        verification.UpdatedAt = verification.CancelledAt.Value;
        // Cancellation never changes charge status or creates a refund; that policy is intentionally separate.
        return ProjectVerificationMapping.ToDetailResponse(verification);
    }, ct);

    public async Task<VerificationFinalResultResponse> GetFinalResultAsync(Guid verificationId, Guid accountId,
        CancellationToken ct = default)
    {
        var profile = await GetActiveProfileAsync(accountId, ct);
        // Result-only read: do not expose or load the private booking/payment detail.
        var verification = await db.ProjectVerifications.AsNoTracking()
            .Include(v => v.Project).Include(v => v.Assignments).ThenInclude(a => a.Report)
            .AsSplitQuery().FirstOrDefaultAsync(v => v.Id == verificationId, ct)
            ?? throw new ProjectVerificationException("VERIFICATION_NOT_FOUND", "Verification request not found.", 404);
        Require(PublicVerificationReportAccess.CanRead(profile.Account.Role, verification) ||
            await IsActiveMemberAsync(verification.ProjectId, profile.Id, ct),
            "FORBIDDEN", "You do not have access to this verification.", 403);
        return ProjectVerificationMapping.ToFinalResponse(verification)
            ?? throw new ProjectVerificationException("VERIFICATION_RESULT_NOT_AVAILABLE", "No report or final result is available yet.", 404);
    }

    private async Task<UserProfile> GetActiveProfileAsync(Guid accountId, CancellationToken ct)
    {
        var profile = await db.UserProfiles.Include(p => p.Account)
            .FirstOrDefaultAsync(p => p.AccountId == accountId, ct)
            ?? throw new ProjectVerificationException("PROFILE_NOT_FOUND", "User profile not found.", 404);
        Require(profile.Account.Status == AccountStatus.Active, "ACCOUNT_INACTIVE", "Only active accounts can access verification.", 403);
        return profile;
    }

    private Task<bool> IsActiveMemberAsync(Guid projectId, Guid profileId, CancellationToken ct) =>
        ProjectMembership.IsEffectiveMemberAsync(db, projectId, profileId, ct);

    private async Task RequireReadableProjectAsync(Guid projectId, Guid profileId, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new ProjectVerificationException("PROJECT_NOT_FOUND", "Project not found.", 404);
        Require(await IsActiveMemberAsync(projectId, profileId, ct),
            "FORBIDDEN", "Only the project owner or active members can view its verifications.", 403);
    }
    private async Task<Project> GetOwnedProjectAsync(Guid projectId, Guid profileId, CancellationToken ct)
    {
        var project = await VerificationProjectVersions.Projects(db).FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new ProjectVerificationException("PROJECT_NOT_FOUND", "Project not found.", 404);
        Require(project.CreatorId == profileId, "FORBIDDEN", "Only the project record owner can access its verifications.", 403);
        return project;
    }

    private async Task<ProjectVerification> GetOwnedVerificationAsync(Guid verificationId, Guid accountId,
        bool tracked, CancellationToken ct, bool allowMembers = false)
    {
        var profile = await GetActiveProfileAsync(accountId, ct);
        IQueryable<ProjectVerification> query = db.ProjectVerifications.Include(v => v.Project).ThenInclude(p => p.Creator)
            .Include(v => v.Project).ThenInclude(p => p.Specialization)
            .Include(v => v.Assignments).ThenInclude(a => a.Report)

            .Include(v => v.Transactions)
                .ThenInclude(t => t.RefundTransactions).AsSplitQuery();
        if (!tracked) query = query.AsNoTracking();
        var verification = await query.FirstOrDefaultAsync(v => v.Id == verificationId, ct)
            ?? throw new ProjectVerificationException("VERIFICATION_NOT_FOUND", "Verification request not found.", 404);
        Require(verification.Project.CreatorId == profile.Id || (allowMembers &&
            await IsActiveMemberAsync(verification.ProjectId, profile.Id, ct)),
            "FORBIDDEN", "You do not have access to this verification.", 403);
        return verification;
    }

    private static void RequireMutable(ProjectVerification verification)
    {
        Require(verification.Status == ProjectVerificationStatus.Pending && !verification.FinalizedAt.HasValue,
            "INVALID_VERIFICATION_STATE", "Only pending, unfinalized verifications can be changed.", 409);
        Require(verification.Assignments.Count == 0 && !verification.MeetingStartAt.HasValue &&
            !verification.MeetingEndAt.HasValue &&
            (!verification.ScheduledStartAt.HasValue || verification.ScheduledStartAt > DateTimeOffset.UtcNow ||
             verification.BookingStatus is VerificationBookingStatus.Expired ||
             (verification.BookingStatus == VerificationBookingStatus.Held && verification.ReservedUntil <= DateTimeOffset.UtcNow)),
            "VERIFICATION_LOCKED", "The verification cannot be changed after assignment or the scheduled meeting begins.", 409);
    }

    private static void RequireSchedulable(ProjectVerification verification)
    {
        RequireMutable(verification);
        Require(verification.BookingStatus != VerificationBookingStatus.Legacy, "LEGACY_BOOKING_REVIEW_REQUIRED",
            "Review the historical booking before changing its schedule.", 409);
        Require(verification.BookingStatus != VerificationBookingStatus.Confirmed &&
            !verification.Transactions.Any(v => v.Status == PaymentStatus.Success &&
                v.FailureReason != TransactionMapping.DuplicatePaymentReview),
            "BOOKING_ALREADY_PAID", "The schedule cannot be changed after payment.", 409);
    }

    // Run inside payment's Serializable transaction as well: another holder can win at expiry.
    internal async Task<bool> HasConfirmationCapacityAsync(ProjectVerification verification, CancellationToken ct)
    {
        var policy = ProjectVerificationPolicy.Load(configuration);
        policy.RequireMeetingPolicy();
        var leaderId = await db.Projects.Where(p => p.Id == verification.ProjectId).Select(p => p.CreatorId).SingleAsync(ct);
        var calendar = await VerificationAvailabilityCalendar.LoadAsync(db, verification,
            verification.ScheduledStartAt!.Value, verification.ScheduledEndAt!.Value, ct);
        if (calendar.Remaining(leaderId, verification.ScheduledStartAt.Value, verification.ScheduledEndAt.Value) <= 0)
            return false;
        var candidates = calendar.Candidates(verification.ScheduledStartAt.Value, verification.ScheduledEndAt.Value);
        // Keep the resource held at checkout when still eligible. Recheck physical coverage,
        // not the new slot grid, so pre-change reservations can still be confirmed.
        if (!verification.ReservedVerificatorUserId.HasValue || !candidates.Contains(verification.ReservedVerificatorUserId.Value))
            verification.ReservedVerificatorUserId = candidates.First();
        return true;
    }
    private async Task<T> MutateAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            // Serializable protects duplicate creation, eligibility and capacity checks across API instances.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (IsWriteConflict(ex))
        {
            throw new ProjectVerificationException("VERIFICATION_CONFLICT", "Verification data changed concurrently. Reload and try again.", 409);
        }
    }

    private static bool IsWriteConflict(Exception ex) => DatabaseWriteConflicts.IsWriteConflict(ex);

    private static void Require([DoesNotReturnIf(false)] bool condition, string code, string message, int status = 400)
    {
        if (!condition) throw new ProjectVerificationException(code, message, status);
    }
}
