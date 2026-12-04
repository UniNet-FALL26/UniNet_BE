using UniNet.Application.DTOs;

namespace UniNet.Application.Interfaces;

public interface IGitInsightsService
{
    Task<GitInsightsResponse> GetAsync(Guid accountId, Guid projectId, GitInsightsRequest request, CancellationToken ct);
}
