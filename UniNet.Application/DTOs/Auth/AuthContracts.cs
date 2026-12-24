using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;
using UniNet.Domain;

namespace UniNet.Application;

public record RegisterStudentRequest(string FullName, string Email, string Password, string ConfirmPassword, string? UniversityName, string? Major, string? Nickname = null);
public record RegisterPartnerRequest(string OrganizationName, string Email, string Password, string ConfirmPassword, PartnerType? PartnerType, [property: JsonIgnore] string? FullName = null, [property: JsonIgnore] string? Nickname = null);
public record RegisterAdminRequest(string FullName, string Email, string Password, string ConfirmPassword, string? Nickname = null);
public record CreateStaffAccountRequest(string FullName, string Email, string Password, string ConfirmPassword, AccountRole Role, string? Nickname = null);
public record LoginRequest(string Email, string Password, bool RememberMe = false, string? DeviceId = null, string? DeviceName = null);
public record GoogleLoginRequest(string IdToken, AccountRole Role = AccountRole.Student, PartnerType? PartnerType = null, string? DeviceId = null, string? DeviceName = null);
public record RefreshRequest(string RefreshToken);
public record ForgotPasswordRequest([Required, StringLength(255)] string Email);
public record ResetPasswordRequest([Required, StringLength(4096)] string Token,
    [Required, StringLength(1024)] string NewPassword, [Required, StringLength(1024)] string ConfirmPassword);
public record ChangePasswordRequest([Required, StringLength(1024)] string CurrentPassword,
    [Required, StringLength(1024)] string NewPassword, [Required, StringLength(1024)] string ConfirmPassword);
public record StudentProfileRequest(string FullName, string? AvatarUrl, string? CoverUrl, string? Bio, string? UniversityName, string? Major, string? StudentCode, string? Nickname = null);
public record StaffProfileRequest(string FullName, string? Nickname, string? AvatarUrl, string? Bio,
    string? ContactEmail, string? Phone, string? Address);
public sealed record PartnerIntroductionDetails(string? ImageUrl, string? FoundedOn, string? EmployeeRange, string[]? Branches, string[]? GalleryUrls);
public record PartnerProfileRequest(string OrganizationName, PartnerType? PartnerType, string? AvatarUrl, string? CoverUrl, string? Bio, string? Industry, string? Website, string? ContactEmail, string? Phone, string? Address, IReadOnlyList<string>? Websites = null, PartnerIntroductionDetails? Introduction = null);
public sealed record AssessorProfileDetails(string? JobTitle, string? CompanyName, int YearsOfExperience, string[]? Expertise,
    string? Education, string? University, string? LinkedInUrl, string? GitHubUrl, string? PortfolioUrl);
public sealed record AssessorProfileRequest(string FullName, string? Nickname, string? AvatarUrl, string? CoverUrl, string? Bio,
    string? ContactEmail, string? Phone, string? Address, AssessorProfileDetails? AssessorJson);
public sealed record AssessorPublicProfileResponse(Guid Id, Guid AccountId, AccountRole Role, string FullName,
    string Nickname, string? AvatarUrl, string? CoverUrl, string? Bio, string? ContactEmail, string? Phone,
    string? Address, bool IsVerified, AssessorProfileDetails? AssessorJson,
    IReadOnlyList<SpecializationResponse> Specializations, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public record ProfileResponse(Guid Id, string FullName, string Nickname, string? OrganizationName, string? AvatarUrl, string? CoverUrl, string? Bio, string? UniversityName, string? Major, string? StudentCode, PartnerType? PartnerType, string? Industry, string? Website, string? ContactEmail, string? Phone, string? Address, bool IsVerified)
{
    public string DisplayName => Nickname;
    public IReadOnlyList<string> Websites { get; init; } = Array.Empty<string>();
    public AssessorProfileDetails? AssessorJson { get; init; }
    public PartnerIntroductionDetails? Introduction { get; init; }
}
public sealed record PublicRoleProfileResponse(Guid Id, AccountRole Role, string FullName, string Nickname, string? OrganizationName,
    string? AvatarUrl, string? CoverUrl, string? Bio, string? UniversityName, string? Major, PartnerType? PartnerType,
    string? Industry, bool IsVerified, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<string> Websites { get; init; } = Array.Empty<string>();
    public string? ContactEmail { get; init; }
    public string? Phone { get; init; }
    public string? Address { get; init; }
    public PartnerIntroductionDetails? Introduction { get; init; }
}
public record AccountResponse(Guid Id, string Email, AccountRole Role, AccountStatus Status, bool EmailVerified, ProfileResponse? Profile, bool ProfileComplete)
{
    public DateTimeOffset CreatedAt { get; init; }
}
public record AuthResponse(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, AccountResponse Account, bool RequiresProfileCompletion);
