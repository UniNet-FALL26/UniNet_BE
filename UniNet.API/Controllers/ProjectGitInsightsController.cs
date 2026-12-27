using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application.Common;
using UniNet.Application.DTOs;
using UniNet.Application.Interfaces;

namespace UniNet.API.Controllers;

[ApiController, Authorize(Roles = "Student"), Route("api/projects/{projectId:guid}/git/insights")]
public sealed class ProjectGitInsightsController(IGitInsightsService insights) : ControllerBase
{
    [HttpGet]
    public Task<GitInsightsResponse> Get(Guid projectId, [FromQuery] GitInsightsRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var account))
            throw new GitHubIntegrationException("UNAUTHORIZED", "Invalid login session.", 401);
        return insights.GetAsync(account, projectId, request, ct);
    }

    [HttpGet("recent-commits")]
    public Task<GitInsightsRecentCommitsPage> RecentCommits(Guid projectId, [FromQuery] string? cursor, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var account))
            throw new GitHubIntegrationException("UNAUTHORIZED", "Invalid login session.", 401);
        return insights.GetRecentCommitsAsync(account, projectId, cursor, ct);
    }
}
