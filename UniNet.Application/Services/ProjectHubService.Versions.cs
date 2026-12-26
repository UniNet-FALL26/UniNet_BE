using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

public sealed record ProjectVersionItem(int Version, bool IsCurrent, string VerificationStatus,
    Guid? VerificationId, int VerificationCount, decimal? TotalScore, DateTimeOffset? FinalizedAt,
    DateTimeOffset? VerifiedAt, DateTimeOffset? SnapshotCapturedAt, Guid? ProjectVersionId = null);
public sealed record ProjectVersionHistory(Guid ProjectId, int CurrentVersion, int? LatestVerifiedVersion,
    int LegacyVerificationCount, ProjectVersionItem[] Items, int TotalVersions, int Page, int PageSize);
public sealed record ProjectVersionDetail(Guid ProjectVersionId, Guid ProjectId, int Version, int CurrentVersion, AssignmentProjectResponse Project, PortfolioProjectVerification? Verification, DateTimeOffset CreatedAt);
public sealed record ProjectVersionChange(string Field, JsonNode? Before, JsonNode? After);
public sealed record ProjectVersionComparison(Guid ProjectId, int Version, int? PreviousVersion,
    AssignmentProjectResponse Project, DateTimeOffset? CapturedAt, ProjectVersionChange[] Changes,
    bool ComparisonAvailable = true);

public sealed partial class ProjectHubService
{
    private async Task<Project> HistoryProject(Guid id, Guid accountId, CancellationToken ct)
    {
        var actor = await db.UserProfiles.Include(u => u.Account).SingleOrDefaultAsync(u => u.AccountId == accountId && u.Account.Status == AccountStatus.Active, ct)
            ?? throw new ProjectException("FORBIDDEN", "An active account is required.", 403);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new ProjectException("PROJECT_NOT_FOUND", "Project not found.", 404);
        var member = actor.Account.Role == AccountRole.Student && await ProjectMembership.IsEffectiveMemberAsync(db, id, actor.Id, ct);
        var assigned = actor.Account.Role == AccountRole.Assessor && await IsAssignedAsync(id, actor.Id, ct);
        if (!member && !assigned)
            throw new ProjectException("FORBIDDEN", "Only active project members and assigned assessors can view version history.", 403);
        return project;
    }

    private Task<bool> IsAssignedAsync(Guid id, Guid assessorId, CancellationToken ct) =>
        db.VerificationAssignments.AnyAsync(a => a.ProjectVerification.ProjectId == id &&
            a.AssignedToUserId == assessorId && a.ReplacedAt == null && a.Status != VerificationAssignmentStatus.Cancelled, ct);

