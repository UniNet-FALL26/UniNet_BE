using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

internal static class VerificationProjectVersions
{
    public static IQueryable<Project> Projects(UniNetDbContext db) => db.Projects
        .Include(p => p.Creator).Include(p => p.Specialization)
        .Include(p => p.Details).Include(p => p.Recruitment)
        .Include(p => p.Members).ThenInclude(m => m.User).AsSplitQuery();

    public static async Task<string> CaptureAsync(UniNetDbContext db, Project project, CancellationToken ct)
    {
        var hub = ProjectHubService.Map(project, project.CreatorId, null);
        var projects = await ProjectHubService.WithUploadMetadata(db, [hub], ct);
        return JsonSerializer.Serialize(AssignmentMapping.ToProjectResponse(project, projects[0]));
    }

    public static AssignmentProjectResponse? Read(ProjectVerification verification) =>
        verification.ProjectSnapshotJson is { } json
            ? JsonSerializer.Deserialize<AssignmentProjectResponse>(json) : null;

    public static async Task PrepareEditAsync(UniNetDbContext db, Guid projectId, CancellationToken ct)
    {
        if (await db.Projects.AnyAsync(p => p.Id == projectId && p.Status == ProjectStatus.Hidden, ct))
            throw new ProjectException("PROJECT_HIDDEN", "Hidden projects cannot be modified.", 409);
        if (await db.ProjectVerifications.AnyAsync(v => v.ProjectId == projectId &&
            v.Status == ProjectVerificationStatus.Pending, ct))
            throw new ProjectException("PROJECT_VERIFICATION_IN_PROGRESS",
                "The project cannot be modified while verification is pending.", 409);
        // Never manufacture a historical snapshot from today's project content.
    }

    private static bool IsChanged(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, params string[] fields)
    {
        if (entry.State == EntityState.Added || entry.State == EntityState.Deleted) return true;
        return fields.Any(field =>
        {
            var property = entry.Property(field);
            if (!property.IsModified) return false;
            if (property.OriginalValue is string before && property.CurrentValue is string after &&
                (before.StartsWith("[") || before.StartsWith("{")) && (after.StartsWith("[") || after.StartsWith("{")))
            {
                try { return !System.Text.Json.Nodes.JsonNode.DeepEquals(
                    System.Text.Json.Nodes.JsonNode.Parse(before), System.Text.Json.Nodes.JsonNode.Parse(after)); }
                catch (JsonException) { }
            }
            return !Equals(property.OriginalValue, property.CurrentValue);
        });
    }

    // Call within the same serializable transaction as the content change, before SaveChanges.
    public static async Task AdvanceIfChangedAsync(UniNetDbContext db, Project project, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var relevantChange = IsChanged(db.Entry(project), nameof(Project.Title), nameof(Project.Description),
            nameof(Project.ProjectField), nameof(Project.SpecializationId), nameof(Project.Technologies),
            nameof(Project.ExternalDetailsJson), nameof(Project.ExternalLeaderName), nameof(Project.SubmitterIsLeader),
            nameof(Project.SubmitterRole), nameof(Project.SubmitterContribution), nameof(Project.ImplementationStartDate),
            nameof(Project.ImplementationEndDate))
            || db.ChangeTracker.Entries<ProjectDetail>().Any(e => e.Entity.ProjectId == project.Id &&
                IsChanged(e, nameof(ProjectDetail.Description), nameof(ProjectDetail.Features), nameof(ProjectDetail.Results),
                    nameof(ProjectDetail.Documents), nameof(ProjectDetail.Media), nameof(ProjectDetail.Links),
                    nameof(ProjectDetail.StartDate), nameof(ProjectDetail.ActualEndDate)))
            || db.ChangeTracker.Entries<ProjectMember>().Any(e => e.Entity.ProjectId == project.Id &&
                IsChanged(e, nameof(ProjectMember.Role), nameof(ProjectMember.Status), nameof(ProjectMember.PositionId), nameof(ProjectMember.LeftAt)));
        if (!relevantChange) return;
        await PrepareEditAsync(db, project.Id, ct);
        if (await db.ProjectVerifications.AnyAsync(v => v.ProjectId == project.Id && v.ProjectVersion == project.Version &&
            v.FinalizedAt != null && (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed), ct))
            project.Version = checked(project.Version + 1);
    }
}