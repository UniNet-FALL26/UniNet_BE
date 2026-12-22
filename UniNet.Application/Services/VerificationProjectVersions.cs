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
        var verifications = await db.ProjectVerifications.Where(v => v.ProjectId == projectId &&
            (v.Status == ProjectVerificationStatus.Pending || v.ProjectSnapshotJson == null)).ToListAsync(ct);
        if (verifications.Any(v => v.Status == ProjectVerificationStatus.Pending))
            throw new ProjectException("PROJECT_VERIFICATION_IN_PROGRESS",
                "Dự án đang được thẩm định. Bạn có thể chỉnh sửa sau khi yêu cầu kết thúc.", 409);

        if (verifications.Count == 0) return;
        // Legacy cases have no submission-time snapshot. Preserve their last available content before editing.
        var project = await Projects(db).AsNoTracking().SingleAsync(p => p.Id == projectId, ct);
        var snapshot = await CaptureAsync(db, project, ct);
        var capturedAt = DateTimeOffset.UtcNow;
        foreach (var verification in verifications)
        {
            verification.ProjectSnapshotJson = snapshot;
            verification.ProjectSnapshotCapturedAt = capturedAt;
        }
    }
}
