namespace UniNet.Application.DTOs;

public sealed class GitInsightsRequest
{
    public Guid[]? RepositoryIds { get; set; }
    public DateTimeOffset? StartDate { get; set; }
    public DateTimeOffset? EndDate { get; set; }
    public bool FullHistory { get; set; }
    public string Granularity { get; set; } = "day";
    public Guid? MemberId { get; set; }
    public string[]? Metrics { get; set; }
}

public sealed record GitInsightsBucket(DateTimeOffset Start, int Count);
public sealed record GitInsightsContributor(string Key, Guid? MemberId, string Attribution, int Count);
public sealed record GitInsightsRecentCommit(Guid AssociationId, string RepositoryFullName, string Sha,
    string? Message, DateTimeOffset CommittedAt);
public sealed record GitInsightsRecentCommitsPage(IReadOnlyList<GitInsightsRecentCommit> Items, string? NextCursor, bool HasMore);
public sealed record GitInsightsRepository(Guid AssociationId, Guid RepositoryId, string FullName,
    DateTimeOffset? LastSuccessfulSyncAt, bool Stale);
public sealed record GitInsightsMember(Guid Id);
public sealed record GitInsightsMetric(string Status, int? Total, IReadOnlyList<GitInsightsBucket> Buckets,
    IReadOnlyList<GitInsightsContributor> Contributors, IReadOnlyDictionary<string, int> Categories);
public sealed record GitInsightsCoverage(int Observations, int ExcludedEvidence, int RestrictedRepositories,
    int IncompleteScopes, IReadOnlyList<string> Limitations);
public sealed record GitInsightsResponse(Guid ProjectId, DateTimeOffset AsOf, DateTimeOffset StartDate,
    DateTimeOffset EndDate, string Granularity, string Timezone, string Definition,
    IReadOnlyList<GitInsightsRepository> Repositories, IReadOnlyList<GitInsightsMember> Members,
    GitInsightsCoverage Coverage, IReadOnlyDictionary<string, GitInsightsMetric> Metrics);
