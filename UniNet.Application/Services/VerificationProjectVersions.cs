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

    public static async Task<ProjectVersion> EnsureCurrentAsync(UniNetDbContext db, Guid projectId, Guid actorId, CancellationToken ct)
    {
        var project = await Projects(db).AsNoTracking().SingleAsync(p => p.Id == projectId, ct);
        var existing = await db.ProjectVersions.SingleOrDefaultAsync(v => v.ProjectId == projectId && v.VersionNumber == project.Version, ct);
        if (existing != null) return existing;
        if (project.Status != ProjectStatus.Completed)
            throw new ProjectException("PROJECT_NOT_COMPLETED", "Only a completed project can publish a version.", 409);
        var version = new ProjectVersion
        {
            ProjectId = projectId, VersionNumber = project.Version, CreatedByUserId = actorId,
            CreatedAt = DateTimeOffset.UtcNow, SnapshotJson = await CaptureAsync(db, project, ct)
        };
        db.ProjectVersions.Add(version);
        await db.SaveChangesAsync(ct);
        return version;
    }

    public static AssignmentProjectResponse Read(ProjectVersion version) =>
        JsonSerializer.Deserialize<AssignmentProjectResponse>(version.SnapshotJson)
        ?? throw new ProjectException("PROJECT_VERSION_NOT_FOUND", "Snapshot is unavailable.", 404);

    public static async Task PrepareEditAsync(UniNetDbContext db, Guid projectId, CancellationToken ct, Guid? hiddenOwnerEditorId = null)
    {
        var hidden = await db.Projects.Where(p => p.Id == projectId && p.Status == ProjectStatus.Hidden)
            .Select(p => (Guid?)p.CreatorId).SingleOrDefaultAsync(ct);
        if (hidden.HasValue && !hiddenOwnerEditorId.HasValue)
            throw new ProjectException("PROJECT_HIDDEN", "This operation is unavailable for hidden projects.", 409);
        if (hidden.HasValue && hidden != hiddenOwnerEditorId)
            throw new ProjectException("FORBIDDEN", "Only the project creator can edit a hidden project.", 403);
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
    public static async Task AdvanceIfChangedAsync(UniNetDbContext db, Project project, CancellationToken ct, Guid? actorId = null,
        bool allowHiddenOwnerEdit = false)
    {
        db.ChangeTracker.DetectChanges();
        var relevantChange = IsChanged(db.Entry(project), nameof(Project.Title), nameof(Project.Description),
            nameof(Project.ProjectField), nameof(Project.SpecializationId), nameof(Project.Technologies), nameof(Project.LogoUrl),
            nameof(Project.ExternalDetailsJson), nameof(Project.ExternalLeaderName), nameof(Project.SubmitterIsLeader),
            nameof(Project.SubmitterRole), nameof(Project.SubmitterContribution), nameof(Project.ImplementationStartDate),
            nameof(Project.ImplementationEndDate))
            || db.ChangeTracker.Entries<ProjectDetail>().Any(e => e.Entity.ProjectId == project.Id &&
                IsChanged(e, nameof(ProjectDetail.Description), nameof(ProjectDetail.Features), nameof(ProjectDetail.Results),
                    nameof(ProjectDetail.Documents), nameof(ProjectDetail.Media), nameof(ProjectDetail.Links)))
            || db.ChangeTracker.Entries<ProjectMember>().Any(e => e.Entity.ProjectId == project.Id &&
                IsChanged(e, nameof(ProjectMember.Role), nameof(ProjectMember.Status), nameof(ProjectMember.PositionId), nameof(ProjectMember.LeftAt)));
        if (!relevantChange) return;
        await PrepareEditAsync(db, project.Id, ct, allowHiddenOwnerEdit ? actorId : null);
        var before = await Projects(db).AsNoTracking().SingleAsync(p => p.Id == project.Id, ct);
        if (before.Status != ProjectStatus.Completed) return;
        // A version is an assessment cycle, not an individual save. Only an
        // official terminal decision on the CURRENT number seals that cycle.
        // A cancelled request does not seal it, and a pending request is
        // already protected by PrepareEditAsync above.
        var finalized = await db.ProjectVerifications.AnyAsync(v => v.ProjectId == project.Id &&
            (v.ProjectVersion ?? 1) == before.Version &&
            (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed), ct);
        var current = await db.ProjectVersions.SingleOrDefaultAsync(v => v.ProjectId == project.Id && v.VersionNumber == before.Version, ct);
        if (finalized)
        {
            // Preserve the sealed release (and its ID) for assessments and CVs.
            // Legacy projects may not yet have materialized the pre-edit version.
            if (current == null)
            {
                db.ProjectVersions.Add(new ProjectVersion
                {
                    ProjectId = before.Id, VersionNumber = before.Version, CreatedByUserId = before.CreatorId,
                    CreatedAt = DateTimeOffset.UtcNow, SnapshotJson = await CaptureAsync(db, before, ct)
                });
            }
            project.Version = checked(before.Version + 1);
            await db.SaveChangesAsync(ct);
            await EnsureCurrentAsync(db, project.Id, actorId ?? project.CreatorId, ct);
            return;
        }

        // Until an assessment is finalized, all actual content changes belong
        // to the same version. Refresh only its canonical snapshot, not any
        // verification request's independently captured historical snapshot.
        await db.SaveChangesAsync(ct);
        if (current == null)
        {
            await EnsureCurrentAsync(db, project.Id, actorId ?? project.CreatorId, ct);
            return;
        }
        var saved = await Projects(db).AsNoTracking().SingleAsync(p => p.Id == project.Id, ct);
        current.SnapshotJson = await CaptureAsync(db, saved, ct);
        await db.SaveChangesAsync(ct);
    }
}
