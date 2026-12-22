using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Application.DTOs.Partner;
using UniNet.Application.Interfaces;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class PartnerService(UniNetDbContext db) : IPartnerService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset NoLaterThan = DateTimeOffset.UtcNow.AddDays(7);

    public async Task<PartnerDashboardResponse> GetDashboardAsync(Guid accountId, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        var now = DateTimeOffset.UtcNow;
        var jobs = db.Jobs.AsNoTracking().Where(x => x.PartnerId == profile.Id);
        var total = await jobs.CountAsync(ct);
        var published = await jobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Published &&
            (x.Deadline == null || x.Deadline > now), ct);
        var drafts = await jobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Draft, ct);
        var closed = await jobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Closed, ct);
        var expiring = await jobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Published &&
            x.Deadline != null && x.Deadline >= now && x.Deadline <= now.AddDays(7), ct);
        var appQuery = db.JobApplications.Where(x => x.Job.PartnerId == profile.Id);
        var appCounts = await appQuery.GroupBy(x => x.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        int AppCount(short status) => appCounts.Where(x => x.Status == status).Select(x => x.Count).FirstOrDefault();
        var openJobs = await jobs.Where(x => x.Status == (short)PartnerJobStatus.Published &&
                (x.Deadline == null || x.Deadline > now))
            .Include(x => x.JobSkills).ThenInclude(x => x.Skill)
            .OrderBy(x => x.Deadline).ThenByDescending(x => x.CreatedAt).Take(3).ToListAsync(ct);
        var counts = await GetApplicantCountsAsync(openJobs.Select(x => x.Id), ct);
        return new((profile.OrganizationName ?? profile.FullName), total, published, drafts, closed, expiring,
            appCounts.Sum(x => x.Count), AppCount((short)JobApplicationStatus.Pending), AppCount((short)JobApplicationStatus.Viewed),
            AppCount((short)JobApplicationStatus.Interview), AppCount((short)JobApplicationStatus.Accepted), AppCount((short)JobApplicationStatus.Rejected),
            openJobs.Select(x => ToJob(x, counts.GetValueOrDefault(x.Id))).ToList());
    }

    public async Task<PartnerJobsResponse> ListJobsAsync(Guid accountId, PartnerJobStatus? status, string? keyword,
        int page, int pageSize, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        ValidateStatus(status, allowExpired: true);
        Require(page >= 1, "INVALID_PAGE", "Page must be greater than or equal to 1.");
        Require(pageSize is >= 1 and <= 100, "INVALID_PAGE_SIZE", "Page size must be between 1 and 100.");
        ValidateMax(keyword, 100, "Keyword");
        var now = DateTimeOffset.UtcNow;
        var query = db.Jobs.AsNoTracking().Where(x => x.PartnerId == profile.Id);
        if (status == PartnerJobStatus.Expired)
            query = query.Where(x => x.Status == (short)PartnerJobStatus.Expired ||
                (x.Status == (short)PartnerJobStatus.Published && x.Deadline <= now));
        else if (status.HasValue)
            query = query.Where(x => x.Status == (short)status.Value &&
                (status != PartnerJobStatus.Published || x.Deadline == null || x.Deadline > now));
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim();
            query = query.Where(x => x.Title.Contains(term));
        }
        var totalItems = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize)
            .Include(x => x.JobSkills).ThenInclude(x => x.Skill).ToListAsync(ct);
        var applicantCounts = await GetApplicantCountsAsync(rows.Select(x => x.Id), ct);
        var allPartnerJobs = db.Jobs.AsNoTracking().Where(x => x.PartnerId == profile.Id);
        var total = await allPartnerJobs.CountAsync(ct);
        var published = await allPartnerJobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Published &&
            (x.Deadline == null || x.Deadline > now), ct);
        var drafts = await allPartnerJobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Draft, ct);
        var closingSoon = await allPartnerJobs.CountAsync(x => x.Status == (short)PartnerJobStatus.Published &&
            x.Deadline != null && x.Deadline >= now && x.Deadline <= now.AddDays(7), ct);
        return new(page, pageSize, totalItems, (int)(((long)totalItems + pageSize - 1) / pageSize), total, published, drafts,
            closingSoon, rows.Select(x => ToJob(x, applicantCounts.GetValueOrDefault(x.Id))).ToList());
    }

    public async Task<PartnerJobResponse> GetJobAsync(Guid accountId, Guid jobId, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        var job = await OwnedJobs(profile.Id).Include(x => x.JobSkills).ThenInclude(x => x.Skill)
            .FirstOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new PartnerException("JOB_NOT_FOUND", "Job post was not found.", 404);
        var applicantCount = await db.JobApplications.CountAsync(x => x.JobId == job.Id, ct);
        return ToJob(job, applicantCount);
    }

    public async Task<PartnerJobResponse> CreateJobAsync(Guid accountId, SavePartnerJobRequest request, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        ValidateJob(request);
        if (request.Status == PartnerJobStatus.Published) await EnsurePartnerVerifiedAsync(profile, ct);
        var skills = await LoadSkillsAsync(request.Skills, request.Status == PartnerJobStatus.Published, ct);
        var now = DateTimeOffset.UtcNow;
        var job = new Job
        {
            Id = Guid.NewGuid(), PartnerId = profile.Id, Partner = profile,
            Title = request.Title!.Trim(),
            WorkType = request.WorkType.HasValue ? (short?)request.WorkType.Value : null, EmploymentType = request.EmploymentType.HasValue ? (short?)request.EmploymentType.Value : null, JobField = request.JobField?.Trim(),
            MinSalaryVnd = request.MinSalaryVnd, MaxSalaryVnd = request.MaxSalaryVnd,
            Location = request.Location?.Trim(), Description = request.Description?.Trim(),
            RequiredJson = SerializeRequirements(request), BenefitsJson = JsonSerializer.Serialize(request.Benefits ?? [], JsonOptions),
            Status = (short)request.Status, StartAt = request.StartAt ?? (request.Status == PartnerJobStatus.Published ? now : null), Deadline = request.Deadline,
            CreatedAt = now, UpdatedAt = now
        };
        foreach (var requestedSkill in skills.Where(x => job.JobSkills.All(existing => existing.SkillId != x.skill.Id)))
        {
            var link = new JobSkill { JobId = job.Id, SkillId = requestedSkill.skill.Id, Job = job, Skill = requestedSkill.skill, RequirementType = (short)requestedSkill.requirementType };
            job.JobSkills.Add(link);
        }
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        return ToJob(job, 0);
    }

    public async Task<PartnerJobResponse> UpdateJobAsync(Guid accountId, Guid jobId, SavePartnerJobRequest request, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        if (request.Status == PartnerJobStatus.Published) await EnsurePartnerVerifiedAsync(profile, ct);
        var job = await OwnedJobs(profile.Id).Include(x => x.JobSkills).ThenInclude(x => x.Skill)
            .FirstOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new PartnerException("JOB_NOT_FOUND", "Job post was not found.", 404);
        var now = DateTimeOffset.UtcNow;
        var lockedFields = job.Status != (short)PartnerJobStatus.Draft &&
            (job.StartAt is null || job.StartAt <= now.AddMinutes(5));
        if (lockedFields)
        {
            ValidateStatus(request.Status, allowExpired: false);
            ValidateDeadline(request.Deadline, request.Status, now);
            job.Status = (short)request.Status;
            job.Deadline = request.Deadline;
            job.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            var lockedApplicantCount = await db.JobApplications.CountAsync(x => x.JobId == job.Id, ct);
            return ToJob(job, lockedApplicantCount);
        }
        ValidateJob(request);
        var skills = await LoadSkillsAsync(request.Skills, request.Status == PartnerJobStatus.Published, ct);
        var requestedSkills = skills.ToDictionary(x => x.skill.Id);
        foreach (var existing in job.JobSkills.ToList())
        {
            if (!requestedSkills.TryGetValue(existing.SkillId, out var requestedSkill))
            {
                db.JobSkills.Remove(existing);
                job.JobSkills.Remove(existing);
            }
            else
            {
                existing.RequirementType = (short)requestedSkill.requirementType;
            }
        }
        job.Title = request.Title!.Trim();
        job.WorkType = request.WorkType.HasValue ? (short?)request.WorkType.Value : null;
        job.EmploymentType = request.EmploymentType.HasValue ? (short?)request.EmploymentType.Value : null;
        job.JobField = request.JobField?.Trim();
        job.MinSalaryVnd = request.MinSalaryVnd;
        job.MaxSalaryVnd = request.MaxSalaryVnd;
        job.Location = request.Location?.Trim();
        job.Description = request.Description?.Trim();
        job.RequiredJson = SerializeRequirements(request);
        job.BenefitsJson = JsonSerializer.Serialize(request.Benefits ?? [], JsonOptions);
        var startsImmediatelyOnFirstPublish = request.Status == PartnerJobStatus.Published &&
            job.Status != (short)PartnerJobStatus.Published && request.StartAt is null;
        job.Status = (short)request.Status;
        job.StartAt = startsImmediatelyOnFirstPublish ? now : request.StartAt;
        job.Deadline = request.Deadline;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var requestedSkill in skills.Where(x => job.JobSkills.All(existing => existing.SkillId != x.skill.Id)))
        {
            var link = new JobSkill { JobId = job.Id, SkillId = requestedSkill.skill.Id, Job = job, Skill = requestedSkill.skill, RequirementType = (short)requestedSkill.requirementType };
            job.JobSkills.Add(link);
        }
        await db.SaveChangesAsync(ct);
        var applicantCount = await db.JobApplications.CountAsync(x => x.JobId == job.Id, ct);
        return ToJob(job, applicantCount);
    }

    public async Task<PartnerJobResponse> UpdateJobStatusAsync(Guid accountId, Guid jobId, PartnerJobStatus status, CancellationToken ct)
    {
        ValidateStatus(status, allowExpired: false);
        var now = DateTimeOffset.UtcNow;
        var profile = await GetPartnerProfileAsync(accountId, ct);
        var job = await OwnedJobs(profile.Id).Include(x => x.JobSkills).ThenInclude(x => x.Skill)
            .FirstOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new PartnerException("JOB_NOT_FOUND", "Job post was not found.", 404);
        if (status == PartnerJobStatus.Published) await EnsurePartnerVerifiedAsync(profile, ct);
        if (status == PartnerJobStatus.Published && job.Deadline is not null && job.Deadline <= now)
            throw new PartnerException("INVALID_DEADLINE", "A job with a past deadline cannot be published.");
        job.Status = (short)status;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var applicantCount = await db.JobApplications.CountAsync(x => x.JobId == job.Id, ct);
        return ToJob(job, applicantCount);
    }

    public async Task<IReadOnlyList<PartnerApplicantResponse>> ListApplicantsAsync(Guid accountId, Guid jobId, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        if (!await OwnedJobs(profile.Id).AnyAsync(x => x.Id == jobId, ct))
            throw new PartnerException("JOB_NOT_FOUND", "Không tìm thấy bài đăng.", 404);
        var applications = await db.JobApplications.AsNoTracking().Where(x => x.JobId == jobId)
            .Include(x => x.Student).OrderByDescending(x => x.AppliedAt).ThenBy(x => x.Id).ToListAsync(ct);
        var rounds = applications.GroupBy(x => x.StudentUserId).SelectMany(group => group
            .OrderBy(x => x.AppliedAt).ThenBy(x => x.Id)
            .Select((application, index) => new { application.Id, Round = index + 1 }))
            .ToDictionary(x => x.Id, x => x.Round);
        return applications.Select(application => ToApplicant(application, rounds[application.Id])).ToList();
    }

    public async Task<PartnerApplicantResponse> UpdateApplicantStatusAsync(Guid accountId, Guid jobId,
        Guid applicationId, JobApplicationStatus status, CancellationToken ct)
    {
        Require(Enum.IsDefined(status), "INVALID_APPLICATION_STATUS", "Trạng thái hồ sơ không hợp lệ.");
        var profile = await GetPartnerProfileAsync(accountId, ct);
        var application = await db.JobApplications.Include(x => x.Student)
            .FirstOrDefaultAsync(x => x.Id == applicationId && x.JobId == jobId && x.Job.PartnerId == profile.Id, ct)
            ?? throw new PartnerException("APPLICATION_NOT_FOUND", "Không tìm thấy hồ sơ ứng tuyển.", 404);
        var latestApplicationId = await db.JobApplications.AsNoTracking()
            .Where(x => x.JobId == jobId && x.StudentUserId == application.StudentUserId)
            .OrderByDescending(x => x.AppliedAt).ThenByDescending(x => x.Id)
            .Select(x => x.Id).FirstAsync(ct);
        if (latestApplicationId != application.Id)
            throw new PartnerException("APPLICATION_SUPERSEDED", "Lượt nộp cũ được giữ để đối chiếu và không thể cập nhật trạng thái.", 409);
        if (!CanTransitionApplicationStatus((JobApplicationStatus)application.Status, status))
            throw new PartnerException("INVALID_APPLICATION_TRANSITION", "Hồ sơ chỉ được chuyển trạng thái theo chiều tiến. Đã nhận và Từ chối là trạng thái kết thúc.", 409);
        application.Status = (short)status;
        application.UpdatedAt = DateTimeOffset.UtcNow;
        var statusLabel = status switch
        {
            JobApplicationStatus.Accepted => "được chấp nhận",
            JobApplicationStatus.Rejected => "bị từ chối",
            JobApplicationStatus.Interview => "được mời phỏng vấn",
            JobApplicationStatus.Viewed => "được xem",
            _ => "được cập nhật"
        };
        await NotificationService.EnqueueAsync(db, [application.Student.AccountId],
            new("recruitment.application.status", "Recruitment", "Cập nhật hồ sơ ứng tuyển",
                $"Hồ sơ ứng tuyển của bạn đã {statusLabel}.", "JobApplication", application.Id,
                EventKey: $"application:{application.Id}:status:{(short)status}", SenderUserId: accountId), ct);
        await db.SaveChangesAsync(ct);
        var roundIds = await db.JobApplications.AsNoTracking().Where(x => x.StudentUserId == application.StudentUserId && x.JobId == jobId)
            .OrderBy(x => x.AppliedAt).ThenBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        return ToApplicant(application, roundIds.IndexOf(application.Id) + 1);
    }

    public async Task DeleteJobAsync(Guid accountId, Guid jobId, CancellationToken ct)
    {
        var profile = await GetPartnerProfileAsync(accountId, ct);
        var job = await OwnedJobs(profile.Id).FirstOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new PartnerException("JOB_NOT_FOUND", "Job post was not found.", 404);

        if (await db.JobApplications.AnyAsync(x => x.JobId == job.Id, ct))
            throw new PartnerException("JOB_HAS_APPLICATIONS", "A job with applications cannot be deleted.", 409);
        if (await db.StudentSavedJobs.AnyAsync(x => x.JobId == job.Id, ct))
            throw new PartnerException("JOB_HAS_SAVED_STUDENTS", "A job saved by students cannot be deleted.", 409);

        db.Jobs.Remove(job);
        await db.SaveChangesAsync(ct);
    }

    private IQueryable<Job> OwnedJobs(Guid partnerId) => db.Jobs.Where(x => x.PartnerId == partnerId);

    private async Task<UserProfile> GetPartnerProfileAsync(Guid accountId, CancellationToken ct)
    {
        var account = await db.Accounts.Include(x => x.Profile).SingleOrDefaultAsync(x => x.Id == accountId, ct)
            ?? throw new PartnerException("ACCOUNT_NOT_FOUND", "Account was not found.", 404);
        Require(account.Role == AccountRole.Partner && account.Status == AccountStatus.Active,
            "FORBIDDEN", "Only active partner accounts can access recruitment features.", 403);
        return account.Profile ?? throw new PartnerException("PROFILE_NOT_FOUND", "Partner profile was not found.", 404);
    }
    private async Task EnsurePartnerVerifiedAsync(UserProfile profile, CancellationToken ct)
    {
        var latestStatus = await db.UserVerifications.AsNoTracking()
            .Where(x => x.UserId == profile.Id && x.VerificationType == VerificationType.Partner)
            .OrderByDescending(x => x.SubmittedAt).ThenByDescending(x => x.CreatedAt)
            .Select(x => (VerificationStatus?)x.Status).FirstOrDefaultAsync(ct);
        Require(profile.IsVerified && latestStatus == VerificationStatus.Approved,
            "PARTNER_VERIFICATION_REQUIRED", "Hồ sơ đối tác cần được admin xác minh trước khi đăng tuyển công khai.", 403);
    }
    private async Task<List<(Skill skill, JobSkillRequirementType requirementType)>> LoadSkillsAsync(
        IReadOnlyList<JobSkillInput>? inputs, bool createMissing, CancellationToken ct)
    {
        var requested = inputs ?? [];
        Require(requested.All(x => x is not null && Enum.IsDefined(x.RequirementType)), "INVALID_SKILL_REQUIREMENT", "Skill entries and requirement types must be valid.");
        Require(requested.All(x => x!.SkillId.HasValue != !string.IsNullOrWhiteSpace(x.Name)), "INVALID_SKILL", "Each skill must have either a catalog ID or a name.");
        Require(requested.Select(x => x!.SkillId.HasValue ? $"id:{x.SkillId}" : $"name:{x.Name!.Trim()}")
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() == requested.Count,
            "DUPLICATE_SKILL", "A skill can only be added once to a job.");
        var idInputs = requested.Where(x => x!.SkillId.HasValue).ToList();
        var ids = idInputs.Select(x => x!.SkillId!.Value).ToArray();
        var skillsById = await db.Skills.Where(x => ids.Contains(x.Id) && x.IsActive).ToDictionaryAsync(x => x.Id, ct);
        Require(skillsById.Count == ids.Length, "SKILL_NOT_FOUND", "One or more selected skills are unavailable.", 404);
        var resolved = idInputs.Select(x => (skill: skillsById[x!.SkillId!.Value], requirementType: x.RequirementType)).ToList();

        foreach (var input in requested.Where(x => !x!.SkillId.HasValue))
        {
            if (!createMissing) continue;
            var name = input!.Name!.Trim();
            var normalized = name.ToLowerInvariant();
            var skill = await db.Skills.FirstOrDefaultAsync(x => x.Name.ToLower() == normalized, ct);
            if (skill is null)
            {
                skill = new Skill { Id = Guid.NewGuid(), Name = name, IconUrl = null, Category = null, IsActive = true };
                db.Skills.Add(skill);
            }
            resolved.Add((skill, input.RequirementType));
        }
        Require(resolved.Select(x => x.skill.Id).Distinct().Count() == resolved.Count,
            "DUPLICATE_SKILL", "A skill can only be added once to a job.");
        return resolved;
    }

    private async Task<Dictionary<Guid, int>> GetApplicantCountsAsync(IEnumerable<Guid> jobIds, CancellationToken ct)
    {
        var ids = jobIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await db.JobApplications.Where(x => ids.Contains(x.JobId)).GroupBy(x => x.JobId)
            .Select(g => new { JobId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.JobId, x => x.Count, ct);
    }

    private static PartnerJobResponse ToJob(Job job, int applicantCount)
    {
        var requirements = DeserializeRequirements(job.RequiredJson);
        return new(job.Id, job.Title, job.WorkType.HasValue ? (JobWorkType?)job.WorkType.Value : null, job.EmploymentType.HasValue ? (JobEmploymentType?)job.EmploymentType.Value : null, job.JobField,
            job.MinSalaryVnd, job.MaxSalaryVnd,
            job.Location, job.Description, GetStatus(job), job.StartAt, job.Deadline,
            requirements.Responsibilities, requirements.RequiredQualifications, requirements.PreferredQualifications,
            requirements.ProjectAreas,
            job.JobSkills.OrderBy(x => x.RequirementType).ThenBy(x => x.Skill.Name)
                .Select(x => new JobSkillResponse(x.SkillId, x.Skill.Name, x.Skill.Category is { } category ? (short)category : null, (JobSkillRequirementType)x.RequirementType, x.Skill.IconUrl))
                .Concat(job.Status == (short)PartnerJobStatus.Draft
                    ? (requirements.PendingSkills ?? []).Select(skill => new JobSkillResponse(null, skill.Name, null, skill.RequirementType))
                    : [])
                .ToList(),
            DeserializeBenefits(job.BenefitsJson), applicantCount, job.ViewCount, job.CreatedAt, job.UpdatedAt);
    }

    private static PartnerApplicantResponse ToApplicant(JobApplication application, int applicationRound) => new(
        application.Id, application.JobId, application.StudentUserId, application.Student.FullName,
        application.Student.Nickname, application.Student.UniversityName, application.Student.Major,
        application.Student.AvatarUrl, application.CoverMessage, application.AiMatchScore,
        (JobApplicationStatus)application.Status, application.AppliedAt, application.UpdatedAt,
        ReadSubmittedPortfolio(application.ProfileSnapshot), applicationRound);

    private static UniNet.Application.PortfolioResponse? ReadSubmittedPortfolio(string? snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot)) return null;
        try
        {
            using var document = JsonDocument.Parse(snapshot);
            return document.RootElement.TryGetProperty("portfolio", out var portfolio)
                ? JsonSerializer.Deserialize<UniNet.Application.PortfolioResponse>(portfolio.GetRawText(), JsonOptions)
                : null;
        }
        catch (JsonException) { return null; }
    }

    private static PartnerJobStatus GetStatus(Job job) => job.Status == (short)PartnerJobStatus.Published &&
        job.Deadline is not null && job.Deadline <= DateTimeOffset.UtcNow ? PartnerJobStatus.Expired : (PartnerJobStatus)job.Status;

    private static string SerializeRequirements(SavePartnerJobRequest request) => JsonSerializer.Serialize(new JobRequirementsDocument(
        CleanLines(request.Responsibilities), CleanLines(request.RequiredQualifications), CleanLines(request.PreferredQualifications),
        CleanLines(request.ProjectAreas), request.Status == PartnerJobStatus.Draft
            ? (request.Skills ?? []).Where(x => x.SkillId is null && !string.IsNullOrWhiteSpace(x.Name))
                .Select(x => new PendingJobSkill(x.Name!.Trim(), x.RequirementType)).DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : []), JsonOptions);

    private static JobRequirementsDocument DeserializeRequirements(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return JobRequirementsDocument.Empty;
        try { return JsonSerializer.Deserialize<JobRequirementsDocument>(json, JsonOptions) ?? JobRequirementsDocument.Empty; }
        catch (JsonException) { return JobRequirementsDocument.Empty; }
    }

    private static IReadOnlyList<JobBenefitInput> DeserializeBenefits(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<JobBenefitInput>>(json, JsonOptions) ?? []; }
        catch (JsonException) { return []; }
    }

    private static IReadOnlyList<string> CleanLines(IReadOnlyList<string>? values) =>
        (values ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList();

    private static void ValidateDeadline(DateTimeOffset? deadline, PartnerJobStatus status, DateTimeOffset now)
    {
        if (status == PartnerJobStatus.Published)
            Require(deadline is not null && deadline > now, "INVALID_DEADLINE", "A published job must have a future deadline.");
        else if (deadline.HasValue)
            Require(deadline > now, "INVALID_DEADLINE", "An entered application deadline must be in the future.");
    }
    private static void ValidateJob(SavePartnerJobRequest request, bool allowLockedStartAt = false)
    {
        var now = DateTimeOffset.UtcNow;
        ValidateRequired(request.Title, 255, "Title");
        if (request.Status == PartnerJobStatus.Published)
        {
            ValidateRequired(request.Location, 255, "Location");
            ValidateRequired(request.Description, 20000, "Description");
            ValidateRequired(request.JobField, 150, "JobField");
            Require(request.WorkType.HasValue && Enum.IsDefined(request.WorkType.Value), "INVALID_WORK_TYPE", "Work type is invalid.");
            Require(request.EmploymentType.HasValue && Enum.IsDefined(request.EmploymentType.Value), "INVALID_EMPLOYMENT_TYPE", "Employment type is invalid.");
        }
        else
        {
            ValidateMax(request.Location, 255, "Location");
            ValidateMax(request.Description, 20000, "Description");
            ValidateMax(request.JobField, 150, "JobField");
            Require(!request.WorkType.HasValue || Enum.IsDefined(request.WorkType.Value), "INVALID_WORK_TYPE", "Work type is invalid.");
            Require(!request.EmploymentType.HasValue || Enum.IsDefined(request.EmploymentType.Value), "INVALID_EMPLOYMENT_TYPE", "Employment type is invalid.");
        }
        ValidateStatus(request.Status, allowExpired: false);
        ValidateDeadline(request.Deadline, request.Status, now);
        Require(request.StartAt is null || request.Deadline is null || request.StartAt < request.Deadline,
            "INVALID_DATE_RANGE", "Start date must be before the application deadline.");
        Require(request.StartAt is null || request.StartAt >= now.AddMinutes(5) || allowLockedStartAt,
            "INVALID_START_AT", "Thời gian bắt đầu nhận hồ sơ phải cách hiện tại ít nhất 5 phút.");
        Require(request.StartAt is null || request.StartAt.Value.Minute % 15 == 0 || allowLockedStartAt,
            "INVALID_START_AT", "Thời gian bắt đầu nhận hồ sơ phải theo mốc 15 phút.");
        Require(request.MinSalaryVnd is null or >= 1_000_000m && request.MaxSalaryVnd is null or >= 1_000_000m,
            "INVALID_SALARY", "Each provided salary must be at least 1,000,000 VND.");
        const decimal maxSalary = 99_999_999_999_999m;
        Require(request.MinSalaryVnd is null or <= maxSalary && request.MaxSalaryVnd is null or <= maxSalary,
            "INVALID_SALARY", "Salary exceeds the supported VND range.");
        Require(request.MinSalaryVnd is null || decimal.Truncate(request.MinSalaryVnd.Value) == request.MinSalaryVnd.Value,
            "INVALID_SALARY", "Salary must be a whole VND amount.");
        Require(request.MaxSalaryVnd is null || decimal.Truncate(request.MaxSalaryVnd.Value) == request.MaxSalaryVnd.Value,
            "INVALID_SALARY", "Salary must be a whole VND amount.");
        Require(request.MinSalaryVnd is null || request.MaxSalaryVnd is null || request.MinSalaryVnd <= request.MaxSalaryVnd,
            "INVALID_SALARY_RANGE", "Minimum salary cannot exceed maximum salary.");
        ValidateLines(request.Responsibilities, 50, 2000, "Responsibility");
        ValidateLines(request.RequiredQualifications, 50, 2000, "Required qualification");
        ValidateLines(request.PreferredQualifications, 50, 2000, "Preferred qualification");
        ValidateLines(request.ProjectAreas, 50, 255, "Project area");
        Require((request.Skills?.Count ?? 0) <= 100, "TOO_MANY_SKILLS", "A job can have at most 100 skills.");
        Require((request.Benefits?.Count ?? 0) <= 30, "TOO_MANY_BENEFITS", "A job can have at most 30 benefits.");
        Require((request.Skills ?? []).All(x => x is not null), "INVALID_SKILL", "Skill entries cannot be null.");
        Require((request.Skills ?? []).All(x => x!.SkillId.HasValue != !string.IsNullOrWhiteSpace(x.Name) &&
                (x.Name is null || x.Name.Trim().Length <= 100)),
            "INVALID_SKILL", "Each skill must have either a catalog ID or a name of at most 100 characters.");
        Require((request.Benefits ?? []).All(x => x is not null), "INVALID_BENEFIT", "Benefit entries cannot be null.");
        foreach (var benefit in request.Benefits ?? [])
        {
            ValidateRequired(benefit!.Title, 255, "Benefit title");
            ValidateMax(benefit.Description, 2000, "Benefit description");
            Require(!string.IsNullOrWhiteSpace(benefit.Description), "INVALID_BENEFIT", "Benefit description is required.");
        }
    }

    private static bool CanTransitionApplicationStatus(JobApplicationStatus current, JobApplicationStatus next)
    {
        if (current == next) return true;
        return current switch
        {
            JobApplicationStatus.Pending => next is JobApplicationStatus.Viewed or JobApplicationStatus.Interview or JobApplicationStatus.Accepted or JobApplicationStatus.Rejected,
            JobApplicationStatus.Viewed => next is JobApplicationStatus.Interview or JobApplicationStatus.Accepted or JobApplicationStatus.Rejected,
            JobApplicationStatus.Interview => next is JobApplicationStatus.Accepted or JobApplicationStatus.Rejected,
            _ => false,
        };
    }

    private static void ValidateStatus(PartnerJobStatus? status, bool allowExpired)
    {
        if (status.HasValue) ValidateStatus(status.Value, allowExpired);
    }

    private static void ValidateStatus(PartnerJobStatus status, bool allowExpired)
    {
        Require(Enum.IsDefined(status) && (allowExpired || status != PartnerJobStatus.Expired),
            "INVALID_JOB_STATUS", "Job status is invalid.");
    }

    private static void ValidateLines(IReadOnlyList<string>? values, int maxItems, int maxLength, string field)
    {
        Require((values?.Count ?? 0) <= maxItems, "TOO_MANY_ITEMS", $"At most {maxItems} {field.ToLowerInvariant()} items are allowed.");
        Require((values ?? []).All(x => x is not null), "INVALID_FIELD", $"{field} entries cannot be null.");
        foreach (var value in values ?? []) ValidateMax(value, maxLength, field);
    }
    private static void ValidateRequired(string? value, int maxLength, string field)
        => Require(!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= maxLength, "INVALID_FIELD", $"{field} is required and must be at most {maxLength} characters.");
    private static void ValidateMax(string? value, int maxLength, string field)
        => Require(value is null || value.Length <= maxLength, "INVALID_FIELD", $"{field} must be at most {maxLength} characters.");    private static void Require(bool condition, string code, string message, int status = 400)
    {
        if (!condition) throw new PartnerException(code, message, status);
    }

    private sealed record JobRequirementsDocument(
        IReadOnlyList<string> Responsibilities,
        IReadOnlyList<string> RequiredQualifications,
        IReadOnlyList<string> PreferredQualifications,
        IReadOnlyList<string> ProjectAreas,
        IReadOnlyList<PendingJobSkill>? PendingSkills = null)
    {
        public static JobRequirementsDocument Empty { get; } = new([], [], [], [], []);
    }

    private sealed record PendingJobSkill(string Name, JobSkillRequirementType RequirementType);
}
