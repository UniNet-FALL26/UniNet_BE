using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniNet.Application.Common;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.DTOs.Projects;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed partial class ProjectHubService(UniNetDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IQueryable<Project> Projects() => db.Projects.Include(p => p.Creator)
        .Include(p => p.Specialization).Include(p => p.Details).Include(p => p.Members).ThenInclude(m => m.User).AsSplitQuery();

    private async Task<UserProfile> Actor(Guid accountId, CancellationToken ct) =>
        await db.UserProfiles.Include(u => u.Account).SingleOrDefaultAsync(u => u.AccountId == accountId &&
            u.Account.Role == AccountRole.Student && u.Account.Status == AccountStatus.Active, ct)
        ?? throw new ProjectException("FORBIDDEN", "Bạn cần tài khoản sinh viên đang hoạt động.", 403);

    private async Task<Project> Project(Guid id, CancellationToken ct) =>
        await Projects().SingleOrDefaultAsync(p => p.Id == id, ct)
        ?? throw new ProjectException("PROJECT_NOT_FOUND", "Không tìm thấy dự án.", 404);

    private static void Own(Project p, UserProfile actor) => Require(p.CreatorId == actor.Id,
        "FORBIDDEN", "Chỉ chủ dự án được thực hiện thao tác này.", 403);
    private static bool ActiveMember(Project p, Guid userId) => p.Members.Any(m => m.UserId == userId && m.Status == ProjectMemberStatus.Active && m.LeftAt == null);
    internal static bool AllowsFriendInvitations(Project p) => p.Status is ProjectStatus.Pending or ProjectStatus.Active or ProjectStatus.Completed;

    public async Task<HubPage> MineAsync(Guid accountId, int page, int pageSize, string? q, CancellationToken ct)
    {
        var actor = await Actor(accountId, ct);
        return await Page(Projects().AsNoTracking().Where(p => p.CreatorId == actor.Id || p.Members.Any(m =>
            m.UserId == actor.Id && m.Status == ProjectMemberStatus.Active && m.LeftAt == null)), actor.Id, page, pageSize, q, ct);
    }

    public async Task<HubPage> DiscoverAsync(Guid accountId, int page, int pageSize, string? q, CancellationToken ct)
    {
        var actor = await Actor(accountId, ct); var now = DateTimeOffset.UtcNow;
        var query = Projects().AsNoTracking().Where(p => (p.Status == ProjectStatus.Active || p.Status == ProjectStatus.Pending) && p.Visibility == ProjectVisibility.Public && p.Recruitment != null &&
            p.Recruitment.Status == ProjectRecruitmentStatus.Open && (p.Recruitment.Deadline == null || p.Recruitment.Deadline > now));
        return await Page(query, actor.Id, page, pageSize, q, ct);
    }

    private async Task<HubPage> Page(IQueryable<Project> query, Guid actor, int page, int pageSize, string? q, CancellationToken ct)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 50);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = VietnameseSearch.Pattern(Text(q, 200)!);
            query = query.Where(p => Regex.IsMatch(p.Title, pattern) || Regex.IsMatch(p.Description, pattern));
        }
        var count = await query.CountAsync(ct);
        var projects = await query.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize).ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToArray();
        var reviews = await db.ProjectPersonalReviews.AsNoTracking().Where(r => ids.Contains(r.ProjectId) && r.UserId == actor)
            .ToDictionaryAsync(r => r.ProjectId, ct);
        var items = projects.Select(p => Map(p, actor, reviews.GetValueOrDefault(p.Id))).ToArray();
        return new(await WithVerification(await WithUploadMetadata(db, items, ct), ct), count, page, pageSize);
    }

    public async Task<HubProject> GetAsync(Guid id, Guid accountId, CancellationToken ct)
    {
        var actor = await db.UserProfiles.Include(u => u.Account).SingleOrDefaultAsync(u => u.AccountId == accountId &&
            u.Account.Status == AccountStatus.Active && (u.Account.Role == AccountRole.Student || u.Account.Role == AccountRole.Partner), ct)
            ?? throw new ProjectException("FORBIDDEN", "An active Student or Partner account is required.", 403);
        var p = await Project(id, ct);
        if (actor.Account.Role == AccountRole.Partner)
        {
            if (p.Visibility != ProjectVisibility.Public || p.Status is not (ProjectStatus.Pending or ProjectStatus.Active or ProjectStatus.Completed))
                throw new ProjectException("PROJECT_NOT_FOUND", "Project not found.", 404);
            var result = await Response(p, actor.Id, ct);
            return result with { ChatRoomId = null, MyReview = null, IsMember = false, IsOwner = false };
        }
        if (p.Status == ProjectStatus.Hidden && p.CreatorId != actor.Id && !ActiveMember(p, actor.Id))
            throw new ProjectException("PROJECT_NOT_FOUND", "Project not found.", 404);
        return await Response(p, actor.Id, ct);
    }

    // Internal read model for CommunityService after its community.review permission check.
    // Unlike the student/partner endpoint, this can read hidden projects.
    internal async Task<HubProject?> GetReportedProjectAsync(Guid id, CancellationToken ct)
    {
        var project = await Projects().Include(p => p.Recruitment).AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == id, ct);
        if (project == null) return null;

        // A moderator needs the project content, not access to private chat or personal reviews.
        var content = Map(project, Guid.Empty, null) with { ChatRoomId = null, IsOwner = false, IsMember = false };
        return (await WithVerification(await WithUploadMetadata(db, [content], ct), ct))[0];
    }

    public async Task<PartnerVerifiedProjectResponse> GetVerifiedVersionAsync(Guid id, Guid accountId, CancellationToken ct)
    {
        // Apply the same public-project, active-account read policy.
        var current = await GetAsync(id, accountId, ct);
        var canReadSnapshot = current.IsOwner || current.IsMember;
        var canReadReport = canReadSnapshot || PublicVerificationReportAccess.IsPublicCompleted(
            (ProjectVisibility)current.Visibility, (ProjectStatus)current.Status);
        IQueryable<ProjectVerification> query = db.ProjectVerifications.AsNoTracking();
        if (canReadReport) query = query.Include(v => v.Assignments).ThenInclude(a => a.Report);
        var verification = await query
            .Where(v => v.ProjectId == id && (v.ProjectVersion ?? 1) == current.Version && v.Project.Version == current.Version &&
                (v.Status == ProjectVerificationStatus.Verified || v.Status == ProjectVerificationStatus.Failed) &&
                (v.ProjectVersionId.HasValue || !db.ProjectVersions.Any(r => r.ProjectId == id && r.VersionNumber == current.Version)))
            .OrderByDescending(v => v.FinalizedAt ?? v.SubmittedAt).ThenByDescending(v => v.CreatedAt).ThenBy(v => v.Id).FirstOrDefaultAsync(ct);
        if (verification == null || verification.Status != ProjectVerificationStatus.Verified)
            throw new ProjectException("VERIFIED_VERSION_NOT_AVAILABLE", "No finalized verified project result is available.", 404);
        // Keep this legacy endpoint's snapshot membership restriction; finalized
        // reports of public completed projects can now be read by outsiders.
        var snapshot = canReadSnapshot ? VerificationProjectVersions.Read(verification) : null;
        var result = canReadReport ? ProjectVerificationMapping.ToFinalResponse(verification)
            : new VerificationFinalResultResponse(verification.Status, verification.FinalizedAt, verification.FinalizedByUserId, []);
        return new(verification.Id, snapshot == null ? null : verification.ProjectSnapshotCapturedAt, snapshot,
            result, verification.ProjectId, verification.ProjectVersion ?? 1);
    }

    public async Task<HubItems<HubPerson>> PeopleAsync(Guid accountId, string? q, CancellationToken ct)
    {
        var actor = await Actor(accountId, ct); var term = Text(q, 200);
        if (string.IsNullOrEmpty(term)) return new([]);
        var normalized = term.ToLowerInvariant();
        return new(await db.UserProfiles.AsNoTracking().Where(u => u.Id != actor.Id && u.Account.Role == AccountRole.Student &&
            u.Account.Status == AccountStatus.Active && (u.FullName.ToLower().Contains(normalized) || u.Nickname.ToLower().Contains(normalized)))
            .OrderBy(u => u.FullName).ThenBy(u => u.Id).Take(20).Select(u => new HubPerson(u.Id, u.FullName, u.AvatarUrl)).ToArrayAsync(ct));
    }

    private async Task<HubProject> Response(Project p, Guid actor, CancellationToken ct)
    {
        var review = await db.ProjectPersonalReviews.AsNoTracking().SingleOrDefaultAsync(r => r.ProjectId == p.Id && r.UserId == actor, ct);
        return (await WithVerification(await WithUploadMetadata(db, [Map(p, actor, review)], ct), ct))[0];
    }

    private async Task<HubProject[]> WithVerification(HubProject[] projects, CancellationToken ct)
    {
        var summaries = await ProjectVerificationSummaries.LoadAsync(db, projects.Select(p => p.Id).ToArray(),
            finalizedOnly: false, ct);
        return projects.Select(p => p with { Verification = summaries.GetValueOrDefault(p.Id) is { } summary &&
            summary.ProjectVersion == p.Version ? summary : null }).ToArray();
    }

    internal static async Task<HubProject[]> WithUploadMetadata(UniNetDbContext db, HubProject[] projects, CancellationToken ct)
    {
        var urls = projects.SelectMany(p => p.Details.Documents.Concat(p.Details.Media))
            .Select(file => file.Url).Distinct(StringComparer.Ordinal).ToArray();
        if (urls.Length == 0) return projects;
        var uploads = await db.UploadedFiles.AsNoTracking().Where(file => urls.Contains(file.Url))
            .Select(file => new { file.Id, file.Url, file.SizeBytes, file.CreatedAt,
                Uploader = file.OwnerAccount.Profile == null ? null : new HubPerson(file.OwnerAccount.Profile.Id,
                    file.OwnerAccount.Profile.FullName, file.OwnerAccount.Profile.AvatarUrl) }).ToListAsync(ct);
        var byUrl = uploads.GroupBy(file => file.Url, StringComparer.Ordinal).ToDictionary(group => group.Key,
            group => group.OrderBy(file => file.CreatedAt).ThenBy(file => file.Id).First(), StringComparer.Ordinal);
        HubFile Enrich(HubFile file) => byUrl.TryGetValue(file.Url, out var upload)
            ? file with { SizeBytes = upload.SizeBytes, UploadedAt = upload.CreatedAt, UploadedBy = upload.Uploader }
            : file with { SizeBytes = null, UploadedAt = null, UploadedBy = null };
        return projects.Select(project => project with { Details = project.Details with {
            Documents = project.Details.Documents.Select(Enrich).ToArray(),
            Media = project.Details.Media.Select(Enrich).ToArray() } }).ToArray();
    }

    internal static HubProject Map(Project p, Guid actor, ProjectPersonalReview? review)
    {
        var d = p.Details;
        var completedAt = ProjectTimeline.CompletionAt(p);
        var details = new HubDetails { Description = d?.Description, Features = Read<string[]>(d?.Features) ?? [],
            Results = Read<HubResults>(d?.Results) ?? new(), Documents = Resources(d?.Documents),
            Media = Resources(d?.Media), Links = Read<HubLink[]>(d?.Links) ?? [],
            StartDate = ProjectTimeline.Day(p.CreatedAt),
            ActualEndDate = completedAt.HasValue ? ProjectTimeline.Day(completedAt.Value) : null,
            StartDateIsCreationDate = true, CompletedAt = completedAt };
        var r = p.Recruitment;
        return new(p.Id, p.Title, p.LogoUrl, p.Description, Technologies(p.Technologies), (short)p.Status,
            (short)p.Visibility, p.CreatorId == actor, ActiveMember(p, actor),
            new(p.Creator.Id, p.Creator.FullName, p.Creator.AvatarUrl), details,
            r == null ? null : new(r.Id, r.Description, Positions(r.Positions), r.Deadline, (short)r.Status, r.PublishedAt),
            p.Members.OrderBy(m => m.JoinedAt).ThenBy(m => m.Id).Select(m => new HubMember(m.Id, m.UserId,
                m.User.FullName, m.User.AvatarUrl, m.Role, m.PositionId, (short)m.Status, m.JoinedAt)).ToArray(),
            review == null ? null : new(review.Challenges, review.LessonsLearned), p.ChatRoomId, p.CreatedAt, p.UpdatedAt, SpecializationMapping.ToResponse(p.Specialization), Version: p.Version);
    }

    private static T? Read<T>(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return default;
        try { return JsonSerializer.Deserialize<T>(value, Json); }
        catch (JsonException) { return default; } // Preserve heterogeneous historical JSON in storage.
    }
    // Older JSON payloads can contain null entries or files without a URL.
    // Do not pass them to the upload metadata dictionary or the append flow.
    private static HubFile[] Resources(string? value) => (Read<HubFile[]>(value) ?? [])
        .Where(file => file != null && !string.IsNullOrWhiteSpace(file.Url)).ToArray();
    internal static string[] Technologies(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            using var json = JsonDocument.Parse(value);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return [];
            return json.RootElement.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString()
                : item.ValueKind == JsonValueKind.Object && (item.TryGetProperty("name", out var name) || item.TryGetProperty("Name", out name)) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : null).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (JsonException) { return []; }
    }
    private static HubPosition[] Positions(string? value) => Read<HubPosition[]>(value) ?? [];

    private static string? Text(string? value, int max, bool required = false)
    {
        var text = value?.Trim();
        Require(!required || !string.IsNullOrEmpty(text), "INVALID_PROJECT_INPUT", "Vui lòng nhập đầy đủ thông tin bắt buộc.");
        Require(text == null || text.Length <= max, "INVALID_PROJECT_INPUT", $"Thông tin vượt quá giới hạn {max} ký tự.");
        return string.IsNullOrEmpty(text) ? null : text;
    }
    private static string[] Strings(string[]? values, int count = 40, int length = 200)
    {
        Require(values != null && values.Length <= count, "INVALID_PROJECT_INPUT", $"Danh sách chỉ được có tối đa {count} mục.");
        return values.Select(v => Text(v, length, true)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static string? Url(string? value)
    {
        var url = Text(value, 2048);
        if (url == null) return null;
        Require(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
            string.IsNullOrEmpty(uri.UserInfo), "INVALID_PROJECT_URL", "Liên kết phải là địa chỉ HTTP hoặc HTTPS hợp lệ.");
        return url;
    }
    private static void Require([DoesNotReturnIf(false)] bool condition, string code, string message, int status = 400)
    { if (!condition) throw new ProjectException(code, message, status); }
}
