using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class PortfolioService(UniNetDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Basic(string? Location, string? Availability, string? ContactEmail, string? CvUrl, PortfolioArticle[]? Articles, double? YearsOfExperience = null, string? Gpa = null, string[]? Interests = null);
    private static T? Decode<T>(string? value)
    {
        if (value is null) return default;
        try { return JsonSerializer.Deserialize<T>(value, Json); }
        catch (JsonException) { return default; }
    }
    private static AuthException Missing() => new("PROFILE_NOT_FOUND", "Không tìm thấy hồ sơ.", 404);
    private static void Text(string? value, int max = 2000, bool required = false)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || value?.Length > max)
            throw new AuthException("INVALID_PORTFOLIO", "Vui lòng nhập đủ thông tin và kiểm tra độ dài nội dung.");
    }
    private static void Url(string? value, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(value) && !required) return;
        if (value?.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && uri.Scheme != "http") || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new AuthException("INVALID_PORTFOLIO_URL", "Liên kết phải là URL HTTP hoặc HTTPS hợp lệ.");
    }
    private static void Items<T>(T[]? values, int max, Action<T> validate)
    {
        if (values is null || values.Length > max) throw new AuthException("INVALID_PORTFOLIO", "Danh sách hồ sơ không hợp lệ hoặc có quá nhiều mục.");
        foreach (var item in values)
        {
            if (item is null) throw new AuthException("INVALID_PORTFOLIO", "Mục hồ sơ không được để trống.");
            validate(item);
        }
    }
    public static void Validate(PortfolioContent p)
    {
        Items(p.Interests ?? [], PortfolioInterestCatalog.Names.Count, name => {
            Text(name, 100, true);
            if (!PortfolioInterestCatalog.Names.Contains(name, StringComparer.Ordinal))
                throw new AuthException("INVALID_PORTFOLIO_INTERESTS", "Vui lòng chọn sở thích từ danh sách gợi ý.");
        });
        if (p.Interests is not null && p.Interests.Distinct(StringComparer.Ordinal).Count() != p.Interests.Length)
            throw new AuthException("INVALID_PORTFOLIO_INTERESTS", "Danh sách sở thích không được trùng lặp.");
        if (p.YearsOfExperience is < 0 or > 80 || (p.YearsOfExperience.HasValue && !double.IsFinite(p.YearsOfExperience.Value))) throw new AuthException("INVALID_EXPERIENCE", "Số năm kinh nghiệm phải từ 0 đến 80.");
        Text(p.Gpa, 20);
        Text(p.Headline, 255); Text(p.CareerObjective); Text(p.Location, 255); Text(p.Availability, 100); Url(p.CvUrl);
        if (!string.IsNullOrWhiteSpace(p.ContactEmail) && (!MailAddress.TryCreate(p.ContactEmail, out var email) || email.Address != p.ContactEmail || p.ContactEmail.Length > 255))
            throw new AuthException("INVALID_PORTFOLIO_EMAIL", "Email liên hệ không hợp lệ.");
        Items(p.Skills, 100, x => { if (x.SkillId is null) Text(x.Name, 100, true); if (x.Level is < 0 or > 3 || x.YearsOfExperience is < 0 or > 80 || (x.YearsOfExperience.HasValue && !double.IsFinite(x.YearsOfExperience.Value))) throw new AuthException("INVALID_SKILL", "Mức độ kỹ năng không hợp lệ."); });
        Items(p.Projects, 50, x => { Text(x.PersonalContribution); if (x.ProjectId.HasValue) return; Text(x.Title, 255, true); Text(x.Description); Text(x.Type, 100); Url(x.CoverUrl); Url(x.Url); Url(x.GithubUrl); Items(x.Technologies, 20, t => Text(t, 100, true)); });
        void Milestone(PortfolioMilestone x) { Text(x.Title, 255, true); Text(x.Organization, 255); Text(x.Period, 100); Text(x.Description); Text(x.StartDate, 20); Text(x.EndDate, 20); Text(x.Gpa, 20); }
        Items(p.Experience, 50, Milestone); Items(p.Education, 50, Milestone);
        Items(p.Certificates, 50, x => { Text(x.Title, 255, true); Text(x.Issuer, 255, true); Text(x.Year, 100); Url(x.LogoUrl); Url(x.Url); });
        Items(p.Articles, 50, x => { Text(x.Title, 255, true); Text(x.Date, 100); Url(x.CoverUrl); Url(x.Url, true); });
        Items(p.Activities ?? [], 50, x => { Text(x.Title, 255, true); Text(x.Organization, 255); Text(x.Description); Text(x.Date, 100); });
        Items(p.Languages ?? [], 20, x => { Text(x.Name, 100, true); Text(x.Level, 100, true); });
        Items(p.SocialLinks, 20, x => { Text(x.Label, 100, true); Url(x.Url, true); });
    }
    private async Task<PortfolioResponse> Map(UserProfile p, bool owner, PortfolioSkillCatalog[] catalog, CancellationToken ct)
    {
        var c = p.CareerProfile;
        var b = Decode<Basic>(c?.BasicInfoJson);
        return new(new(p.Id, p.FullName, p.AvatarUrl, p.CoverUrl, p.Bio, p.UniversityName, p.Major, p.OrganizationName, p.IsVerified, p.Nickname), new()
        {
            Headline = c?.Headline, CareerObjective = c?.CareerObjective, Appearance = NormalizeAppearance(Decode<ProfileAppearance>(c?.AppearanceJson) ?? new()), YearsOfExperience = b?.YearsOfExperience, Gpa = b?.Gpa,
            Activities = Decode<PortfolioActivity[]>(c?.ActivitiesJson) ?? [], Languages = Decode<PortfolioLanguage[]>(c?.LanguagesJson) ?? [], Location = b?.Location, Availability = b?.Availability,
            ContactEmail = b?.ContactEmail, CvUrl = b?.CvUrl, Interests = b?.Interests ?? [],
            Skills = ResolveSkills(c?.SkillsJson, catalog), Projects = await ResolveProjects(p, ct),
            Experience = Decode<PortfolioMilestone[]>(c?.ExperienceJson) ?? [], Education = Decode<PortfolioMilestone[]>(c?.EducationJson) ?? [],
            Certificates = Decode<PortfolioCertificate[]>(c?.CertificatesJson) ?? [], Articles = b?.Articles ?? [],
            SocialLinks = Decode<PortfolioSocial[]>(c?.SocialLinksJson) ?? []
        }, owner, catalog);
    }
    private async Task<UserProfile> Own(Guid accountId, CancellationToken ct) =>
        await db.UserProfiles.Include(x => x.Account).Include(x => x.CareerProfile).SingleOrDefaultAsync(x => x.AccountId == accountId && x.Account.Status == AccountStatus.Active, ct) ?? throw Missing();
    public async Task<PortfolioResponse> Me(Guid accountId, CancellationToken ct) => await Map(await Own(accountId, ct), true, await Catalog(ct), ct);
    public async Task<PortfolioResponse> ApplicationSnapshot(Guid accountId, CancellationToken ct)
    {
        var response = await Map(await Own(accountId, ct), true, await Catalog(ct), ct);
        var content = response.Portfolio;
        var hidden = (content.Appearance.Profile.HiddenSections ?? []).ToHashSet(StringComparer.Ordinal);
        var identity = response.Profile;
        if (hidden.Contains("hero"))
            identity = identity with { Bio = null, CoverUrl = null };
        content = content with
        {
            Headline = hidden.Contains("hero") ? null : content.Headline,
            CareerObjective = hidden.Contains("hero") ? null : content.CareerObjective,
            Location = hidden.Contains("hero") || hidden.Contains("contact") ? null : content.Location,
            Availability = hidden.Contains("hero") || hidden.Contains("contact") ? null : content.Availability,
            ContactEmail = null,
            CvUrl = null,
            SocialLinks = hidden.Contains("contact") ? [] : content.SocialLinks,
            Skills = hidden.Contains("skills") ? [] : content.Skills,
            // Verification is optional certification, not a condition for including a project in a CV.
            Projects = hidden.Contains("projects") ? [] : content.Projects.Where(project => !hidden.Contains(project.Featured ? "featured-projects" : "other-projects")).ToArray(),
            Education = hidden.Contains("journey") ? [] : content.Education,
            Experience = hidden.Contains("journey") ? [] : content.Experience,
            Certificates = hidden.Contains("certificates") ? [] : content.Certificates,
            Activities = hidden.Contains("activities") ? [] : content.Activities,
            Languages = hidden.Contains("languages") ? [] : content.Languages,
            Interests = hidden.Contains("interests") ? [] : content.Interests,
            Articles = hidden.Contains("articles") ? [] : content.Articles,
            YearsOfExperience = hidden.Contains("stats") || hidden.Contains("journey") ? null : content.YearsOfExperience,
            Gpa = hidden.Contains("stats") || hidden.Contains("journey") ? null : content.Gpa
        };
        return response with { Profile = identity, Portfolio = content, IsOwner = false, SkillCatalog = null };
    }
    public async Task<PortfolioResponse> Read(Guid profileId, Guid? viewerId, CancellationToken ct)
    {
        var p = await db.UserProfiles.AsNoTracking().Include(x => x.CareerProfile).SingleOrDefaultAsync(x => x.Id == profileId && x.Account.Role == AccountRole.Student && x.Account.Status == AccountStatus.Active, ct) ?? throw Missing();
        var response = await Map(p, p.AccountId == viewerId, await Catalog(ct), ct);
        return response.IsOwner ? response : ForVisitor(response);
    }
    public Task<PortfolioResponse> SaveEditor(Guid accountId, PortfolioEditorRequest request, CancellationToken ct)
    {
        if (request.Profile is null || request.Portfolio is null) throw new AuthException("INVALID_PORTFOLIO", "Thông tin hồ sơ không hợp lệ.");
        Text(request.Profile.FullName, 255, true); Text(request.Profile.Nickname, 100); Text(request.Profile.Bio); Url(request.Profile.AvatarUrl); Url(request.Profile.CoverUrl);
        if (request.Profile.Nickname is not null && string.IsNullOrWhiteSpace(request.Profile.Nickname)) throw new AuthException("INVALID_NICKNAME", "Biệt danh không được để trống.");
        return Save(accountId, request.Portfolio, ct, request.Profile);
    }
    public async Task<PortfolioResponse> Save(Guid accountId, PortfolioContent request, CancellationToken ct, PortfolioPresentationRequest? presentation = null)
    {
        Validate(request);
        if (presentation is not null) ValidateAppearance(request.Appearance);
        var catalog = await Catalog(ct);
        var skills = ReferenceSkills(request.Skills, catalog);
        var p = await Own(accountId, ct);
        await using var versionTransaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await ValidateProjectReferences(p, request.Projects, ct);
        var selectedProjects = await PinProjectsAsync(p, request.Projects, ct);
        foreach (var url in request.Projects.Where(x => !x.ProjectId.HasValue).Select(x => x.CoverUrl).Concat(request.Articles.Select(x => x.CoverUrl)).Concat(request.Certificates.Select(x => x.LogoUrl)))
            await PortraitAssetPolicy.RetainReference(db, accountId, url, null, ct);
        if (presentation is not null)
        {
            RequireStudent(p);
            await PortraitAssetPolicy.Retain(db, accountId, presentation.AvatarUrl, p.AvatarUrl, ct);
            await PortraitAssetPolicy.RetainReference(db, accountId, presentation.CoverUrl, p.CoverUrl, ct);
            if (p.FullName != presentation.FullName.Trim()) p.IsVerified = false;
            p.FullName = presentation.FullName.Trim();
            if (presentation.Nickname is not null) p.Nickname = presentation.Nickname.Trim();
            p.AvatarUrl = presentation.AvatarUrl?.Trim(); p.CoverUrl = presentation.CoverUrl?.Trim(); p.Bio = presentation.Bio?.Trim(); p.UpdatedAt = DateTimeOffset.UtcNow;
        }
        if (p.CareerProfile is null)
        {
            p.CareerProfile = new CareerProfile { UserId = p.Id };
            db.CareerProfiles.Add(p.CareerProfile);
        }
        var c = p.CareerProfile;
        if (presentation is not null) ApplyAppearance(c, request.Appearance);
        c.Headline = request.Headline?.Trim(); c.CareerObjective = request.CareerObjective?.Trim();
        // Preserve unrelated existing basic metadata and extracurricular activities.
        var basic = Decode<JsonObject>(c.BasicInfoJson) ?? new JsonObject();
        var interests = request.Interests ?? Decode<Basic>(c.BasicInfoJson)?.Interests ?? [];
        var changes = JsonSerializer.SerializeToNode(new Basic(request.Location, request.Availability, request.ContactEmail, request.CvUrl, request.Articles, request.YearsOfExperience, request.Gpa, interests), Json)!.AsObject();
        foreach (var property in changes) basic[property.Key] = property.Value?.DeepClone();
        c.BasicInfoJson = basic.ToJsonString(Json);
        c.SkillsJson = JsonSerializer.Serialize(skills, Json); c.ProjectsJson = JsonSerializer.Serialize(selectedProjects, Json);
        c.ExperienceJson = JsonSerializer.Serialize(request.Experience, Json); c.EducationJson = JsonSerializer.Serialize(request.Education, Json);
        c.CertificatesJson = JsonSerializer.Serialize(request.Certificates, Json);
        if (request.Activities is not null) c.ActivitiesJson = JsonSerializer.Serialize(request.Activities, Json);
        if (request.Languages is not null) c.LanguagesJson = JsonSerializer.Serialize(request.Languages, Json);
        c.SocialLinksJson = JsonSerializer.Serialize(request.SocialLinks, Json); c.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await versionTransaction.CommitAsync(ct);
        return await Map(p, true, catalog, ct);
    }

    private IQueryable<Project> EligibleProjects(Guid userId) => db.Projects.AsNoTracking()
        .Where(x => x.Status == ProjectStatus.Completed &&
            ProjectMembership.EffectiveProjectIds(db, userId).Contains(x.Id));

    private async Task ValidateProjectReferences(UserProfile profile, PortfolioProject[] items, CancellationToken ct)
    {
        var ids = items.Where(x => x.ProjectId.HasValue).Select(x => x.ProjectId!.Value).ToArray();
        if (ids.Length == 0) return;
        RequireStudent(profile);
        if (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new AuthException("INVALID_PROJECT_REFERENCE", "Project references must be unique and non-empty.");
        if (await EligibleProjects(profile.Id).CountAsync(x => ids.Contains(x.Id), ct) != ids.Length)
            throw new AuthException("PROJECT_NOT_ELIGIBLE", "Only completed projects you created or actively participate in can be added.", 400);
    }

    private async Task<PortfolioProject[]> PinProjectsAsync(UserProfile profile, PortfolioProject[] items, CancellationToken ct)
    {
        var previous = (Decode<PortfolioProject[]>(profile.CareerProfile?.ProjectsJson) ?? []).Where(x => x.ProjectId.HasValue).ToLookup(x => x.ProjectId!.Value);
        var result = new List<PortfolioProject>();
        foreach (var incoming in items)
        {
            var item = incoming;
            if (item.ProjectId is not Guid id)
            {
                result.Add(item with { ProjectVersionId = null, Version = null, Verification = null, Role = null, CompletedAt = null });
                continue;
            }
            if (item.ProjectVersionId == null && item.Version == null && previous[id].FirstOrDefault() is { } pinned)
                item = item with { ProjectVersionId = pinned.ProjectVersionId, Version = pinned.Version };
            var current = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == id, ct);
            var requested = item.Version ?? current.Version;
            ProjectVersion? release;
            if (item.ProjectVersionId is Guid releaseId)
                release = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == releaseId && v.ProjectId == id, ct);
            else if (requested == current.Version)
                release = await VerificationProjectVersions.EnsureCurrentAsync(db, id, profile.Id, ct);
            else
                release = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.ProjectId == id && v.VersionNumber == requested, ct);
            if (release == null || (item.Version.HasValue && release.VersionNumber != item.Version.Value))
                throw new AuthException("PROJECT_VERSION_NOT_FOUND", "The selected version does not belong to this project or is unavailable.", 400);
            result.Add(new PortfolioProject { ProjectId = id, ProjectVersionId = release.Id, Version = release.VersionNumber,
                PersonalContribution = item.PersonalContribution, Featured = item.Featured });
        }
        return result.ToArray();
    }

    private async Task<PortfolioProject[]> ResolveProjects(UserProfile profile, CancellationToken ct)
    {
        var items = Decode<PortfolioProject[]>(profile.CareerProfile?.ProjectsJson) ?? [];
        var ids = items.Where(x => x.ProjectId.HasValue).Select(x => x.ProjectId!.Value).Distinct().ToArray();
        var projects = ids.Length == 0 ? new Dictionary<Guid, PortfolioProject>() : await LoadProjects(profile.Id, ids, ct);
        var versionIds = items.Where(x => x.ProjectVersionId.HasValue).Select(x => x.ProjectVersionId!.Value).Distinct().ToArray();
        var numbers = items.Where(x => x.ProjectId.HasValue && x.Version.HasValue).Select(x => x.Version!.Value).Distinct().ToArray();
        var releases = await db.ProjectVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id) || (ids.Contains(v.ProjectId) && numbers.Contains(v.VersionNumber)))
            .ToDictionaryAsync(v => v.Id, ct);
        var byNumber = releases.Values.ToDictionary(v => (v.ProjectId, v.VersionNumber));
        var summaries = await ProjectVerificationSummaries.LoadVersionsAsync(db, releases.Keys.ToArray(), true, ct);
        var result = new List<PortfolioProject>();
        foreach (var item in items)
        {
            if (item.ProjectId is not Guid projectId)
            {
                result.Add(item with { ProjectVersionId = null, Verification = null, Role = null, CompletedAt = null });
                continue;
            }
            if (!projects.TryGetValue(projectId, out var current)) continue;
            ProjectVersion? release;
            if (item.ProjectVersionId is Guid versionId)
                release = releases.GetValueOrDefault(versionId);
            else if (item.Version is int number)
                release = byNumber.GetValueOrDefault((projectId, number));
            else
                release = null;
            if (release == null)
            {
                // Legacy references are pinned by number during migration. The current
                // release can be read until its pre-edit snapshot is materialized.
                if (!item.ProjectVersionId.HasValue && (!item.Version.HasValue || item.Version == current.Version))
                    result.Add(current with { Featured = item.Featured, PersonalContribution = item.PersonalContribution });
                continue;
            }
            if (release.ProjectId != projectId || (item.Version.HasValue && item.Version != release.VersionNumber)) continue;
            var snapshot = VerificationProjectVersions.Read(release);
            result.Add(new PortfolioProject
            {
                ProjectId = projectId, ProjectVersionId = release.Id, Version = release.VersionNumber, CurrentVersion = current.Version,
                Title = snapshot.Title, Description = snapshot.Description, CoverUrl = snapshot.LogoUrl,
                Type = snapshot.ProjectField, Technologies = snapshot.Technologies ?? [],
                Role = snapshot.Members.FirstOrDefault(m => m.UserId == profile.Id && m.Status == ProjectMemberStatus.Active)?.Role
                    ?? (snapshot.OwnerUserId == profile.Id ? snapshot.ExternalDetails?.SubmitterRole ?? snapshot.Leader?.Role : null),
                CompletedAt = snapshot.Details?.CompletedAt,
                Verification = summaries.GetValueOrDefault(release.Id), Featured = item.Featured,
                PersonalContribution = item.PersonalContribution
            });
        }
        return result.ToArray();
    }

    private async Task<Dictionary<Guid, PortfolioProject>> LoadProjects(Guid userId, Guid[]? ids, CancellationToken ct)
    {
        var query = EligibleProjects(userId);
        if (ids is not null) query = query.Where(x => ids.Contains(x.Id));
        var projects = await query
            .Include(x => x.Members)
            .AsSplitQuery().ToListAsync(ct);
        var summaries = await ProjectVerificationSummaries.LoadAsync(db, projects.Select(x => x.Id).ToArray(),
            finalizedOnly: true, ct);
        var projectIds = projects.Select(x => x.Id).ToArray();
        var releaseIds = await db.ProjectVersions.AsNoTracking().Where(v => projectIds.Contains(v.ProjectId) && db.Projects.Any(p => p.Id == v.ProjectId && p.Version == v.VersionNumber)).ToDictionaryAsync(v => v.ProjectId, v => v.Id, ct);
        return projects.OrderByDescending(x => x.CompletedAt).ThenBy(x => x.Id).ToDictionary(x => x.Id, x =>
        {
            return new PortfolioProject
            {
                ProjectId = x.Id, ProjectVersionId = releaseIds.TryGetValue(x.Id, out var releaseId) ? releaseId : null, Version = x.Version, CurrentVersion = x.Version, Title = x.Title, Description = x.Description, CoverUrl = x.LogoUrl, Type = x.ProjectField,
                Technologies = ProjectHubService.Technologies(x.Technologies).OrderBy(n => n).ToArray(),
                Role = x.Members.FirstOrDefault(m => m.UserId == userId && m.Status == ProjectMemberStatus.Active)?.Role ?? x.SubmitterRole,
                CompletedAt = x.CompletedAt,
                Verification = summaries.GetValueOrDefault(x.Id) is { } summary && summary.ProjectVersion == x.Version ? summary : null
            };
        });
    }

    public async Task<PortfolioProject[]> EligibleProjectList(Guid accountId, CancellationToken ct)
    {
        var profile = await Own(accountId, ct);
        RequireStudent(profile);
        return (await LoadProjects(profile.Id, null, ct)).Values.ToArray();
    }

    public async Task<PortfolioSkillCatalog[]> Catalog(CancellationToken ct) => await db.Skills.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ThenBy(s => s.Id).Select(s => new PortfolioSkillCatalog(s.Id, s.Name, s.IconUrl, s.Category == SkillCategory.ToolsAndOther ? "Tools & Other" : s.Category.HasValue ? s.Category.Value.ToString() : "")).ToArrayAsync(ct);
    private static PortfolioSkill[] ResolveSkills(string? json, PortfolioSkillCatalog[] catalog)
    {
        var items = Decode<PortfolioSkill[]>(json) ?? [];
        return items.Select(s => {
            var entry = catalog.FirstOrDefault(c => c.Id == s.SkillId || (s.SkillId is null && c.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)));
            return entry is null ? s : s with { SkillId = entry.Id, Name = entry.Name, Category = entry.Category, IconUrl = entry.IconUrl };
        }).Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToArray();
    }
    private static CareerSkill[] ReferenceSkills(PortfolioSkill[] skills, PortfolioSkillCatalog[] catalog) => skills.Select(s => {
        var entry = catalog.FirstOrDefault(c => s.SkillId.HasValue ? c.Id == s.SkillId : c.Name.Equals(s.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (entry is null) throw new AuthException("INVALID_SKILL_REFERENCE", "Vui lòng chọn kỹ năng từ danh mục.");
        return new CareerSkill(entry.Id, s.Level, s.YearsOfExperience);
    }).DistinctBy(s => s.SkillId).ToArray();
    public static void ValidateAppearance(ProfileAppearance appearance)
    {
        var p = appearance?.Profile;
        var keys = new ProfileAppearanceSettings().SectionOrder.Concat(["contact", "hero", "projects"]).ToArray();
        var validTemplateTheme = p is not null && (p.Template switch
        {
            "developer-modern" => p.Theme is "blue" or "amber" or "orange",
            "developer-showcase" => p.Theme is "mint" or "orange",
            "developer-landscape" => p.Theme is "blue" or "pink" or "mint",
            _ => false
        });
        if (p is null || !validTemplateTheme || p.Font is not ("Inter" or "System") || p.SectionOrder is null || p.HiddenSections is null || p.SectionOrder.Length > keys.Length || p.HiddenSections.Length > keys.Length || p.SectionOrder.Concat(p.HiddenSections).Any(k => !keys.Contains(k)) || p.SectionOrder.Distinct().Count() != p.SectionOrder.Length || p.HiddenSections.Distinct().Count() != p.HiddenSections.Length)
            throw new AuthException("INVALID_APPEARANCE", "Mẫu hoặc màu hồ sơ không hợp lệ.");
    }
    public async Task<PortfolioResponse> SaveAppearance(Guid accountId, ProfileAppearance appearance, CancellationToken ct)
    {
        ValidateAppearance(appearance);
        var p = await Own(accountId, ct);
        if (p.CareerProfile is null) { p.CareerProfile = new CareerProfile { UserId = p.Id }; db.CareerProfiles.Add(p.CareerProfile); }
        ApplyAppearance(p.CareerProfile, appearance);
        p.CareerProfile.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await Map(p, true, await Catalog(ct), ct);
    }

    private static ProfileAppearance NormalizeAppearance(ProfileAppearance appearance)
    {
        var profile = appearance.Profile ?? new();
        return appearance with { Profile = profile with { Theme = profile.Template == "developer-modern" && profile.Theme == "orange" ? "amber" : profile.Theme } };
    }

    private static void ApplyAppearance(CareerProfile career, ProfileAppearance appearance)
    {
        var root = Decode<JsonObject>(career.AppearanceJson) ?? new JsonObject();
        var existing = root["profile"] as JsonObject ?? new JsonObject();
        var next = JsonSerializer.SerializeToNode(NormalizeAppearance(appearance).Profile, Json)!.AsObject();
        // Display has its own endpoint; a stale editor must not overwrite a newer device preference.
        foreach (var property in next)
            if (property.Key != "showPortfolio") existing[property.Key] = property.Value?.DeepClone();
        root["profile"] = existing.DeepClone();
        career.AppearanceJson = root.ToJsonString(Json);
    }

    private static void RequireStudent(UserProfile profile)
    {
        if (profile.Account.Role != AccountRole.Student) throw new AuthException("STUDENT_PROFILE_REQUIRED", "Chức năng này chỉ dành cho hồ sơ sinh viên.", 403);
    }

    public async Task<PortfolioResponse> SaveDisplay(Guid accountId, bool showPortfolio, CancellationToken ct)
    {
        var p = await Own(accountId, ct); RequireStudent(p);
        if (p.CareerProfile is null) { p.CareerProfile = new CareerProfile { UserId = p.Id }; db.CareerProfiles.Add(p.CareerProfile); }
        var root = Decode<JsonObject>(p.CareerProfile.AppearanceJson) ?? new JsonObject();
        var profile = root["profile"] as JsonObject ?? JsonSerializer.SerializeToNode(new ProfileAppearanceSettings(), Json)!.AsObject();
        profile["showPortfolio"] = showPortfolio; root["profile"] = profile.DeepClone();
        p.CareerProfile.AppearanceJson = root.ToJsonString(Json); p.CareerProfile.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await Map(p, true, await Catalog(ct), ct);
    }

    private static PortfolioResponse ForVisitor(PortfolioResponse response)
    {
        var content = response.Portfolio;
        var hidden = (content.Appearance.Profile.HiddenSections ?? []).ToHashSet(StringComparer.Ordinal);
        var identity = response.Profile;
        if (hidden.Contains("hero")) { identity = identity with { Bio = null, CoverUrl = null }; content = content with { Headline = null, CareerObjective = null, Location = null, Availability = null }; }
        if (hidden.Contains("contact")) content = content with { ContactEmail = null, CvUrl = null, Location = null, Availability = null, SocialLinks = [] };
        if (hidden.Contains("skills")) content = content with { Skills = [] };
        if (hidden.Contains("projects")) content = content with { Projects = [] };
        else content = content with { Projects = content.Projects.Where(project => !hidden.Contains(project.Featured ? "featured-projects" : "other-projects")).ToArray() };
        if (hidden.Contains("journey")) content = content with { Education = [], Experience = [] };
        if (hidden.Contains("certificates")) content = content with { Certificates = [] };
        if (hidden.Contains("activities")) content = content with { Activities = [] };
        if (hidden.Contains("languages")) content = content with { Languages = [] };
        if (hidden.Contains("interests")) content = content with { Interests = [] };
        if (hidden.Contains("articles")) content = content with { Articles = [] };
        if (hidden.Contains("stats") || hidden.Contains("journey")) content = content with { YearsOfExperience = null, Gpa = null };
        return response with { Profile = identity, Portfolio = content, SkillCatalog = null };
    }
}
