using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application;
using UniNet.Application.Services;

namespace UniNet.API.Controllers;

[ApiController, Authorize(Roles = "Admin"), Route("api/admin/assessors")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminAssessorsController(AdminAssessorsService assessors) : ControllerBase
{
    private Guid Actor => Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id)
        ? id : throw new AuthException("UNAUTHORIZED", "Invalid authentication session.", 401);

    [HttpGet]
    public Task<AdminAssessorsResponse> List([FromQuery] AdminAssessorQuery query, CancellationToken ct)
        => assessors.ListAsync(Actor, query, ct);

    [HttpGet("{profileId:guid}")]
    public Task<AdminAssessorDetail> Detail(Guid profileId, CancellationToken ct)
        => assessors.DetailAsync(Actor, profileId, ct);
}
