using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application;
using UniNet.Application.Common;
using UniNet.Application.DTOs.Projects;
using UniNet.Application.Services;

namespace UniNet.API.Controllers;

[ApiController, Authorize, Route("api/project-hub")]
public sealed class ProjectHubController(ProjectHubService projects, ICommunityService community) : ControllerBase
{
    private Guid AccountId => Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) && id != Guid.Empty
        ? id : throw new ProjectException("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.", 401);

    [HttpGet("mine"), Authorize(Roles = "Student")]
    public Task<HubPage> Mine([FromQuery] int page = 1, [FromQuery] int pageSize = 12, [FromQuery] string? q = null, CancellationToken ct = default)
        => projects.MineAsync(AccountId, page, pageSize, q, ct);
    [HttpGet("discover"), Authorize(Roles = "Student")]
    public Task<HubPage> Discover([FromQuery] int page = 1, [FromQuery] int pageSize = 12, [FromQuery] string? q = null, CancellationToken ct = default)
        => projects.DiscoverAsync(AccountId, page, pageSize, q, ct);
    [HttpGet("people"), Authorize(Roles = "Student")]
    public Task<HubItems<HubPerson>> People([FromQuery] string? q = null, CancellationToken ct = default)
        => projects.PeopleAsync(AccountId, q, ct);
    [HttpGet("{id:guid}"), Authorize(Roles = "Student,Partner")]
    public Task<HubProject> Get(Guid id, CancellationToken ct) => projects.GetAsync(id, AccountId, ct);
    [HttpGet("{id:guid}/versions"), Authorize(Roles = "Student,Partner,Admin,Assessor")]
    public Task<ProjectVersionHistory> Versions(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => projects.VersionsAsync(id, AccountId, page, pageSize, ct);
    [HttpGet("{id:guid}/versions/{version:int}"), Authorize(Roles = "Student,Partner,Admin,Assessor")]
    public Task<ProjectVersionDetail> VersionDetail(Guid id, int version, CancellationToken ct)
        => projects.VersionDetailAsync(id, version, AccountId, ct);
    [HttpGet("{id:guid}/versions/{version:int}/changes"), Authorize(Roles = "Student,Partner,Admin,Assessor")]
    public Task<ProjectVersionComparison> VersionChanges(Guid id, int version, CancellationToken ct)
        => projects.VersionChangesAsync(id, version, AccountId, ct);
    [HttpGet("{id:guid}/verified-version"), Authorize(Roles = "Partner")]
    public Task<PartnerVerifiedProjectResponse> GetVerifiedVersion(Guid id, CancellationToken ct)
        => projects.GetVerifiedVersionAsync(id, AccountId, ct);
    [HttpPost("{id:guid}/report"), Authorize(Roles = "Student")]
    public async Task<IActionResult> Report(Guid id, UniNet.Application.DTOs.Community.CreateReportRequest request, CancellationToken ct)
    {
        try
        {
            await community.ReportProjectAsync(id, AccountId, request, ct);
            return Ok(new { message = "Report submitted successfully." });
        }
        catch (CommunityException ex) { return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message }); }
    }
    [HttpPost, Authorize(Roles = "Student")]
    public async Task<ActionResult<HubProject>> Create(CreateHubProjectRequest request, CancellationToken ct)
    {
        var project = await projects.CreateAsync(AccountId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = project.Id }, project);
    }
    [HttpPatch("{id:guid}"), Authorize(Roles = "Student")]
    public Task<HubProject> Update(Guid id, UpdateHubProjectRequest request, CancellationToken ct)
        => projects.UpdateAsync(id, AccountId, request, ct);
    [HttpDelete("{id:guid}"), Authorize(Roles = "Student")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    { await projects.DeleteAsync(id, AccountId, ct); return NoContent(); }
    [HttpPost("{id:guid}/resources/{kind}"), Authorize(Roles = "Student")]
    public Task<HubProject> AddResource(Guid id, string kind, HubFile request, CancellationToken ct)
        => projects.AddResourceAsync(id, AccountId, kind, request, ct);
    [HttpPut("{id:guid}/recruitment"), Authorize(Roles = "Student")]
    public Task<HubProject> Recruitment(Guid id, SaveHubRecruitmentRequest request, CancellationToken ct)
        => projects.RecruitmentAsync(id, AccountId, request, ct);
    [HttpGet("{id:guid}/requests"), Authorize(Roles = "Student")]
    public Task<HubItems<HubRequest>> Requests(Guid id, CancellationToken ct) => projects.RequestsAsync(id, AccountId, ct);
    [HttpGet("requests/mine"), Authorize(Roles = "Student")]
    public Task<HubItems<HubRequest>> MineRequests(CancellationToken ct, [FromQuery] Guid? projectId = null) => projects.MyRequestsAsync(AccountId, ct, projectId);
    [HttpPost("{id:guid}/requests"), Authorize(Roles = "Student")]
    public Task<HubRequest> SendRequest(Guid id, CreateHubRequest request, CancellationToken ct)
        => projects.RequestAsync(id, AccountId, request, ct);
    [HttpPost("requests/{requestId:guid}/decision"), Authorize(Roles = "Student")]
    public Task<HubRequest> Decide(Guid requestId, HubDecisionRequest request, CancellationToken ct)
        => projects.DecideAsync(requestId, AccountId, request, ct);
    [HttpPatch("{id:guid}/members/{userId:guid}"), Authorize(Roles = "Student")]
    public Task<HubProject> Member(Guid id, Guid userId, UpdateHubMemberRequest request, CancellationToken ct)
        => projects.MemberAsync(id, userId, AccountId, request, ct);
    [HttpPut("{id:guid}/review"), Authorize(Roles = "Student")]
    public Task<HubProject> Review(Guid id, SaveHubReviewRequest request, CancellationToken ct)
        => projects.ReviewAsync(id, AccountId, request, ct);
    [HttpPost("{id:guid}/complete"), Authorize(Roles = "Student")]
    public Task<HubProject> Complete(Guid id, CancellationToken ct) => projects.CompleteAsync(id, AccountId, ct);
}
