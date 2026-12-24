using UniNet.Domain;

namespace UniNet.Application.Services;

public sealed record AdminAssessorQuery(int Page = 1, int PageSize = 20, string? Keyword = null,
    AccountStatus? Status = null, Guid? SpecializationId = null);

public sealed record AdminAssessorListItem(Guid AccountId, Guid ProfileId, Guid? OnboardingId,
    string FullName, string Email, string? AvatarUrl, string? JobTitle, int? YearsOfExperience,
    IReadOnlyList<SpecializationResponse> Specializations, AccountStatus Status, bool IsVerified,
    DateTimeOffset CreatedAt, DateTimeOffset? ActivatedAt);

public sealed record AdminAssessorsResponse(int Page, int PageSize, int TotalItems, int TotalPages,
    IReadOnlyList<AdminAssessorListItem> Items);

public sealed record AdminAssessorDetail(Guid AccountId, Guid ProfileId, Guid? OnboardingId,
    AccountRole Role, AccountStatus Status, string Email, bool EmailVerified, bool IsVerified,
    string FullName, string Nickname, string? AvatarUrl, string? CoverUrl, string? Bio,
    string? ContactEmail, string? Phone, string? Address, AssessorProfileDetails? AssessorJson,
    IReadOnlyList<SpecializationResponse> Specializations, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, DateTimeOffset? ActivatedAt);
