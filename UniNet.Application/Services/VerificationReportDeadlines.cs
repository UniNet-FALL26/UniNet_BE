using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

// A planned meeting end is only an estimate. Only a recorded deadline or actual
// meeting end is authoritative and may trigger a report reminder.
internal static class VerificationReportDeadlines
{
    internal const int ReportHours = 48;
    internal const int ReminderHours = 24;
    internal record Deadline(DateTimeOffset? DueAt, bool IsEstimated, VerificationReportReminder? Reminder);

    internal static Deadline ForAssignment(VerificationAssignment assignment, DateTimeOffset now) =>
        Resolve(assignment.Id, assignment.Status, assignment.AssignedAt, assignment.ReportDueAt,
            assignment.ProjectVerification.MeetingEndAt, assignment.ProjectVerification.ScheduledEndAt,
            assignment.ReplacedAt, assignment.CompletedAt, assignment.ProjectVerification.Status,
            assignment.ProjectVerification.FinalizedAt != null, assignment.Report != null, now);

    internal static Deadline Resolve(Guid id, VerificationAssignmentStatus status, DateTimeOffset assignedAt,
        DateTimeOffset? savedDueAt, DateTimeOffset? meetingEndAt, DateTimeOffset? scheduledEndAt,
        DateTimeOffset? replacedAt, DateTimeOffset? completedAt, ProjectVerificationStatus verificationStatus,
        bool finalized, bool hasReport, DateTimeOffset now)
    {
        // A cancelled/replaced assignment must not inherit the replacement's deadline.
        var cancelled = status == VerificationAssignmentStatus.Cancelled || replacedAt != null;
        var dueAt = savedDueAt;
        if (dueAt == null && !cancelled && meetingEndAt is { } actualEnd)
            dueAt = (assignedAt > actualEnd ? assignedAt : actualEnd).AddHours(ReportHours);
        var estimated = dueAt == null && !cancelled && scheduledEndAt != null;
        if (estimated) dueAt = scheduledEndAt!.Value.AddHours(ReportHours);
        var reminder = dueAt.HasValue && !estimated && !cancelled && !hasReport && completedAt == null && !finalized &&
            verificationStatus == ProjectVerificationStatus.Pending &&
            status is VerificationAssignmentStatus.Assigned or VerificationAssignmentStatus.Overdue
                ? new VerificationReportReminder(id, dueAt.Value.AddHours(-ReminderHours), dueAt.Value, now >= dueAt.Value)
                : null;
        return new(dueAt, estimated, reminder);
    }

    internal static Deadline ForVerification(ProjectVerification verification, DateTimeOffset now)
    {
        var assignment = verification.Assignments.Where(a => a.ReplacedAt == null && a.Status != VerificationAssignmentStatus.Cancelled)
            .OrderByDescending(a => a.Report != null).ThenByDescending(a => a.AssignedAt).ThenBy(a => a.Id).FirstOrDefault();
        if (assignment != null) return ForAssignment(assignment, now);
        if (verification.Status == ProjectVerificationStatus.Cancelled) return new(null, false, null);
        if (verification.MeetingEndAt is { } actualEnd) return new(actualEnd.AddHours(ReportHours), false, null);
        if (verification.ScheduledEndAt is { } scheduledEnd && verification.BookingStatus is VerificationBookingStatus.Confirmed or VerificationBookingStatus.Legacy)
            return new(scheduledEnd.AddHours(ReportHours), true, null);
        return new(null, false, null);
    }
}