    public async Task<ProjectVersionDetail> VersionDetailAsync(Guid id, int version, Guid accountId, CancellationToken ct)
    {
        var actor = await db.UserProfiles.Include(u => u.Account).SingleOrDefaultAsync(u => u.AccountId == accountId && u.Account.Status == AccountStatus.Active, ct)
            ?? throw new ProjectException("FORBIDDEN", "An active account is required.", 403);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new ProjectException("PROJECT_NOT_FOUND", "Project not found.", 404);
        var member = actor.Account.Role == AccountRole.Student && await ProjectMembership.IsEffectiveMemberAsync(db, id, actor.Id, ct);
        var assigned = actor.Account.Role == AccountRole.Assessor && await IsAssignedAsync(id, actor.Id, ct);
        var publicViewer = (actor.Account.Role is AccountRole.Student or AccountRole.Partner) &&
            project.Visibility == ProjectVisibility.Public && project.Status == ProjectStatus.Completed;
        if (!member && !assigned && !publicViewer && actor.Account.Role != AccountRole.Admin)
            throw new ProjectException("PROJECT_NOT_FOUND", "Project not found.", 404);
        var release = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.ProjectId == id && v.VersionNumber == version, ct)
            ?? throw new ProjectException("PROJECT_VERSION_NOT_FOUND", "Version snapshot is unavailable.", 404);
        var summary = await ProjectVerificationSummaries.LoadVersionsAsync(db, [release.Id], true, ct);
        return new(release.Id, id, version, project.Version, VerificationProjectVersions.Read(release),
            summary.GetValueOrDefault(release.Id), release.CreatedAt);
    }

    public async Task<ProjectVersionHistory> VersionsAsync(Guid id, Guid accountId, int page, int pageSize, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var project = await HistoryProject(id, accountId, ct);
        if (project.Status == ProjectStatus.Completed && !await db.ProjectVersions.AnyAsync(v => v.ProjectId == id && v.VersionNumber == project.Version, ct))
            await VerificationProjectVersions.EnsureCurrentAsync(db, id, project.CreatorId, ct);
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 50);
        var cases = db.ProjectVerifications.AsNoTracking().Where(v => v.ProjectId == id);
        var releases = db.ProjectVersions.AsNoTracking().Where(v => v.ProjectId == id);
        var versions = cases.Select(v => v.ProjectVersion ?? 1).Union(releases.Select(v => v.VersionNumber))
            .Union(db.Projects.Where(p => p.Id == id).Select(p => p.Version));
        var total = await versions.CountAsync(ct);
        var numbers = await versions.OrderByDescending(v => v)
            .Skip((int)Math.Min((long)(page-1)*pageSize, int.MaxValue)).Take(pageSize).ToArrayAsync(ct);
        var attempts = await cases.Where(v => numbers.Contains(v.ProjectVersion ?? 1))
            .Select(v => new { v.Id, Version = v.ProjectVersion ?? 1, v.Status, v.FinalizedAt,
                v.ProjectVersionId, v.ProjectSnapshotCapturedAt, v.SubmittedAt, v.CreatedAt }).ToListAsync(ct);
        var grouped = attempts.ToLookup(v => v.Version);
        var releaseIds = await releases.Where(v => numbers.Contains(v.VersionNumber)).ToDictionaryAsync(v => v.VersionNumber, v => v.Id, ct);
        var selected = numbers.Select(number => new
        {
            Number = number,
            Latest = grouped[number].Where(v => v.Status != ProjectVerificationStatus.Cancelled &&
                (!releaseIds.TryGetValue(number, out var releaseId) || v.ProjectVersionId == releaseId))
                .OrderByDescending(v => v.SubmittedAt).ThenByDescending(v => v.CreatedAt).ThenBy(v => v.Id).FirstOrDefault(),
            Count = grouped[number].Count()
        }).ToArray();
        var finalizedIds = selected.Where(v => v.Latest?.Status is ProjectVerificationStatus.Verified or ProjectVerificationStatus.Failed).Select(v => v.Latest!.Id).ToArray();
        var reports = await db.VerificationReports.AsNoTracking().Where(r => r.ProjectVerificationId.HasValue &&
            finalizedIds.Contains(r.ProjectVerificationId.Value))
            .Select(r => new { Id = r.ProjectVerificationId!.Value, r.AssessmentJson }).ToDictionaryAsync(r => r.Id, ct);
        var official = await cases.Where(v => (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed) &&
            (!releases.Any(r => r.VersionNumber == (v.ProjectVersion ?? 1)) || v.ProjectVersionId != null))
            .Select(v => new { v.Id, Version = v.ProjectVersion ?? 1, v.Status, v.FinalizedAt, v.SubmittedAt, v.CreatedAt }).ToListAsync(ct);
        var latestVerified = official.GroupBy(v => v.Version)
            .Select(g => g.OrderByDescending(v => v.FinalizedAt ?? v.SubmittedAt).ThenByDescending(v => v.CreatedAt).ThenBy(v => v.Id).First())
            .Where(v => v.Status == ProjectVerificationStatus.Verified).Select(v => (int?)v.Version).DefaultIfEmpty(null).Max();
        var result = new ProjectVersionHistory(id, project.Version, latestVerified, 0, selected.Select(v =>
        {
            var latest = v.Latest;
            var score = latest == null ? null : ProjectAssessmentPolicy.ReadResult(reports.GetValueOrDefault(latest.Id)?.AssessmentJson)?.TotalScore;
            return new ProjectVersionItem(v.Number, v.Number == project.Version, latest?.Status.ToString() ?? "NotVerified",
                latest?.Id, v.Count, score, latest?.FinalizedAt, latest?.Status == ProjectVerificationStatus.Verified ? latest.FinalizedAt : null,
                latest?.ProjectSnapshotCapturedAt, releaseIds.TryGetValue(v.Number, out var releaseId) ? releaseId : null);
        }).ToArray(), total, page, pageSize);
        await tx.CommitAsync(ct);
        return result;
    }

    // Only historical finalized content is a canonical version; cancelled draft attempts are not a release.
    private async Task<(AssignmentProjectResponse Project, DateTimeOffset? CapturedAt)> VersionContent(Guid id, int version, int currentVersion, CancellationToken ct)
    {
        var release = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.ProjectId == id && v.VersionNumber == version, ct);
        if (release != null) return (VerificationProjectVersions.Read(release), release.CreatedAt);
        if (version == currentVersion)
        {
            var current = await VerificationProjectVersions.Projects(db).AsNoTracking().SingleAsync(p => p.Id == id, ct);
            return (AssignmentMapping.ToProjectResponse(current, Map(current, current.CreatorId, null)), null);
        }
        var candidates = db.ProjectVerifications.AsNoTracking().Where(v => v.ProjectId == id && (v.ProjectVersion ?? 1) == version &&
            (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed) &&
            v.ProjectSnapshotJson != null);
        // PostgreSQL sorts/limits in SQL; SQLite's DateTimeOffset ordering is
        // unsupported without a converter (e.g. in-memory regression fixtures).
        var old = !db.Database.IsNpgsql()
            ? (await candidates.Select(v => new { v.Id, v.FinalizedAt, v.SubmittedAt, v.ProjectSnapshotJson, v.ProjectSnapshotCapturedAt }).ToListAsync(ct))
                .OrderByDescending(v => v.FinalizedAt ?? v.SubmittedAt).ThenByDescending(v => v.SubmittedAt).ThenBy(v => v.Id).FirstOrDefault()
            : await candidates.OrderByDescending(v => v.FinalizedAt ?? v.SubmittedAt).ThenByDescending(v => v.SubmittedAt).ThenBy(v => v.Id)
                .Select(v => new { v.Id, v.FinalizedAt, v.SubmittedAt, v.ProjectSnapshotJson, v.ProjectSnapshotCapturedAt }).FirstOrDefaultAsync(ct);
        if (old == null) throw new ProjectException("PROJECT_VERSION_NOT_FOUND", "No reliable snapshot exists for this version.", 404);
        var snapshot = JsonSerializer.Deserialize<AssignmentProjectResponse>(old.ProjectSnapshotJson!);
        return (snapshot ?? throw new ProjectException("PROJECT_VERSION_NOT_FOUND", "Snapshot is unavailable.", 404), old.ProjectSnapshotCapturedAt);
    }

    private static Dictionary<string, JsonNode?> Comparable(AssignmentProjectResponse p)
    {
        // Compare stable business fields only, not timestamps, profile display names or upload metadata.
        var d = p.Details;
        var fields = new Dictionary<string, object?>
        {
            ["title"] = p.Title, ["logoUrl"] = p.LogoUrl, ["description"] = p.Description, ["projectField"] = p.ProjectField,
            ["specialization"] = p.Specialization?.Id,
            ["technologies"] = (p.Technologies ?? []).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            ["details.description"] = d?.Description, ["details.features"] = d?.Features ?? [],
            ["details.results"] = d?.Results,
            ["details.documents"] = (d?.Documents ?? []).Select(f => new { f.Url, f.Name, f.Type }).OrderBy(f => f.Url).ToArray(),
            ["details.media"] = (d?.Media ?? []).Select(f => new { f.Url, f.Name, f.Type }).OrderBy(f => f.Url).ToArray(),
            ["details.links"] = (d?.Links ?? []).OrderBy(f => f.Url).ToArray(),
            ["details.startDate"] = d?.StartDate, ["details.actualEndDate"] = d?.ActualEndDate,
            ["members"] = p.Members.Select(m => new { m.UserId, m.Role, m.Status }).OrderBy(m => m.UserId).ToArray(),
            ["leaderId"] = p.LeaderId, ["externalDetails"] = p.ExternalDetails
        };
        return fields.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToNode(x.Value, Json));
    }

    public async Task<ProjectVersionComparison> VersionChangesAsync(Guid id, int version, Guid accountId, CancellationToken ct)
    {
        // Repeatable read ensures current Version and its live content belong to the same database snapshot.
        await using var tx = await db.Database.BeginTransactionAsync(db.Database.IsNpgsql()
            ? System.Data.IsolationLevel.RepeatableRead : System.Data.IsolationLevel.Serializable, ct);
        var project = await HistoryProject(id, accountId, ct);
        if (version < 1 || version > project.Version)
            throw new ProjectException("PROJECT_VERSION_NOT_FOUND", "Project version not found.", 404);
        var (content, capturedAt) = await VersionContent(id, version, project.Version, ct);
        var changes = Array.Empty<ProjectVersionChange>();
        var comparisonAvailable = true;
        if (version > 1)
        {
            try
            {
                var (previous, _) = await VersionContent(id, version - 1, project.Version, ct);
                var before = Comparable(previous); var after = Comparable(content);
                changes = after.Where(f => !JsonNode.DeepEquals(before[f.Key], f.Value))
                    .Select(f => new ProjectVersionChange(f.Key, before[f.Key], f.Value)).ToArray();
            }
            catch (ProjectException ex) when (ex.Code == "PROJECT_VERSION_NOT_FOUND")
            {
                // The selected release still exists, but no reliable old snapshot
                // is available. Return its content without claiming no changes.
                comparisonAvailable = false;
            }
        }
        await tx.CommitAsync(ct);
        return new(id, version, version > 1 ? version - 1 : null, content, capturedAt, changes, comparisonAvailable);
    }
}
