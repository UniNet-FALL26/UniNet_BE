using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application;

public static class ProjectVerificationMapping
{
    public static ProjectVerificationResponse ToResponse(ProjectVerification verification) =>
        ToResponse(verification, Services.VerificationProjectVersions.Read(verification)?.Title ?? verification.Project.Title);

    private static ProjectVerificationResponse ToResponse(ProjectVerification verification, string projectTitle) => new(
        verification.Id, verification.ProjectId, projectTitle, verification.Status,
        verification.SubmittedAt, verification.ScheduledStartAt, verification.ScheduledEndAt,
        verification.CreatedAt, verification.UpdatedAt,
        verification.BookingStatus == VerificationBookingStatus.Held && verification.ReservedUntil <= DateTimeOffset.UtcNow
            ? VerificationBookingStatus.Expired : verification.BookingStatus,
        verification.ReservationId, verification.ReservedUntil, verification.BookingConfirmedAt, verification.AssignmentEligibleAt, MeetingReminder(verification), verification.ProjectVersion ?? 1);

    private static VerificationMeetingReminder? MeetingReminder(ProjectVerification verification) =>
        verification.Status == ProjectVerificationStatus.Pending &&
        verification.BookingStatus == VerificationBookingStatus.Confirmed &&
        verification.MeetingStartAt == null && verification.ScheduledStartAt is { } start &&
        verification.ScheduledEndAt is { } end && end > start && end > DateTimeOffset.UtcNow
            ? new(start.AddMinutes(-30), start, end) : null;

    public static VerificationReportResponse ToReportResponse(VerificationReport report) => new(
        report.Id, report.AssignmentId, report.Findings, report.Recommendations, report.SubmittetAt,
        report.Outcome, Services.ProjectAssessmentPolicy.ReadResult(report.AssessmentJson), report.SubmittedByUserId);

    public static VerificationFinalResultResponse? ToFinalResponse(ProjectVerification verification)
    {
        var reports = verification.Assignments.Where(a => a.Report != null)
            .OrderBy(a => a.Report!.SubmittetAt).ThenBy(a => a.Id)
            .Select(a => ToReportResponse(a.Report!)).ToList();
        return reports.Count > 0 || verification.Status is ProjectVerificationStatus.Verified or ProjectVerificationStatus.Failed
            ? new(verification.Status, verification.FinalizedAt, verification.FinalizedByUserId, reports) : null;
    }

    public static ProjectVerificationDetailResponse ToDetailResponse(ProjectVerification verification,
        AssignmentProjectResponse? currentProject = null)
    {
        var project = ToProjectResponse(verification, currentProject);
        var now = DateTimeOffset.UtcNow;
        var deadline = Services.VerificationReportDeadlines.ForVerification(verification, now);
        return new(ToResponse(verification, project.Title), project, verification.PackageId,
            verification.MeetingStartAt, verification.MeetingEndAt,
            verification.Assignments.OrderBy(a => a.AssignedAt).ThenBy(a => a.Id)
                .Select(a => {
                    var reportDeadline = Services.VerificationReportDeadlines.ForAssignment(a, now);
                    return new VerificationAssignmentResponse(a.Id, a.AssignedToUserId, a.Status, a.AssignedAt,
                    a.Report == null ? null : ToReportResponse(a.Report),
                    Services.ReportService.HasReadableDraft(a, verification), a.CancelledReason, a.UpdatedAt,
                    a.AssignmentDueAt, reportDeadline.DueAt, reportDeadline.IsEstimated, reportDeadline.Reminder,
                    a.CompletedAt, a.ReplacedAt, a.ReplacementReason, a.ReplacedBy?.Id, a.AssignedToUser?.FullName);
                }).ToList(),
            verification.Transactions.OrderBy(v => v.CreatedAt).ThenBy(v => v.Id)
                .Select(v => new VerificationPaymentResponse(v.Id, v.PackageId,
                    v.Status, v.Amount, v.PaidAt,
                    v.RefundTransactions.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
                        .Select(r => new VerificationRefundResponse(r.Id, r.Amount, r.Status, r.Reason,
                            r.Status == PaymentStatus.Success ? r.CompletedAt : null, r.RequestedByUserId, r.RequestedAt, r.RequestSource)).ToList(),
                    v.FailureReason is TransactionMapping.LatePaymentReview or TransactionMapping.BookingPaymentReview or
                        TransactionMapping.DuplicatePaymentReview or "PARTIAL_PAYMENT_REVIEW_REQUIRED", v.FailureReason, v.PaidAmount)).ToList(),
            ToFinalResponse(verification), verification.CancellationReason, verification.CancelledAt,
            Services.ProjectAssessmentPolicy.ReadRubric(verification.AssessmentRubricJson), verification.ProjectSnapshotCapturedAt,
            deadline.DueAt, deadline.IsEstimated, deadline.Reminder);
    }

    private static VerificationProjectResponse ToProjectResponse(ProjectVerification verification, AssignmentProjectResponse? currentProject)
    {
        if ((Services.VerificationProjectVersions.Read(verification) ?? currentProject) is { } snapshot)
            return new(snapshot.Id, snapshot.Title, snapshot.ProjectField, snapshot.Description, snapshot.Status,
                snapshot.LeaderId, snapshot.OwnerUserId, snapshot.Leader, snapshot.ExternalDetails, snapshot.Specialization)
            {
                Skills = snapshot.Skills, Members = snapshot.Members, Details = snapshot.Details,
                LogoUrl = snapshot.LogoUrl, Technologies = snapshot.Technologies, Recruitment = snapshot.Recruitment,
                CreatedAt = snapshot.CreatedAt, UpdatedAt = snapshot.UpdatedAt
            };

        var project = verification.Project;
        return new(project.Id, project.Title, project.ProjectField, project.Description, project.Status,
            ProjectIdentityMapping.LeaderId(project), project.CreatorId, ProjectIdentityMapping.Leader(project),
            ProjectIdentityMapping.ExternalDetails(project), SpecializationMapping.ToResponse(project.Specialization));
    }
}
