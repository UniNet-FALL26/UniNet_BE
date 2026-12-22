using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Domain;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class NotificationTargets(UniNetDbContext db, NotificationService notifications)
{
    public async Task<string?> ResolveAsync(Guid accountId, Guid notificationId, CancellationToken ct)
    {
        var n = await notifications.GetOwnedAsync(accountId, notificationId, ct);
        var account = await notifications.ActiveAccountAsync(accountId, ct);
        var profileId = await db.UserProfiles.Where(p => p.AccountId == accountId).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
        if (n.TargetId is not Guid id)
        {
            if (account.Role == AccountRole.Assessor && n.TargetUrl is "/assessor/projects" or "/verificator/projects") return "/assessor-assessments";
            return NotificationService.IsSafeUrl(n.TargetUrl) ? n.TargetUrl : null;
        }
        var staff = account.Role is AccountRole.Admin or AccountRole.Moderator or AccountRole.Assessor or AccountRole.Verifier or AccountRole.Accountant;
        string? url = null;
        switch (n.TargetType) {
            case "Friendship":
                if (account.Role == AccountRole.Student && await db.Friendships.AnyAsync(f => f.Id == id && (f.RequesterAccountId == accountId || f.ReceiverAccountId == accountId), ct))
                    url = "/profile/friends";
                break;
            case "User":
                if (id == accountId) url = account.Role == AccountRole.Partner ? "/(company)/profile" : "/settings?account=1";
                else if (await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.UsersDetail, ct) && await db.Accounts.AnyAsync(a => a.Id == id, ct))
                    url = $"/{account.Role.ToString().ToLowerInvariant()}/users/{id}";
                break;
            case "ContentReport":
                if (await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.CommunityReview, ct) &&
                    await db.ContentReports.AnyAsync(r => r.Id == id && (db.CommunityPosts.Any(p => p.Id == r.PostId) || db.Projects.Any(p => p.Id == r.ProjectId)), ct))
                    url = account.Role == AccountRole.Admin ? "/admin/community-posts" : "/moderator/community-posts";
                break;
            case "UserVerification": case "PartnerVerification":
                var verification = await db.UserVerifications.AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, ct);
                if (verification == null) break;
                var partnerVerification = verification.VerificationType == VerificationType.Partner;
                if (verification.UserId == profileId) url = account.Role == AccountRole.Partner ? "/(company)/verification" : "/settings?account=1";
                else if (await NotificationPermissionPolicy.HasAsync(db, accountId,
                    partnerVerification ? NotificationPermissionPolicy.PartnerVerificationReview : NotificationPermissionPolicy.StudentVerificationReview, ct))
                    url = partnerVerification
                        ? $"/{account.Role.ToString().ToLowerInvariant()}/partner-verifications/{id}"
                        : $"/{account.Role.ToString().ToLowerInvariant()}/student-verifications/{id}";
                break;
            case "JobApplication":
                var application = await db.JobApplications.Include(a => a.Job).AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                if (application == null) break;
                if (application.StudentUserId == profileId) url = $"/opportunities?tab=applications&jobId={application.JobId}";
                else if (application.Job.PartnerId == profileId) url = $"/(company)/job-detail?jobId={application.JobId}";
                break;
            case "JobPosting":
                var job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct);
                if (job == null) break;
                if (job.PartnerId == profileId) url = "/(company)/jobs";
                else if (account.Role == AccountRole.Student &&
                    (job.Status == (short)PartnerJobStatus.Published && (job.StartAt == null || job.StartAt <= DateTimeOffset.UtcNow) &&
                        (job.Deadline == null || job.Deadline > DateTimeOffset.UtcNow) ||
                     await db.JobApplications.AnyAsync(a => a.StudentUserId == profileId && a.JobId == job.Id, ct))) url = $"/opportunities?jobId={id}";
                else if (await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.RecruitmentReview, ct))
                    url = account.Role == AccountRole.Admin ? "/admin/job-postings" : "/moderator/job-postings";
                break;
            case "ProjectInvitation":
                var invitation = await db.ProjectJoinRequests.Where(i => i.RequestType == ProjectRequestType.Invite).AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && (i.UserId == profileId || i.InviterId == profileId), ct);
                if (invitation != null && await db.Projects.AnyAsync(p => p.Id == invitation.ProjectId, ct)) url = $"/group/{invitation.ProjectId}";
                break;
            case "Task":
                // Task storage has been retired; historical notifications remain readable.
                break;
            case "ProjectVerification":
                var projectVerification = await db.ProjectVerifications.AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, ct);
                if (projectVerification == null) break;
                if (staff && await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.EvidenceReview, ct))
                {
                    if (account.Role == AccountRole.Assessor)
                    {
                        var ownAssignment = await db.VerificationAssignments.AsNoTracking().Where(a => a.ProjectVerificationId == id && a.AssignedToUserId == profileId)
                            .OrderByDescending(a => a.AssignedAt).ThenBy(a => a.Id).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
                        url = ownAssignment is Guid ownId ? $"/assessor-assessments/{ownId}" : null;
                    }
                    else url = "/admin/projects";
                }
                else if (await IsMemberAsync(projectVerification.ProjectId, profileId, ct)) url = $"/group/verification/{projectVerification.ProjectId}";
                break;
            case "ProjectModeration":
                var moderation = await db.ProjectModerations.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id &&
                    m.Purpose == UniNet.Domain.Enums.ProjectModerationPurpose.ProjectSubmission, ct);
                if (moderation == null) break;
                if (staff && await NotificationPermissionPolicy.HasAsync(db, accountId, NotificationPermissionPolicy.ProjectReview, ct))
                    url = account.Role == AccountRole.Admin ? "/admin/projects" : "/moderator/projects";
                else if (await IsMemberAsync(moderation.ProjectId, profileId, ct)) url = $"/group/{moderation.ProjectId}";
                break;
            case "Project":
                if (await db.Projects.AnyAsync(p => p.Id == id, ct) &&
                    (await IsMemberAsync(id, profileId, ct) || await db.ProjectJoinRequests.AnyAsync(j => j.ProjectId == id && j.UserId == profileId, ct))) url = $"/group/{id}";
                break;
        }
        if (url == null) throw new ProjectVerificationException("TARGET_UNAVAILABLE", "Nội dung đã bị xóa hoặc bạn không còn quyền truy cập.", 404);
        return url;
    }

    private async Task<bool> IsMemberAsync(Guid projectId, Guid? profileId, CancellationToken ct) =>
        profileId is Guid id && await ProjectMembership.IsEffectiveMemberAsync(db, projectId, id, ct);
}
