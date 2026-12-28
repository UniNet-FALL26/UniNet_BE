using UniNet.Domain.Enums;

namespace UniNet.Application;

public record CreateProjectVerificationRequest(Guid PackageId);
public record ScheduleProjectVerificationRequest(DateTimeOffset StartAt, DateTimeOffset EndAt);
public record CancelProjectVerificationRequest(string Reason);

public record ProjectVerificationResponse(Guid Id, Guid ProjectId, string ProjectTitle,
    ProjectVerificationStatus Status, DateTimeOffset SubmittedAt, DateTimeOffset? ScheduledStartAt,
    DateTimeOffset? ScheduledEndAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    VerificationBookingStatus BookingStatus = VerificationBookingStatus.None, Guid? ReservationId = null,
    DateTimeOffset? ReservedUntil = null, DateTimeOffset? BookingConfirmedAt = null, DateTimeOffset? AssignmentEligibleAt = null, VerificationMeetingReminder? MeetingReminder = null, int? ProjectVersion = null);
public record VerificationMeetingReminder(DateTimeOffset RemindAt, DateTimeOffset StartAt, DateTimeOffset EndAt);
public record VerificationReportReminder(Guid AssignmentId, DateTimeOffset RemindAt, DateTimeOffset DueAt, bool IsOverdue);
public record ProjectVerificationsResponse(int Page, int PageSize, int TotalItems, int TotalPages,
    List<ProjectVerificationResponse> Verifications);
public record VerificationProjectResponse(Guid Id, string Title, string ProjectField, string Description,
    ProjectStatus Status, Guid? LeaderId, Guid? OwnerUserId = null,
    ProjectLeaderInfo? Leader = null,
    UniNet.Application.DTOs.Projects.ExternalProjectDraftData? ExternalDetails = null,
    SpecializationResponse? Specialization = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProjectSkillInfo>? Skills { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProjectMemberInfo>? Members { get; init; }
    public DTOs.Projects.HubDetails? Details { get; init; }
    public string? LogoUrl { get; init; }
    public string[]? Technologies { get; init; }
    public DTOs.Projects.HubRecruitment? Recruitment { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}
public record VerificationReportResponse(Guid Id, Guid AssignmentId, string? Findings,
    string? Recommendations, DateTimeOffset SubmittedAt,
    ProjectVerificationStatus? Outcome = null, ProjectAssessmentResult? Assessment = null, Guid? SubmittedByUserId = null);
public record VerificationAssignmentResponse(Guid Id, Guid AssignedToUserId, VerificationAssignmentStatus Status,
    DateTimeOffset AssignedAt, VerificationReportResponse? Report, bool HasReportDraft = false, string? CancelledReason = null, DateTimeOffset? UpdatedAt = null,
    DateTimeOffset? AssignmentDueAt = null, DateTimeOffset? ReportDueAt = null, bool ReportDueAtIsEstimated = false,
    VerificationReportReminder? ReportReminder = null, DateTimeOffset? CompletedAt = null,
    DateTimeOffset? ReplacedAt = null, string? ReplacementReason = null, Guid? ReplacedById = null, string? AssignedToFullName = null);
public record VerificationPaymentResponse(Guid TransactionId, Guid PackageId, PaymentStatus Status,
    decimal Amount, DateTimeOffset? PaidAt, List<VerificationRefundResponse> Refunds,
    bool RequiresManualReview = false, string? FailureReason = null, decimal? PaidAmount = null)
{
    public decimal? RemainingAmount => PaidAmount.HasValue ? Math.Max(0, Amount - PaidAmount.Value) : null;
    public decimal? ExcessAmount => PaidAmount.HasValue ? Math.Max(0, PaidAmount.Value - Amount) : null;
}
public record VerificationRefundResponse(Guid Id, decimal Amount, PaymentStatus Status, string Reason,
    DateTimeOffset? CompletedAt, Guid? RequestedByUserId = null, DateTimeOffset? RequestedAt = null,
    RefundRequestSource RequestSource = RefundRequestSource.LegacyUnknown);
public record VerificationFinalResultResponse(ProjectVerificationStatus Status, DateTimeOffset? FinalizedAt,
    Guid? FinalizedByUserId, List<VerificationReportResponse> Reports);
public record ProjectVerificationDetailResponse(ProjectVerificationResponse Verification,
    VerificationProjectResponse Project, Guid PackageId,
    DateTimeOffset? MeetingStartAt, DateTimeOffset? MeetingEndAt,
    List<VerificationAssignmentResponse> Assignments, List<VerificationPaymentResponse> Payments,
    VerificationFinalResultResponse? FinalResult, string? CancellationReason, DateTimeOffset? CancelledAt,
    AssessmentRubric? AssessmentRubric = null, DateTimeOffset? ProjectSnapshotCapturedAt = null,
    DateTimeOffset? ReportDueAt = null, bool ReportDueAtIsEstimated = false, VerificationReportReminder? ReportReminder = null);
public record VerificationMeetingSlotResponse(DateTimeOffset StartAt, DateTimeOffset EndAt, int RemainingCapacity);
public record VerificationMeetingSlotsResponse(string TimeZoneId, List<VerificationMeetingSlotResponse> Slots);
