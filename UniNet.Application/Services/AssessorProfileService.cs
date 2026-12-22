using System.Data;
using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Domain;

namespace UniNet.Application.Services;

public sealed partial class ProfileService
{
    public async Task<AssessorPublicProfileResponse> GetAssessorProfileAsync(Guid profileId, Guid viewerAccountId, CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == viewerAccountId && a.Status == AccountStatus.Active, ct))
            throw new AuthException("FORBIDDEN", "An active account is required.", 403);
        var p = await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == profileId &&
            p.Account.Role == AccountRole.Assessor && p.Account.Status == AccountStatus.Active, ct)
            ?? throw new AuthException("ASSESSOR_NOT_FOUND", "Assessor profile not found. Use the profile userId, not accountId.", 404);
        var specializations = await db.AssessorSpecializations.AsNoTracking().Where(s => s.AssessorUserId == p.Id)
            .OrderBy(s => s.Specialization.Name).ThenBy(s => s.SpecializationId)
            .Select(s => new SpecializationResponse(s.SpecializationId, s.Specialization.Code, s.Specialization.Name, s.Specialization.IsActive))
            .ToListAsync(ct);
        return new(p.Id, p.AccountId, AccountRole.Assessor, p.FullName, p.Nickname, p.AvatarUrl, p.CoverUrl, p.Bio,
            p.ContactEmail, p.Phone, p.Address, p.IsVerified, AuthMapping.ToAssessorResponse(p.AssessorJson),
            specializations, p.CreatedAt, p.UpdatedAt);
    }

    private static string? ProfessionalLink(string? value)
    {
        var text = Optional(value); Max(text, 2048, "Liên kết");
        if (text != null && (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)))
            throw new AuthException("INVALID_PROFILE", "Liên kết phải là URL http hoặc https hợp lệ.");
        return text;
    }

    private static AssessorProfileData? AssessorData(AssessorProfileDetails? details, string[] expertise)
    {
        if (details == null) return null;
        Max(details.JobTitle, 150, "Chức danh"); Max(details.CompanyName, 255, "Công ty");
        Max(details.Education, 255, "Trình độ học vấn"); Max(details.University, 255, "Trường đại học");
        if (details.YearsOfExperience is < 0 or > 80)
            throw new AuthException("INVALID_PROFILE", "Số năm kinh nghiệm phải từ 0 đến 80.");
        return new()
        {
            JobTitle = Optional(details.JobTitle), CompanyName = Optional(details.CompanyName), YearsOfExperience = details.YearsOfExperience,
            Expertise = expertise,
            Education = Optional(details.Education), University = Optional(details.University), LinkedInUrl = ProfessionalLink(details.LinkedInUrl),
            GitHubUrl = ProfessionalLink(details.GitHubUrl), PortfolioUrl = ProfessionalLink(details.PortfolioUrl)
        };
    }

    // The same catalog IDs are used by the profile and the assignment eligibility policy.
    private async Task<List<Specialization>> ResolveExpertiseAsync(string[] expertise, CancellationToken ct)
    {
        if (expertise.Length == 0) return [];
        if (expertise.Length > 30 || expertise.Any(x => string.IsNullOrWhiteSpace(x) || x.Trim().Length > 255))
            throw new AuthException("INVALID_EXPERTISE", "Select up to 30 active specializations from the catalog.", 400);

        var catalog = await db.Specializations.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var selected = new List<Specialization>();
        foreach (var value in expertise.Select(x => x.Trim()))
        {
            // Accept IDs, or an unambiguous catalog label for legacy clients.
            var matches = Guid.TryParse(value, out var id)
                ? catalog.Where(s => s.Id == id).ToArray()
                : catalog.Where(s => string.Equals(s.Name, value, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1)
                throw new AuthException("INVALID_EXPERTISE", "All expertise selections must identify an active specialization. Use its ID if names are ambiguous.", 400);
            if (selected.All(s => s.Id != matches[0].Id))
                selected.Add(matches[0]);
        }
        return selected;
    }

    private async Task UpdateOwnSpecializationsAsync(Guid userId, List<Specialization> selected, CancellationToken ct)
    {
        var ids = selected.Select(s => s.Id).ToArray();
        var current = await db.AssessorSpecializations.Where(s => s.AssessorUserId == userId).ToListAsync(ct);
        var removed = current.Where(s => !ids.Contains(s.SpecializationId)).ToArray();
        var removedIds = removed.Select(s => s.SpecializationId).ToArray();

        // Do not invalidate a student's reservation or an unfinished assigned assessment.
        var now = DateTimeOffset.UtcNow;
        if (removedIds.Length > 0 && await db.ProjectVerifications.AnyAsync(v =>
            v.Status == ProjectVerificationStatus.Pending &&
            v.Project.SpecializationId.HasValue && removedIds.Contains(v.Project.SpecializationId.Value) &&
            ((v.ReservedVerificatorUserId == userId &&
                (v.BookingStatus == VerificationBookingStatus.Confirmed ||
                 v.BookingStatus == VerificationBookingStatus.Legacy ||
                 (v.BookingStatus == VerificationBookingStatus.Held && v.ReservedUntil > now))) ||
             v.Assignments.Any(a => a.AssignedToUserId == userId &&
                (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue))), ct))
            throw new AuthException("SPECIALIZATION_IN_USE", "Cannot remove a specialization required by a pending booking or assessment.", 409);

        db.AssessorSpecializations.RemoveRange(removed);
        foreach (var id in ids.Where(id => current.All(s => s.SpecializationId != id)))
            db.AssessorSpecializations.Add(new() { AssessorUserId = userId, SpecializationId = id });
    }

    public async Task<AccountResponse> Assessor(Guid accountId, AssessorProfileRequest request, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var account = await Load(accountId, AccountRole.Assessor, ct);
            var p = account.Profile!;
            ValidateName(request.FullName); Max(request.Bio, 4000, "Giới thiệu"); Max(request.ContactEmail, 255, "Email liên hệ");
            Max(request.Phone, 30, "Điện thoại"); Max(request.Address, 2000, "Địa chỉ"); ValidateContact(request.ContactEmail, request.Phone);

            // null/omitted Expertise preserves existing qualifications; [] explicitly removes them.
            var selected = request.AssessorJson?.Expertise is { } expertise ? await ResolveExpertiseAsync(expertise, ct) : null;
            var labels = selected?.Select(s => s.Name).ToArray() ?? p.AssessorJson?.Expertise ?? [];
            var details = AssessorData(request.AssessorJson, labels);
            var nickname = Nickname(request.Nickname, p.Nickname);
            await PortraitAssetPolicy.RetainReference(db, accountId, request.AvatarUrl, p.AvatarUrl, ct);
            await PortraitAssetPolicy.RetainReference(db, accountId, request.CoverUrl, p.CoverUrl, ct);
            if (selected != null) await UpdateOwnSpecializationsAsync(p.Id, selected, ct);
            p.FullName = request.FullName.Trim(); p.Nickname = nickname; p.AvatarUrl = Optional(request.AvatarUrl); p.CoverUrl = Optional(request.CoverUrl);
            p.Bio = Optional(request.Bio); p.ContactEmail = Optional(request.ContactEmail); p.Phone = Optional(request.Phone); p.Address = Optional(request.Address);
            p.AssessorJson = details; p.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return AuthMapping.ToResponse(account);
        }
        catch (Exception ex) when (DatabaseWriteConflicts.IsWriteConflict(ex))
        {
            throw new AuthException("SPECIALIZATION_CONFLICT", "Specializations changed concurrently. Reload and retry.", 409);
        }
    }

    public async Task<AccountResponse> ClearAssessor(Guid accountId, CancellationToken ct)
    {
        var account = await Load(accountId, AccountRole.Assessor, ct);
        account.Profile!.AssessorJson = null; account.Profile.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct); return AuthMapping.ToResponse(account);
    }
}
