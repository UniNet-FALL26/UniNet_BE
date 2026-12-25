using UniNet.Application.DTOs.Projects;
using UniNet.Domain.Entities;

namespace UniNet.Application;

public static class AssignmentMapping
{
    public static AssignmentResponse ToResponse(VerificationAssignment a) => new(a.Id,
        a.ProjectVerificationId, a.AssignedToUserId, a.AdminId, a.Status, a.AssignedAt,
        a.AssignmentDueAt, a.ReportDueAt, a.ReplacedAt, a.ReplacementReason, a.ReplacedBy?.Id,
        a.CreatedAt, a.UpdatedAt, a.ProjectVerification.ScheduledStartAt,
        a.ProjectVerification.ScheduledEndAt, a.ProjectVerification.MeetingStartAt,
        a.ProjectVerification.MeetingEndAt, a.CompletedAt, a.CancelledReason);

    public static AssignmentProjectResponse ToProjectResponse(Project p, HubProject project) =>
        new(p.Id, p.Title,
            p.ProjectField, p.Description,
            p.Status, ProjectIdentityMapping.LeaderId(p),
            p.ProjectSkills.OrderBy(s => s.Skill.Name).ThenBy(s => s.SkillId)
                .Select(s => new ProjectSkillInfo(s.SkillId, s.Skill.Name,
                    s.Skill.Category?.ToString() ?? string.Empty, s.Skill.IconUrl, null)).ToList(),
            p.Members.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId)
                .Select(m => new ProjectMemberInfo(m.UserId, m.User.FullName, m.User.Nickname,
                    m.User.AvatarUrl, m.Role, m.Status, m.JoinedAt)).ToList(),
            ProjectIdentityMapping.Leader(p),
            p.CreatorId, ProjectIdentityMapping.ExternalDetails(p), SpecializationMapping.ToResponse(p.Specialization),
            project.Details, project.LogoUrl, project.Technologies, project.Recruitment, project.CreatedAt, project.UpdatedAt);

    public static AssignmentDetailResponse ToDetailResponse(VerificationAssignment a, AssignmentProjectResponse project) => new(ToResponse(a),
        project,
        a.Report == null ? null : ProjectVerificationMapping.ToReportResponse(a.Report),
        Services.ProjectAssessmentPolicy.ReadRubric(a.ProjectVerification.AssessmentRubricJson),
        new(a.AssignedToUserId, a.AssignedToUser.FullName, a.AssignedToUser.AvatarUrl, a.AssignedToUser.Nickname), a.ProjectVerification.ProjectSnapshotCapturedAt, a.ProjectVerification.ProjectVersion ?? 1);
}
