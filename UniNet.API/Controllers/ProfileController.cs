using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application;
using UniNet.Application.Services;

namespace UniNet.API.Controllers;

[ApiController, Authorize, Route("api/profile")]
public sealed class ProfileController(ProfileService profiles, AuthService auth, PortfolioService portfolio) : ControllerBase
{
    private Guid AccountId => Guid.Parse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? throw new AuthException("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.", 401));
    [HttpGet("me")]
    public Task<AccountResponse> Me(CancellationToken ct) => auth.Me(AccountId, ct);
    [HttpGet("public/{profileId:guid}")]
    public Task<PublicRoleProfileResponse> Public(Guid profileId, CancellationToken ct) => profiles.Public(profileId, ct);
    [HttpGet("assessor/{profileId:guid}")]
    public Task<AssessorPublicProfileResponse> GetAssessor(Guid profileId, CancellationToken ct) => profiles.GetAssessorProfileAsync(profileId, AccountId, ct);
    [HttpGet("portfolio/me")]
    public Task<PortfolioResponse> PortfolioMe(CancellationToken ct) => portfolio.Me(AccountId, ct);
    [Authorize(Roles = "Student"), HttpGet("portfolio/me/eligible-projects")]
    public Task<PortfolioProject[]> EligibleProjects(CancellationToken ct) => portfolio.EligibleProjectList(AccountId, ct);
    [AllowAnonymous, HttpGet("portfolio/{profileId:guid}")]
    public Task<PortfolioResponse> Portfolio(Guid profileId, CancellationToken ct) => portfolio.Read(profileId, Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var viewer) ? viewer : null, ct);
    [HttpPut("portfolio/me"), RequestSizeLimit(524288)]
    public Task<PortfolioResponse> SavePortfolio(PortfolioContent request, CancellationToken ct) => portfolio.Save(AccountId, request, ct);
    [HttpPut("portfolio/editor/me"), RequestSizeLimit(524288)]
    public Task<PortfolioResponse> SaveEditor(PortfolioEditorRequest request, CancellationToken ct) => portfolio.SaveEditor(AccountId, request, ct);
    [Authorize(Roles = "Student"), HttpPut("portfolio/display/me")]
    public Task<PortfolioResponse> Display(PortfolioDisplayRequest request, CancellationToken ct) => portfolio.SaveDisplay(AccountId, request.ShowPortfolio ?? throw new AuthException("INVALID_PROFILE_DISPLAY", "Vui lòng chọn trạng thái hiển thị hồ sơ."), ct);
    [HttpGet("skills")]
    public Task<PortfolioSkillCatalog[]> Skills(CancellationToken ct) => portfolio.Catalog(ct);
    [HttpPut("appearance/me"), RequestSizeLimit(16384)]
    public Task<PortfolioResponse> Appearance(ProfileAppearance request, CancellationToken ct) => portfolio.SaveAppearance(AccountId, request, ct);
    [Authorize(Roles = "Student"), HttpPut("student")]
    public Task<AccountResponse> Student(StudentProfileRequest request, CancellationToken ct) => profiles.Student(AccountId, request, ct);
    [Authorize(Roles = "Partner"), HttpPut("partner")]
    public Task<AccountResponse> Partner(PartnerProfileRequest request, CancellationToken ct) => profiles.Partner(AccountId, request, ct);
    [Authorize(Roles = "Admin,Accountant,Verifier,Moderator"), HttpPut("staff"), RequestSizeLimit(32768)]
    public Task<AccountResponse> Staff(StaffProfileRequest request, CancellationToken ct) => profiles.Staff(AccountId, request, ct);
    [HttpPut("assessor"), RequestSizeLimit(32768)]
    public Task<AccountResponse> Assessor(AssessorProfileRequest request, CancellationToken ct) => profiles.Assessor(AccountId, request, ct);
    [HttpDelete("assessor")]
    public Task<AccountResponse> ClearAssessor(CancellationToken ct) => profiles.ClearAssessor(AccountId, ct);
}
