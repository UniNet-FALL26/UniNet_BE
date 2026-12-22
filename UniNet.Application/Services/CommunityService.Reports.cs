using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Application.DTOs.Community;
using UniNet.Domain;
using UniNet.Domain.Entities.Community;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

public partial class CommunityService
{
    public async Task<List<ContentReportResponse>> GetContentReportsAsync(
        Guid accountId, short? status, int page, int pageSize, CancellationToken ct, string? targetType = null)
    {
        await RequireCommunityReviewAsync(accountId, ct);
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 50)
            throw new CommunityException("INVALID_PAGE", "Invalid pagination parameters.");
        if (status.HasValue && !Enum.IsDefined((ReportStatus)status.Value))
            throw new CommunityException("INVALID_REPORT_STATUS", "Invalid content report status.");

        if (targetType is not (null or "Post" or "Project"))
            throw new CommunityException("INVALID_REPORT_TARGET", "Target type must be Post or Project.");
        var reports = _context.ContentReports
            .Where(report => status == null || report.Status == status)
            .Where(report => targetType == null || (targetType == "Post" ? report.PostId != null : report.ProjectId != null))
            .OrderByDescending(report => report.CreatedAt)
            .ThenByDescending(report => report.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize);
        return await ContentReportResponses(reports).ToListAsync(ct);
    }

    public async Task ReportProjectAsync(Guid projectId, Guid accountId, CreateReportRequest request, CancellationToken ct)
    {
        var reporter = await _context.UserProfiles.Include(u => u.Account)
            .SingleOrDefaultAsync(u => u.AccountId == accountId && u.Account.Status == AccountStatus.Active &&
                u.Account.Role == AccountRole.Student, ct)
            ?? throw new CommunityException("FORBIDDEN", "An active student account is required.", 403);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 2000)
            throw new CommunityException("INVALID_REPORT_REASON", "Report reason must be between 1 and 2000 characters.");
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        if (_context.Database.IsNpgsql())
            await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Projects\" WHERE \"Id\" = {projectId} FOR UPDATE", ct);
        var project = await _context.Projects.AsNoTracking().Include(p => p.Recruitment)
            .SingleOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new CommunityException("PROJECT_NOT_FOUND", "Project not found.", 404);
        if (project.CreatorId == reporter.Id)
            throw new CommunityException("CANNOT_REPORT_OWN_PROJECT", "You cannot report your own project.", 409);
        if (project.Status is not (ProjectStatus.Pending or ProjectStatus.Active) ||
            project.Visibility != ProjectVisibility.Public ||
            project.Recruitment is not { Status: ProjectRecruitmentStatus.Open } ||
            project.Recruitment.Deadline <= DateTimeOffset.UtcNow ||
            await _context.ProjectVerifications.AnyAsync(v => v.ProjectId == projectId && v.Status == ProjectVerificationStatus.Verified, ct))
            throw new CommunityException("PROJECT_NOT_REPORTABLE", "Only recruiting projects that have not passed verification can be reported.", 409);
        if (await _context.ContentReports.AnyAsync(r => r.ProjectId == projectId && r.ReporterUserId == reporter.Id &&
            r.Status == (short)ReportStatus.Open, ct))
            throw new CommunityException("PROJECT_ALREADY_REPORTED", "You already have an open report for this project.", 409);
        var report = new ContentReport { Id = Guid.NewGuid(), ProjectId = projectId, ReporterUserId = reporter.Id,
            Reason = reason, Status = (short)ReportStatus.Open, CreatedAt = DateTimeOffset.UtcNow };
        _context.ContentReports.Add(report);
        await NotificationService.EnqueuePermissionAsync(_context, NotificationPermissionPolicy.CommunityReview,
            new("community.report.submitted", "Community", "Dự án cần được xem xét",
                "Có một dự án bị báo cáo cần được xem xét.", "ContentReport", report.Id,
                EventKey: $"content-report:{report.Id}:submitted", Audience: "Permission",
                RequiredPermission: NotificationPermissionPolicy.CommunityReview, SenderUserId: accountId));
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ContentReportResponse> GetContentReportAsync(Guid accountId, Guid reportId, CancellationToken ct)
    {
        await RequireCommunityReviewAsync(accountId, ct);
        var report = await LoadContentReportAsync(reportId, ct);
        if (report.ProjectId is not Guid projectId) return report;

        var project = await new ProjectHubService(_context).GetReportedProjectAsync(projectId, ct)
            ?? throw new CommunityException("PROJECT_NOT_FOUND", "Project not found.", 404);
        return report with { Project = project };
    }

    public async Task<ContentReportResponse> ReviewContentReportAsync(
        Guid accountId, Guid reportId, bool isViolation, CancellationToken ct)
    {
        await RequireCommunityReviewAsync(accountId, ct);
        var status = isViolation ? ReportStatus.Dismissed : ReportStatus.Resolved;
        var reportQuery = _context.ContentReports.Where(report => report.Id == reportId);

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var updated = await reportQuery.Where(report => report.Status == (short)ReportStatus.Open)
            .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.Status, (short)status), ct);
        if (updated == 0)
        {
            var existing = await LoadContentReportAsync(reportId, ct);
            if (existing.Status != (short)status)
                throw new CommunityException("REPORT_ALREADY_REVIEWED", "This report has already been reviewed.", 409);

            return existing;
        }

        if (isViolation)
        {
            var now = DateTimeOffset.UtcNow;
            var projectId = await reportQuery.Select(r => r.ProjectId).SingleAsync(ct);
            if (projectId is Guid id)
            {
                if (_context.Database.IsNpgsql())
                    await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Projects\" WHERE \"Id\" = {id} FOR UPDATE", ct);
                if (await _context.ProjectVerifications.AnyAsync(v => v.ProjectId == id &&
                    (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Pending), ct))
                    throw new CommunityException("PROJECT_VERIFICATION_PROTECTED", "A verified project or a project undergoing verification cannot be hidden.", 409);
                await _context.Projects.Where(p => p.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProjectStatus.Hidden)
                        .SetProperty(p => p.RecruitmentStatus, RecruitmentStatus.Closed)
                        .SetProperty(p => p.UpdatedAt, now), ct);
                await _context.ProjectRecruitments.Where(r => r.ProjectId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, ProjectRecruitmentStatus.Closed)
                        .SetProperty(r => r.UpdatedAt, now), ct);
            }
            await _context.CommunityPosts
                .Where(post => post.Status == (short)CommunityContentStatus.Published && !post.IsDeleted &&
                    reportQuery.Any(report => report.PostId == post.Id))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(post => post.Status, (short)CommunityContentStatus.Hidden)
                    .SetProperty(post => post.UpdatedAt, now), ct);
        }

        var result = await LoadContentReportAsync(reportId, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task RequireCommunityReviewAsync(Guid accountId, CancellationToken ct)
    {
        if (!await NotificationPermissionPolicy.HasAsync(_context, accountId, NotificationPermissionPolicy.CommunityReview, ct))
            throw new CommunityException("FORBIDDEN", "You do not have permission to review community reports.", 403);
    }

    private async Task<ContentReportResponse> LoadContentReportAsync(Guid reportId, CancellationToken ct) =>
        await ContentReportResponses(_context.ContentReports.Where(report => report.Id == reportId)).SingleOrDefaultAsync(ct)
        ?? throw new CommunityException("REPORT_NOT_FOUND", "Content report not found.", 404);

    private static IQueryable<ContentReportResponse> ContentReportResponses(IQueryable<ContentReport> reports) =>
        reports.AsNoTracking().Select(report => new ContentReportResponse(
            report.Id, report.PostId, report.ReporterUserId, report.ReporterUser.FullName ?? "",
            report.Reason, report.Status, report.CreatedAt, report.PostId == null ? null : (short?)report.Post!.Status,
            report.PostId != null && report.Post!.IsDeleted,
            report.PostId != null ? report.Post!.AuthorUserId : report.Project!.CreatorId,
            (report.PostId != null ? report.Post!.AuthorUser.FullName : report.Project!.Creator.FullName) ?? "",
            report.PostId != null ? report.Post!.Description : report.Project!.Description,
            report.Post!.Media.OrderBy(media => media.DisplayOrder).Select(media => media.FileUrl).ToList(),
            report.ProjectId, report.ProjectId == null ? "Post" : "Project",
            report.ProjectId == null ? null : report.Project!.Title,
            report.ProjectId == null ? null : (short?)report.Project!.Status));
}
