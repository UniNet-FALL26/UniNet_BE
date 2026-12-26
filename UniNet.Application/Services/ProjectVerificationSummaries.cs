using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

internal static class ProjectVerificationSummaries
{
    internal static async Task<Dictionary<Guid, PortfolioProjectVerification>> LoadAsync(
        UniNetDbContext db, Guid[] projectIds, bool finalizedOnly, CancellationToken ct)
    {
        return await LoadCoreAsync(db, projectIds, null, finalizedOnly, ct);
    }

    internal static Task<Dictionary<Guid, PortfolioProjectVerification>> LoadVersionsAsync(
        UniNetDbContext db, Guid[] versionIds, bool finalizedOnly, CancellationToken ct) =>
        LoadCoreAsync(db, [], versionIds, finalizedOnly, ct);

    private static async Task<Dictionary<Guid, PortfolioProjectVerification>> LoadCoreAsync(
        UniNetDbContext db, Guid[] projectIds, Guid[]? versionIds, bool finalizedOnly, CancellationToken ct)
    {
        if (versionIds == null ? projectIds.Length == 0 : versionIds.Length == 0) return new();

        // Only load summary fields, not project snapshots, meeting details or drafts.
        var query = db.ProjectVerifications.AsNoTracking().Where(v => v.Status != ProjectVerificationStatus.Cancelled);
        query = versionIds == null
            ? query.Where(v => projectIds.Contains(v.ProjectId) && (v.ProjectVersion ?? 1) == v.Project.Version &&
                (v.ProjectVersionId.HasValue || !db.ProjectVersions.Any(r => r.ProjectId == v.ProjectId && r.VersionNumber == v.Project.Version)))
            : query.Where(v => v.ProjectVersionId.HasValue && versionIds.Contains(v.ProjectVersionId.Value));
        if (finalizedOnly) query = query.Where(v => v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed);
        var attempts = await query.Select(v => new
        {
            v.Id, v.ProjectId, v.ProjectVersionId, ProjectVersion = v.ProjectVersion ?? 1, v.Status, v.FinalizedAt, v.FinalizedByUserId, v.CreatedAt, v.SubmittedAt
        }).ToListAsync(ct);
        var latest = attempts.GroupBy(v => versionIds == null ? v.ProjectId : v.ProjectVersionId!.Value).Select(g => finalizedOnly
            ? g.OrderByDescending(v => v.FinalizedAt ?? v.SubmittedAt).ThenByDescending(v => v.CreatedAt).ThenBy(v => v.Id).First()
            : g.OrderByDescending(v => v.SubmittedAt).ThenByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).First())
            .ToArray();
        var finalizedIds = latest.Where(v => v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed)
            .Select(v => v.Id).ToArray();
        if (finalizedIds.Length == 0)
            return latest.ToDictionary(v => versionIds == null ? v.ProjectId : v.ProjectVersionId!.Value,
                v => new PortfolioProjectVerification(v.Id, v.Status.ToString(), v.FinalizedAt, ProjectVersion: v.ProjectVersion));
        var assignments = await db.VerificationAssignments.AsNoTracking()
            .Where(a => finalizedIds.Contains(a.ProjectVerificationId) && a.Status == VerificationAssignmentStatus.Completed)
            .Select(a => new
            {
                a.Id, a.ProjectVerificationId, a.AssignedToUserId, a.CompletedAt, a.AssignedAt,
                Assessor = new AssignmentAssigneeResponse(a.AssignedToUserId, a.AssignedToUser.FullName,
                    a.AssignedToUser.AvatarUrl, a.AssignedToUser.Nickname),
                AssessmentJson = a.Report == null ? null : a.Report.AssessmentJson
            }).ToListAsync(ct);
        var byVerification = assignments.ToLookup(a => a.ProjectVerificationId);
        return latest.ToDictionary(v => versionIds == null ? v.ProjectId : v.ProjectVersionId!.Value, v =>
        {
            var assignment = byVerification[v.Id]
                .OrderByDescending(a => a.AssignedToUserId == v.FinalizedByUserId)
                .ThenByDescending(a => a.CompletedAt).ThenByDescending(a => a.AssignedAt).ThenBy(a => a.Id)
                .FirstOrDefault();
            var score = ProjectAssessmentPolicy.ReadResult(assignment?.AssessmentJson)?.TotalScore;
            return new PortfolioProjectVerification(v.Id, v.Status.ToString(), v.FinalizedAt, assignment?.Assessor, score, v.ProjectVersion);
        });
    }
}
