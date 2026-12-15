using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application;
using UniNet.Application.Interfaces;

namespace UniNet.API.Controllers;

[ApiController, Authorize]
public sealed class ReportController(IReportService reports) : ControllerBase
{
    private Guid AccountId => Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id)
        && id != Guid.Empty ? id : throw new ReportException("UNAUTHORIZED", "Invalid login session.", 401);

    [HttpGet("api/reports/rubric"), Authorize(Roles = "Assessor,Student,Partner,Admin")]
    public ActionResult<AssessmentRubric> GetRubric() => UniNet.Application.Services.ProjectAssessmentPolicy.Current;

    [HttpPut("api/reports/assignments/{assignmentId:guid}/draft"), Authorize(Roles = "Assessor")]
    public Task<ReportDraftResponse> SaveDraft(Guid assignmentId, [FromBody] SaveReportDraftRequest request, CancellationToken ct)
        => reports.SaveDraftAsync(AccountId, assignmentId, request, ct);

    [HttpGet("api/reports/assignments/{assignmentId:guid}/draft"), Authorize(Roles = "Assessor,Student,Partner,Admin")]
    public Task<ReportDraftResponse> GetDraft(Guid assignmentId, CancellationToken ct)
        => reports.GetDraftAsync(AccountId, assignmentId, ct);

    [HttpPost("api/reports"), Authorize(Roles = "Assessor")]
    public async Task<ActionResult<ReportResponse>> Submit([FromBody] SubmitReportRequest request, CancellationToken ct)
    {
        var report = await reports.SubmitAsync(AccountId, request, ct);
        return CreatedAtAction(nameof(GetDetail), new { reportId = report.Id }, report);
    }

    [HttpGet("api/report/{assignmentId:guid}"), Authorize(Roles = "Assessor,Student,Partner,Admin")]
    public Task<ReportResponse> GetCurrent(Guid assignmentId, CancellationToken ct)
        => reports.GetCurrentAsync(assignmentId, AccountId, ct);

    [HttpGet("api/reports/{reportId:guid}"), Authorize(Roles = "Assessor,Student,Partner,Admin")]
    public Task<ReportResponse> GetDetail(Guid reportId, CancellationToken ct)
        => reports.GetDetailAsync(reportId, AccountId, ct);

}
