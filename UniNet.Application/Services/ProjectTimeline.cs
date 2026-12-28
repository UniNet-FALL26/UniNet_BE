using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

// Timeline dates describe system lifecycle events, not user-editable project content.
internal static class ProjectTimeline
{
    internal static DateOnly Day(DateTimeOffset value) =>
        DateOnly.FromDateTime(value.ToOffset(TimeSpan.FromHours(7)).DateTime);

    internal static DateTimeOffset? CompletionAt(Project project) =>
        project.Status is ProjectStatus.Completed or ProjectStatus.Hidden
            ? project.CompletedAt ?? project.Details?.CompletedAt
            : null;

    internal static void Apply(ProjectDetail details, DateTimeOffset createdAt, DateTimeOffset? completedAt)
    {
        details.StartDate = Day(createdAt);
        details.StartDateIsCreationDate = true;
        details.ActualEndDate = completedAt.HasValue ? Day(completedAt.Value) : null;
        details.CompletedAt = completedAt;
    }
}
