using UniNet.Domain.Enums;

using UniNet.Application.DTOs.Projects;

namespace UniNet.Application;

public record CreateAssignmentRequest(Guid ProjectVerificationId, Guid AssignedToUserId);
public record ReplaceVerificatorRequest(Guid AssignedToUserId, string Reason);
public record CancelAssignmentRequest(string Reason);
public enum AssignmentAction { StartMeeting, EndMeeting, Complete }
public record UpdateAssignmentRequest(AssignmentAction Action);
public record AssignmentResponse(Guid Id, Guid ProjectVerificationId, Guid AssignedToUserId,
    Guid? AdminId, VerificationAssignmentStatus Status, DateTimeOffset AssignedAt,
    DateTimeOffset? AssignmentDueAt, DateTimeOffset? ReportDueAt, DateTimeOffset? ReplacedAt,
    string? ReplacementReason, Guid? ReplacedById, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? ScheduledStartAt, DateTimeOffset? ScheduledEndAt,
    DateTimeOffset? MeetingStartAt, DateTimeOffset? MeetingEndAt, DateTimeOffset? CompletedAt = null,
    string? CancelledReason = null)
{
    // Populated for admin's paged assessor history, without loading full reports.
    public Guid? ProjectId { get; init; }
    public string? ProjectTitle { get; init; }
    public Guid? ReportId { get; init; }
    public ProjectVerificationStatus? Outcome { get; init; }
    public decimal? TotalScore { get; init; }
    public bool ReportDueAtIsEstimated { get; init; }
    public VerificationReportReminder? ReportReminder { get; init; }
}
public record AssignmentProjectResponse(Guid Id, string Title, string ProjectField, string Description,
    ProjectStatus Status, Guid? LeaderId, List<ProjectSkillInfo> Skills, List<ProjectMemberInfo> Members,
    ProjectLeaderInfo? Leader, Guid? OwnerUserId = null,
    UniNet.Application.DTOs.Projects.ExternalProjectDraftData? ExternalDetails = null,
    SpecializationResponse? Specialization = null, HubDetails? Details = null,
    string? LogoUrl = null, string[]? Technologies = null, HubRecruitment? Recruitment = null,
    DateTimeOffset? CreatedAt = null, DateTimeOffset? UpdatedAt = null);
public record AssignmentAssigneeResponse(Guid UserId, string FullName, string? AvatarUrl, string Nickname);
public record AssignmentDetailResponse(AssignmentResponse Assignment, AssignmentProjectResponse Project,
    VerificationReportResponse? Report,
    AssessmentRubric? AssessmentRubric = null, AssignmentAssigneeResponse? AssignedToUser = null, DateTimeOffset? ProjectSnapshotCapturedAt = null, int? ProjectVersion = null);
public record AssignmentsResponse(int Page, int PageSize, int TotalItems, int TotalPages,
    List<AssignmentResponse> Assignments);
public record SuitableVerificatorResponse(Guid UserId, string FullName);
