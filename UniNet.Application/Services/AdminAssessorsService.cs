using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class AdminAssessorsService(UniNetDbContext db)
{
    // Account and profile are separate IDs. Never use email to link an onboarding to an account.
    private IQueryable<UserProfile> Assessors() => db.UserProfiles.AsNoTracking()
        .Where(p => p.Account.Role == AccountRole.Assessor && p.Account.Status != AccountStatus.Deleted);

    public async Task<AdminAssessorsResponse> ListAsync(Guid actor, AdminAssessorQuery request, CancellationToken ct)
    {
        await RequireAdmin(actor, ct);
        AdminUsersService.ValidatePage(request.Page, request.PageSize);
        if (request.Keyword?.Length > 255 || request.SpecializationId == Guid.Empty ||
            request.Status.HasValue && (!Enum.IsDefined(request.Status.Value) || request.Status == AccountStatus.Deleted))
            throw AdminUsersService.Invalid();

        var query = Assessors();
        // Pending accounts normally belong to the onboarding tab; they remain explicitly queryable.
        query = request.Status.HasValue
            ? query.Where(p => p.Account.Status == request.Status.Value)
            : query.Where(p => p.Account.Status == AccountStatus.Active || p.Account.Status == AccountStatus.Suspended);
        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var term = request.Keyword.Trim().ToLowerInvariant();
            var id = Guid.TryParse(term, out var parsed) ? parsed : Guid.Empty;
            query = query.Where(p => p.Id == id || p.AccountId == id ||
                p.FullName.ToLower().Contains(term) || p.Nickname.ToLower().Contains(term) ||
                p.Account.Email.ToLower().Contains(term));
        }
        if (request.SpecializationId is Guid specializationId)
            query = query.Where(p => db.AssessorSpecializations.Any(s =>
                s.AssessorUserId == p.Id && s.SpecializationId == specializationId));

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(p => p.FullName).ThenBy(p => p.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)
            .Select(p => new
            {
                p.AccountId, ProfileId = p.Id, p.FullName, p.Account.Email, p.AvatarUrl,
                JobTitle = p.AssessorJson == null ? null : p.AssessorJson.JobTitle,
                YearsOfExperience = p.AssessorJson == null ? (int?)null : p.AssessorJson.YearsOfExperience,
                p.Account.Status, p.IsVerified, p.Account.CreatedAt
            }).ToListAsync(ct);
        // Load only the linked onboarding metadata and specializations for this page in batches.
        var accountIds = rows.Select(p => p.AccountId).ToArray();
        var profileIds = rows.Select(p => p.ProfileId).ToArray();
        var onboarding = accountIds.Length == 0 ? [] : await db.AssessorOnboardings.AsNoTracking()
            .Where(o => o.AccountId.HasValue && accountIds.Contains(o.AccountId.Value))
            .Select(o => new OnboardingLink(o.AccountId!.Value, o.Id, o.ActivatedAt)).ToListAsync(ct);
        var links = onboarding.ToDictionary(o => o.AccountId);
        var specializations = await Specializations(profileIds, ct);
        var items = rows.Select(p =>
        {
            links.TryGetValue(p.AccountId, out var link);
            return new AdminAssessorListItem(p.AccountId, p.ProfileId, link?.Id, p.FullName,
                p.Email, p.AvatarUrl, p.JobTitle, p.YearsOfExperience,
                specializations[p.ProfileId].ToArray(), p.Status, p.IsVerified, p.CreatedAt, link?.ActivatedAt);
        }).ToList();
        return new(request.Page, request.PageSize, total,
            (int)((total + (long)request.PageSize - 1) / request.PageSize), items);
    }

    public async Task<AdminAssessorDetail> DetailAsync(Guid actor, Guid profileId, CancellationToken ct)
    {
        await RequireAdmin(actor, ct);
        var p = await Assessors().Where(p => p.Id == profileId).Select(p => new
        {
            p.AccountId, ProfileId = p.Id, p.Account.Role, p.Account.Status, p.Account.Email,
            p.Account.EmailVerified, p.IsVerified, p.FullName, p.Nickname, p.AvatarUrl, p.CoverUrl,
            p.Bio, p.ContactEmail, p.Phone, p.Address, p.AssessorJson, p.Account.CreatedAt, p.UpdatedAt
        }).SingleOrDefaultAsync(ct)
            ?? throw new AuthException("ASSESSOR_NOT_FOUND", "Assessor profile not found. Use profileId, not accountId.", 404);
        var onboarding = await db.AssessorOnboardings.AsNoTracking().Where(o => o.AccountId == p.AccountId)
            .Select(o => new OnboardingLink(o.AccountId!.Value, o.Id, o.ActivatedAt)).SingleOrDefaultAsync(ct);
        var specializations = await Specializations([profileId], ct);
        return new(p.AccountId, p.ProfileId, onboarding?.Id, p.Role, p.Status, p.Email,
            p.EmailVerified, p.IsVerified, p.FullName, p.Nickname, p.AvatarUrl, p.CoverUrl, p.Bio,
            p.ContactEmail, p.Phone, p.Address, AuthMapping.ToAssessorResponse(p.AssessorJson),
            specializations[profileId].ToArray(), p.CreatedAt, p.UpdatedAt, onboarding?.ActivatedAt);
    }

    private sealed record OnboardingLink(Guid AccountId, Guid Id, DateTimeOffset? ActivatedAt);

    private async Task<ILookup<Guid, SpecializationResponse>> Specializations(Guid[] profileIds, CancellationToken ct)
    {
        if (profileIds.Length == 0) return Array.Empty<SpecializationResponse>().ToLookup(_ => Guid.Empty);
        var rows = await db.AssessorSpecializations.AsNoTracking()
            .Where(s => profileIds.Contains(s.AssessorUserId))
            .OrderBy(s => s.Specialization.Name).ThenBy(s => s.SpecializationId)
            .Select(s => new { s.AssessorUserId, Item = new SpecializationResponse(s.SpecializationId,
                s.Specialization.Code, s.Specialization.Name, s.Specialization.IsActive) }).ToListAsync(ct);
        return rows.ToLookup(s => s.AssessorUserId, s => s.Item);
    }

    private async Task RequireAdmin(Guid actor, CancellationToken ct)
    {
        if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == actor &&
            a.Role == AccountRole.Admin && a.Status == AccountStatus.Active, ct))
            throw new AuthException("FORBIDDEN", "Only an active Admin can manage assessors.", 403);
    }
}
