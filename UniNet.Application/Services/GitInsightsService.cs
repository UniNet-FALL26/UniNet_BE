using System.Data;
using System.Text.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using UniNet.Application.Common;
using UniNet.Application.DTOs;
using UniNet.Application.Interfaces;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

// Limits are deployment-independent code defaults, not a new ENV or persistence contract.
public sealed record GitInsightsLimits(int Repositories = 100, int Observations = 10000,
    int History = 10000, int FactsCharacters = 4_000_000, int FactCharacters = 65536, int TimeoutMilliseconds = 10000);

public sealed class GitInsightsService(UniNetDbContext db, TimeProvider clock, GitInsightsLimits limits) : IGitInsightsService
{
    private static readonly string[] Supported = ["commits", "contributors", "heatmap", "pulse"];
    private static readonly string[] Categories = ["commits", "pull-request-commits", "pull-requests", "pull-request-reviews", "issues", "issue-comments", "releases"];
    private const int RecentCommitLimit = 10;
    private const int RecentCommitMessageLimit = 2000;

    public async Task<GitInsightsResponse> GetAsync(Guid accountId, Guid projectId, GitInsightsRequest request, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(limits.TimeoutMilliseconds);
        try { return await ReadAsync(accountId, projectId, request, deadline.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw Error("INSIGHTS_TIMEOUT", "Analytics exceeded its read budget; select fewer repositories.", 504); }
    }

    private async Task<GitInsightsResponse> ReadAsync(Guid accountId, Guid projectId, GitInsightsRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var asOf = clock.GetUtcNow();
        var end = (request.EndDate ?? asOf).ToUniversalTime();
        var start = request.FullHistory ? DateTimeOffset.MinValue : (request.StartDate ?? end.AddDays(-30)).ToUniversalTime();
        var metrics = request.Metrics ?? Supported;
        Need(start < end && (request.FullHistory || end - start <= TimeSpan.FromDays(366)) && end <= asOf &&
            request.Granularity is "day" or "week" or "month" && metrics.Length is > 0 and <= 4 &&
            metrics.All(Supported.Contains) && metrics.Distinct().Count() == metrics.Length &&
            (request.RepositoryIds is null || request.RepositoryIds.Length is > 0 && request.RepositoryIds.Length <= limits.Repositories &&
                request.RepositoryIds.All(x => x != Guid.Empty) && request.RepositoryIds.Distinct().Count() == request.RepositoryIds.Length),
            "INVALID_INSIGHTS_FILTER", "Invalid date range, granularity, metrics or repository filters.", 400);
        if (!db.Database.IsNpgsql()) throw Error("INSIGHTS_DATABASE_UNSUPPORTED", "Analytics requires PostgreSQL read semantics.", 503);
        if (db.Database.CurrentTransaction is not null) throw Error("INSIGHTS_TRANSACTION_UNSUPPORTED", "Analytics requires its own read-only transaction.", 409);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // Transaction control only; never issues DML/DDL, SaveChanges, provider calls or sync jobs.
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        await ProjectGitAuthorization.RequireProjectViewerAsync(db, projectId, accountId, ct);
        var links = await db.ProjectGitRepositories.AsNoTracking().Where(x => x.ProjectId == projectId &&
            (request.RepositoryIds == null || request.RepositoryIds.Contains(x.Id)))
            .OrderBy(x => x.Id).Take(limits.Repositories + 1).ToListAsync(ct);
        Need(links.Count <= limits.Repositories, "INSIGHTS_CAP_EXCEEDED", "Select explicit repository associations; project exceeds repository limit.", 422);
        Need(request.RepositoryIds is null || links.Count == request.RepositoryIds.Length,
            "INVALID_INSIGHTS_REPOSITORY", "A repository filter is not available in this project.", 400);
        var roster = await ProjectMembership.EffectiveMemberIds(db, projectId).Distinct().Take(limits.History + 1).ToListAsync(ct);
        // EffectiveMemberIds already unions the creator; no second project read needed.
        Need(roster.Count <= limits.History, "INSIGHTS_CAP_EXCEEDED", "Project roster exceeds read limit.", 422);
        Need(request.MemberId is null || roster.Contains(request.MemberId.Value), "INVALID_INSIGHTS_MEMBER", "Member filter is not in this project roster.", 400);
        var history = await db.ProjectGitMemberIdentityHistory.AsNoTracking().Where(x => x.ProjectId == projectId && x.OccurredAt <= asOf)
            .OrderBy(x => x.Id).Take(limits.History + 1).ToListAsync(ct);
        Need(history.Count <= limits.History, "INSIGHTS_CAP_EXCEEDED", "Identity history exceeds read limit.", 422);

        // Same authorization predicates as the per-link checks, evaluated in bounded
        // batches inside the same repeatable-read, read-only transaction.
        var candidates = links.Where(x => x.UnlinkedAt is null && x.AccessStatus == ProjectGitRepositoryAccessStatus.Active).ToArray();
        var oauthIds = candidates.Where(x => x.CredentialSource == GitRepositoryCredentialSource.OAuth)
            .Select(x => x.OAuthConnectionId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var validOAuth = oauthIds.Length == 0 ? [] : await db.GitHubOAuthConnections.AsNoTracking()
            .Where(x => oauthIds.Contains(x.Id) && x.Status == GitHubOAuthConnectionStatus.Active && x.RevokedAt == null)
            .Select(x => x.Id).ToListAsync(ct);
        var appIds = candidates.Where(x => x.CredentialSource == GitRepositoryCredentialSource.GitHubApp).Select(x => x.Id).ToArray();
        var validApp = appIds.Length == 0 ? [] : await (
            from link in db.ProjectGitRepositories.AsNoTracking()
            join grant in db.Set<GitHubAppRepositoryGrant>().AsNoTracking() on link.GitHubAppRepositoryGrantId equals grant.Id
            join installation in db.Set<GitHubAppInstallation>().AsNoTracking() on grant.InstallationId equals installation.Id
            join repo in db.GitHubRepositories.AsNoTracking() on link.GitHubRepositoryId equals repo.Id
            where link.ProjectId == projectId && appIds.Contains(link.Id) && grant.ProviderRepositoryId == repo.ProviderRepositoryId &&
                grant.RevokedAt == null && installation.Status == GitHubAppInstallationStatus.Active && !installation.VerificationUnknown
            select link.Id).ToListAsync(ct);
        var authorized = candidates.Where(x =>
            x.CredentialSource == GitRepositoryCredentialSource.OAuth && x.OAuthConnectionId.HasValue && validOAuth.Contains(x.OAuthConnectionId.Value) ||
            x.CredentialSource == GitRepositoryCredentialSource.GitHubApp && validApp.Contains(x.Id)).ToList();
        var ids = authorized.Select(x => x.Id).ToArray();
        var repositoryIds = authorized.Select(x => x.GitHubRepositoryId).Distinct().ToArray();
        var names = await db.GitHubRepositories.AsNoTracking().Where(x => repositoryIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var lastSync = await (from job in db.GitSyncJobs.AsNoTracking()
            join link in db.ProjectGitRepositories.AsNoTracking() on job.ProjectGitRepositoryId equals link.Id
            where link.ProjectId == projectId && ids.Contains(link.Id) && job.GitHubRepositoryId == link.GitHubRepositoryId &&
                job.Status == GitSyncJobStatus.Completed && job.CompletedAt <= asOf
            group job by job.ProjectGitRepositoryId into jobs
            select new { Id = jobs.Key, Last = jobs.Max(x => x.CompletedAt) }).ToDictionaryAsync(x => x.Id, x => x.Last, ct);
        var repositories = authorized.Select(link =>
        {
            var last = lastSync.GetValueOrDefault(link.Id);
            return new GitInsightsRepository(link.Id, link.GitHubRepositoryId, names[link.GitHubRepositoryId], last,
                last is null || asOf - last > TimeSpan.FromHours(Math.Max(1, link.SyncIntervalHours) * 2));
        }).ToList();
        var query = from observation in db.ProjectEvidenceObservations.AsNoTracking()
            join link in db.ProjectGitRepositories.AsNoTracking() on observation.ProjectGitRepositoryId equals link.Id
            join version in db.GitEvidenceVersions.AsNoTracking() on observation.GitEvidenceVersionId equals version.Id
            join source in db.GitHubProviderObjects.AsNoTracking() on version.GitHubProviderObjectId equals source.Id
            join job in db.GitSyncJobs.AsNoTracking() on observation.GitSyncJobId equals job.Id
            where ids.Contains(link.Id) && link.ProjectId == projectId && observation.ObservedAt <= asOf && observation.ObservedAt >= link.LinkedAt &&
                observation.GitHubRepositoryId == link.GitHubRepositoryId && version.GitHubRepositoryId == link.GitHubRepositoryId &&
                source.GitHubRepositoryId == link.GitHubRepositoryId && observation.Category == source.Category && Categories.Contains(source.Category) &&
                job.ProjectGitRepositoryId == link.Id && job.GitHubRepositoryId == link.GitHubRepositoryId &&
                db.ProjectGitActivityGrants.Any(g => g.ProjectGitRepositoryId == link.Id && g.GitHubProviderObjectId == source.Id && g.ObservedAt <= asOf) &&
                (source.Category == "pull-request-commits" || db.ProjectGitActivityVisibilities.Any(v => v.ProjectGitRepositoryId == link.Id && v.ObservedAt <= asOf &&
                    db.GitActivities.Any(a => a.Id == v.GitActivityId && a.GitHubProviderObjectId == source.Id)))
            select new { AssociationId = observation.ProjectGitRepositoryId, Scope = observation.ScopeKey, observation.ObservedAt,
                Retrieval = observation.RetrievalCompleteness, Version = version, Source = new GitHubProviderObject { Id = source.Id, GitHubRepositoryId = source.GitHubRepositoryId,
                    Category = source.Category, ExternalObjectId = source.ExternalObjectId } };
        // Bound transferred JSON BEFORE deserializing. All history is selected before date
        // filtering so mutable objects cannot fall back to stale versions inside the range.
        var versionIds = await query.Select(x => x.Version.Id).Take(limits.Observations + 1).ToListAsync(ct);
        Need(versionIds.Count <= limits.Observations, "INSIGHTS_CAP_EXCEEDED", "Observation history exceeds read limit; select fewer repositories.", 422);
        var distinctVersions = versionIds.Distinct().ToArray();
        // jsonb string Length is not a SQL text-length operation in Npgsql's JSON
        // translator. Measure UTF-8 JSON bytes explicitly, without loading payloads.
        var sizes = await db.Database.SqlQuery<int>($"SELECT octet_length(\"FrozenFactsJson\"::text) AS \"Value\" FROM \"GitEvidenceVersions\" WHERE \"Id\" = ANY({distinctVersions})").ToListAsync(ct);
        Need(sizes.All(x => x <= limits.FactCharacters) && sizes.Sum(x => (long)x) <= limits.FactsCharacters,
            "INSIGHTS_CAP_EXCEEDED", "Evidence exceeds read limit; select fewer repositories. No partial totals returned.", 422);
        // Transfer each JSON version once even when many branches/jobs observed it.
        // Otherwise repeated observations could multiply the measured JSON byte budget.
        var versions = await db.GitEvidenceVersions.AsNoTracking().Where(x => distinctVersions.Contains(x.Id)).ToListAsync(ct);
        var versionsById = versions.ToDictionary(x => x.Id);
        var metadata = await query.Select(x => new { x.AssociationId, x.Scope, x.ObservedAt, x.Retrieval,
            VersionId = x.Version.Id, x.Source }).OrderBy(x => x.VersionId).Take(limits.Observations + 1).ToListAsync(ct);
        var rows = metadata.Select(x => new { x.AssociationId, x.Scope, x.ObservedAt, x.Retrieval,
            Version = versionsById[x.VersionId], x.Source }).ToList();
        var scopeRows = await (from checkpoint in db.GitSyncCheckpoints.AsNoTracking()
            join job in db.GitSyncJobs.AsNoTracking() on checkpoint.SyncJobId equals job.Id
            where ids.Contains(job.ProjectGitRepositoryId) && job.CreatedAt <= asOf && Categories.Contains(checkpoint.Category)
            select new { job.ProjectGitRepositoryId, checkpoint.Category, checkpoint.ScopeKey, job.CreatedAt, job.Status,
                ScopeStatus = checkpoint.Status }).Take(limits.Observations + 1).ToListAsync(ct);
        Need(scopeRows.Count <= limits.Observations, "INSIGHTS_CAP_EXCEEDED", "Coverage history exceeds read limit.", 422);
        var incompleteScopes = scopeRows.GroupBy(x => (x.ProjectGitRepositoryId, x.Category, x.ScopeKey))
            .Count(g => g.Any(x => x.CreatedAt == g.Max(y => y.CreatedAt) &&
                (x.Status != GitSyncJobStatus.Completed || x.ScopeStatus != GitSyncCheckpointStatus.Completed)));
        var selected = rows.GroupBy(x => (x.AssociationId, x.Source.Category, x.Scope, x.Source.ExternalObjectId))
            .SelectMany(g => g.Where(x => x.ObservedAt == g.Max(y => y.ObservedAt))).ToArray();
        var events = new Dictionary<(Guid Repo, string Category, string Object, string Event), Event>();
        var excluded = 0;
        foreach (var group in selected.GroupBy(x => (x.Source.GitHubRepositoryId, x.Source.Category, x.Source.ExternalObjectId)))
        {
            ct.ThrowIfCancellationRequested();
            var latestAt = group.Max(x => x.ObservedAt);
            var latest = group.Where(x => x.ObservedAt == latestAt).ToArray();
            if (latest.Select(x => x.Version.ContentHash).Distinct().Count() != 1 || latest.Any(x => x.Retrieval != "Complete")) { excluded++; continue; }
            var row = latest[0];
            if (GitSnapshotEvidenceValidator.Validate(row.Version, row.Source) != GitSnapshotEvidenceValidation.Valid) { excluded++; continue; }
            var facts = JsonSerializer.Deserialize<GitFrozenFacts>(row.Version.FrozenFactsJson)!;
            if (row.Retrieval != "Complete" || row.Version.EvidenceStatus != "Complete" || facts.Completeness != "Complete") { excluded++; continue; }
            if (facts.Category == "pull-request-commits") continue; // Relationship only; never count as another commit.
            if (facts.Category == "commits" && (facts.ExternalObjectId.Length is not (40 or 64) || !facts.ExternalObjectId.All(Uri.IsHexDigit))) { excluded++; continue; }
            var actorRole = facts.Category == "commits" ? "author" : "actor";
            var actors = facts.Actors.Where(x => x.Role == actorRole).Select(x => x.ProviderAccountId).Distinct().ToArray();
            long? actor = actors.Length == 1 && long.TryParse(actors[0], out var value) && value > 0 ? value : null;
            var definitions = Define(facts).ToArray();
            if (definitions.Length == 0) { excluded++; continue; }
            foreach (var (kind, at) in definitions)
            {
                if (at is null || at > asOf) { excluded++; continue; }
                if (at < start || at >= end) continue;
                var owner = GitHistoricalAttributionService.Resolve(projectId, actor, at, asOf, roster, history);
                if (request.MemberId is not null && owner.UserId != request.MemberId) continue;
                var category = facts.Category;
                var objectId = category == "commits" ? facts.ExternalObjectId.ToLowerInvariant() : facts.ExternalObjectId;
                events[(row.Source.GitHubRepositoryId, category, objectId, kind)] = new(kind, at.Value.ToUniversalTime(), actor, owner.UserId, owner.Reason);
            }
        }
        if (request.FullHistory)
            start = events.Count == 0 ? end.AddDays(-30) : events.Values.Min(x => x.At);
        var limitations = new List<string> { "ObservedDataNotCompleteRepositoryHistory", "ActivityCountsNotOfficialContributionScore",
            "CommitTimestampIsCommitterUtc;ContributorIsAuthor;ExternalAndUnresolvedNotInferred", "HistoricalAttributionUsesExistingAsOfHistoryPolicy" };
        if (links.Count != authorized.Count) limitations.Add("RestrictedRepositoriesOmitted");
        if (excluded > 0) limitations.Add("InvalidIncompleteOrUnsupportedEvidenceOmitted");
        if (incompleteScopes > 0) limitations.Add("IncompleteSyncScopes");
        if (repositories.Any(x => x.Stale)) limitations.Add("StaleOrMissingSync");
        if (rows.Count == 0) limitations.Add("NoVerifiedEvidence;EmptyIsNotProofOfZeroActivity");
        var result = new Dictionary<string, GitInsightsMetric>();
        foreach (var metric in metrics)
        {
            var source = events.Values.Where(x => metric is "pulse" or "heatmap" || x.Kind == "commit").ToArray();
            var buckets = new List<GitInsightsBucket>();
            var granularity = metric == "heatmap" ? "day" : request.Granularity;
            var bucketLimit = request.FullHistory ? limits.Observations + 1 : 367;
            var bucketCounts = source.GroupBy(x => Bucket(x.At, granularity)).ToDictionary(g => g.Key, g => g.Count());
            for (var at = Bucket(start, granularity); at < end; at = Next(at, granularity))
            {
                ct.ThrowIfCancellationRequested();
                buckets.Add(new(at, bucketCounts.GetValueOrDefault(at)));
            }
            Need(buckets.Count <= bucketLimit, "INSIGHTS_CAP_EXCEEDED", "Bucket limit exceeded.", 422);
            var contributors = source.GroupBy(x => x.Actor?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unattributed")
                .Select(g => new GitInsightsContributor(g.Key, g.Select(x => x.Member).Distinct().Count() == 1 ? g.First().Member : null,
                    g.Select(x => x.Attribution).Distinct().Count() == 1 ? g.First().Attribution : "MixedAttribution", g.Count()))
                .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
            var top = contributors.Take(50).ToList();
            if (contributors.Length > 50) top.Add(new("others", null, "Grouped", contributors.Skip(50).Sum(x => x.Count)));
            result[metric] = new(source.Length == 0 ? "UNAVAILABLE" : "PARTIAL", source.Length == 0 ? null : source.Length,
                metric == "contributors" || source.Length == 0 ? [] : buckets, metric == "contributors" ? top : [],
                metric == "pulse" ? source.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Count()) : new Dictionary<string, int>());
        }
        await tx.CommitAsync(ct);
        return new(projectId, asOf, start, end, request.Granularity, "UTC",
            "Unique observed repository/object/event counts; heatmap includes Pulse events; contributors count authored commits only.",
            repositories, roster.Order().Select(x => new GitInsightsMember(x)).ToArray(),
            new(rows.Count, excluded, links.Count - authorized.Count, incompleteScopes, limitations), result);
    }

    public async Task<GitInsightsRecentCommitsPage> GetRecentCommitsAsync(Guid accountId, Guid projectId, string? cursor, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(limits.TimeoutMilliseconds);
        try { return await ReadRecentCommitsAsync(accountId, projectId, cursor, deadline.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw Error("INSIGHTS_TIMEOUT", "Recent commits exceeded the read budget.", 504); }
    }

    private async Task<GitInsightsRecentCommitsPage> ReadRecentCommitsAsync(Guid accountId, Guid projectId, string? cursor, CancellationToken ct)
    {
        var asOf = clock.GetUtcNow();
        (DateTimeOffset CommittedAt, Guid RepositoryId, string Sha)? before = ParseRecentCursor(cursor);
        if (!db.Database.IsNpgsql()) throw Error("INSIGHTS_DATABASE_UNSUPPORTED", "Recent commits require PostgreSQL read semantics.", 503);
        if (db.Database.CurrentTransaction is not null) throw Error("INSIGHTS_TRANSACTION_UNSUPPORTED", "Recent commits require their own read-only transaction.", 409);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        await ProjectGitAuthorization.RequireProjectViewerAsync(db, projectId, accountId, ct);

        // Intentionally independent of the chart's date/repository/member filters. Authorization,
        // project association, visibility and evidence validity remain mandatory.
        var links = await db.ProjectGitRepositories.AsNoTracking().Where(x => x.ProjectId == projectId)
            .OrderBy(x => x.Id).Take(limits.Repositories + 1).ToListAsync(ct);
        Need(links.Count <= limits.Repositories, "INSIGHTS_CAP_EXCEEDED", "Project exceeds the repository read limit.", 422);
        var active = links.Where(x => x.UnlinkedAt is null && x.AccessStatus == ProjectGitRepositoryAccessStatus.Active).ToArray();
        var oauthIds = active.Where(x => x.CredentialSource == GitRepositoryCredentialSource.OAuth)
            .Select(x => x.OAuthConnectionId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var validOAuth = oauthIds.Length == 0 ? [] : await db.GitHubOAuthConnections.AsNoTracking()
            .Where(x => oauthIds.Contains(x.Id) && x.Status == GitHubOAuthConnectionStatus.Active && x.RevokedAt == null)
            .Select(x => x.Id).ToListAsync(ct);
        var appIds = active.Where(x => x.CredentialSource == GitRepositoryCredentialSource.GitHubApp).Select(x => x.Id).ToArray();
        var validApp = appIds.Length == 0 ? [] : await (
            from link in db.ProjectGitRepositories.AsNoTracking()
            join grant in db.Set<GitHubAppRepositoryGrant>().AsNoTracking() on link.GitHubAppRepositoryGrantId equals grant.Id
            join installation in db.Set<GitHubAppInstallation>().AsNoTracking() on grant.InstallationId equals installation.Id
            join repo in db.GitHubRepositories.AsNoTracking() on link.GitHubRepositoryId equals repo.Id
            where link.ProjectId == projectId && appIds.Contains(link.Id) && grant.ProviderRepositoryId == repo.ProviderRepositoryId &&
                grant.RevokedAt == null && installation.Status == GitHubAppInstallationStatus.Active && !installation.VerificationUnknown
            select link.Id).ToListAsync(ct);
        var authorized = active.Where(x =>
            x.CredentialSource == GitRepositoryCredentialSource.OAuth && x.OAuthConnectionId.HasValue && validOAuth.Contains(x.OAuthConnectionId.Value) ||
            x.CredentialSource == GitRepositoryCredentialSource.GitHubApp && validApp.Contains(x.Id)).ToArray();
        var linkIds = authorized.Select(x => x.Id).ToArray();
        var repositoryIds = authorized.Select(x => x.GitHubRepositoryId).Distinct().ToArray();
        var names = await db.GitHubRepositories.AsNoTracking().Where(x => repositoryIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var query = from observation in db.ProjectEvidenceObservations.AsNoTracking()
            join link in db.ProjectGitRepositories.AsNoTracking() on observation.ProjectGitRepositoryId equals link.Id
            join version in db.GitEvidenceVersions.AsNoTracking() on observation.GitEvidenceVersionId equals version.Id
            join source in db.GitHubProviderObjects.AsNoTracking() on version.GitHubProviderObjectId equals source.Id
            join job in db.GitSyncJobs.AsNoTracking() on observation.GitSyncJobId equals job.Id
            where linkIds.Contains(link.Id) && link.ProjectId == projectId && observation.ObservedAt <= asOf && observation.ObservedAt >= link.LinkedAt &&
                observation.GitHubRepositoryId == link.GitHubRepositoryId && version.GitHubRepositoryId == link.GitHubRepositoryId &&
                source.GitHubRepositoryId == link.GitHubRepositoryId && observation.Category == "commits" && source.Category == "commits" &&
                job.ProjectGitRepositoryId == link.Id && job.GitHubRepositoryId == link.GitHubRepositoryId &&
                db.ProjectGitActivityGrants.Any(g => g.ProjectGitRepositoryId == link.Id && g.GitHubProviderObjectId == source.Id && g.ObservedAt <= asOf) &&
                db.ProjectGitActivityVisibilities.Any(v => v.ProjectGitRepositoryId == link.Id && v.ObservedAt <= asOf &&
                    db.GitActivities.Any(a => a.Id == v.GitActivityId && a.GitHubProviderObjectId == source.Id))
            select new { AssociationId = observation.ProjectGitRepositoryId, observation.ObservedAt, observation.RetrievalCompleteness,
                Version = version, Source = new GitHubProviderObject { Id = source.Id, GitHubRepositoryId = source.GitHubRepositoryId,
                    Category = source.Category, ExternalObjectId = source.ExternalObjectId } };
        var versionIds = await query.Select(x => x.Version.Id).Take(limits.Observations + 1).ToListAsync(ct);
        Need(versionIds.Count <= limits.Observations, "INSIGHTS_CAP_EXCEEDED", "Commit evidence exceeds the bounded read limit.", 422);
        var distinctVersionIds = versionIds.Distinct().ToArray();
        var sizes = await db.Database.SqlQuery<int>($"SELECT octet_length(\"FrozenFactsJson\"::text) AS \"Value\" FROM \"GitEvidenceVersions\" WHERE \"Id\" = ANY({distinctVersionIds})").ToListAsync(ct);
        Need(sizes.All(x => x <= limits.FactCharacters) && sizes.Sum(x => (long)x) <= limits.FactsCharacters,
            "INSIGHTS_CAP_EXCEEDED", "Commit evidence exceeds the bounded read limit.", 422);
        var versions = await db.GitEvidenceVersions.AsNoTracking().Where(x => distinctVersionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var metadata = await query.Select(x => new { x.AssociationId, x.ObservedAt, x.RetrievalCompleteness,
            VersionId = x.Version.Id, x.Source }).Take(limits.Observations + 1).ToListAsync(ct);
        var rows = metadata.Select(x => new { x.AssociationId, x.ObservedAt, x.RetrievalCompleteness, Version = versions[x.VersionId], x.Source }).ToArray();
        var selected = rows.GroupBy(x => (x.AssociationId, x.Source.ExternalObjectId))
            .Select(g => g.OrderByDescending(x => x.ObservedAt).First()).ToArray();
        var candidates = new List<(Guid AssociationId, Guid RepositoryId, Guid ProviderObjectId, string FullName, string Sha, DateTimeOffset CommittedAt)>();
        foreach (var row in selected)
        {
            ct.ThrowIfCancellationRequested();
            if (row.RetrievalCompleteness != "Complete" || row.Version.EvidenceStatus != "Complete" ||
                GitSnapshotEvidenceValidator.Validate(row.Version, row.Source) != GitSnapshotEvidenceValidation.Valid) continue;
            var facts = JsonSerializer.Deserialize<GitFrozenFacts>(row.Version.FrozenFactsJson);
            if (facts is null || facts.Completeness != "Complete" || facts.Category != "commits" ||
                facts.ExternalObjectId.Length is not (40 or 64) || !facts.ExternalObjectId.All(Uri.IsHexDigit) ||
                facts.CommitterDate is not { } committed || committed > asOf) continue;
            candidates.Add((row.AssociationId, row.Source.GitHubRepositoryId, row.Source.Id,
                names[row.Source.GitHubRepositoryId], facts.ExternalObjectId.ToLowerInvariant(), committed.ToUniversalTime()));
        }
        var ordered = candidates.GroupBy(x => (x.RepositoryId, x.Sha)).Select(g => g.OrderByDescending(x => x.CommittedAt).First())
            .Where(x => before is null || x.CommittedAt < before.Value.CommittedAt ||
                x.CommittedAt == before.Value.CommittedAt && (x.RepositoryId.CompareTo(before.Value.RepositoryId) > 0 ||
                    x.RepositoryId == before.Value.RepositoryId && StringComparer.Ordinal.Compare(x.Sha, before.Value.Sha) > 0))
            .OrderByDescending(x => x.CommittedAt).ThenBy(x => x.RepositoryId).ThenBy(x => x.Sha, StringComparer.Ordinal)
            .Take(RecentCommitLimit + 1).ToArray();
        var hasMore = ordered.Length > RecentCommitLimit;
        var page = ordered.Take(RecentCommitLimit).ToArray();
        var messages = new Dictionary<Guid, string?>();
        if (page.Length > 0)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = Math.Max(1, limits.TimeoutMilliseconds / 1000);
            command.CommandText = """
                SELECT "Id", left("PayloadJson" #>> '{commit,message}', @messageLimit)
                FROM "GitHubProviderObjects" WHERE "Id" = ANY(@ids) AND "Category" = 'commits'
                """;
            var idParameter = command.CreateParameter(); idParameter.ParameterName = "ids"; idParameter.Value = page.Select(x => x.ProviderObjectId).Distinct().ToArray(); command.Parameters.Add(idParameter);
            var limitParameter = command.CreateParameter(); limitParameter.ParameterName = "messageLimit"; limitParameter.Value = RecentCommitMessageLimit; command.Parameters.Add(limitParameter);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) messages[reader.GetGuid(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
        }
        var items = page.Select(x => new GitInsightsRecentCommit(x.AssociationId, x.FullName, x.Sha,
            messages.GetValueOrDefault(x.ProviderObjectId), x.CommittedAt)).ToArray();
        var next = hasMore && page.Length > 0 ? CreateRecentCursor(page[^1].CommittedAt, page[^1].RepositoryId, page[^1].Sha) : null;
        await tx.CommitAsync(ct);
        return new GitInsightsRecentCommitsPage(items, next, hasMore);
    }

    private static (DateTimeOffset CommittedAt, Guid RepositoryId, string Sha)? ParseRecentCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            if (cursor.Length > 512) throw new FormatException();
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor.Replace('-', '+').Replace('_', '/')
                .PadRight((cursor.Length + 3) / 4 * 4, '='))).Split('|');
            if (parts.Length != 3 || !DateTimeOffset.TryParse(parts[0], out var at) || !Guid.TryParse(parts[1], out var repositoryId) ||
                parts[2].Length is not (40 or 64) || !parts[2].All(Uri.IsHexDigit)) throw new FormatException();
            return (at.ToUniversalTime(), repositoryId, parts[2].ToLowerInvariant());
        }
        catch (FormatException) { throw Error("INVALID_RECENT_COMMIT_CURSOR", "Recent commit cursor is invalid.", 400); }
    }

    private static string CreateRecentCursor(DateTimeOffset committedAt, Guid repositoryId, string sha) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{committedAt:O}|{repositoryId:D}|{sha}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static IEnumerable<(string Kind, DateTimeOffset? At)> Define(GitFrozenFacts f)
    {
        var d = f.Details;
        switch (f.Category)
        {
            case "commits": yield return ("commit", f.CommitterDate); break;
            case "pull-requests":
                yield return ("pr.opened", d?.CreatedAt);
                if (d?.Merged == true) yield return ("pr.merged", d.MergedAt);
                else if (d?.State == "closed") yield return ("pr.closed_unmerged", d.ClosedAt);
                break;
            case "pull-request-reviews": yield return ("review.submitted", d?.SubmittedAt); break;
            case "issues" when d?.IsPullRequest == false:
                yield return ("issue.opened", d.CreatedAt);
                if (d.State == "closed") yield return ("issue.closed", d.ClosedAt);
                break;
            // Issue comments/releases do not yet have sufficient P1 relationship/category
            // coverage semantics; explicitly excluded rather than inventing activity.
        }
    }
    public static DateTimeOffset Bucket(DateTimeOffset at, string granularity)
    {
        var day = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero);
        return granularity switch { "week" => day.AddDays(-((int)day.DayOfWeek + 6) % 7),
            "month" => new(day.Year, day.Month, 1, 0, 0, 0, TimeSpan.Zero), _ => day };
    }
    private static DateTimeOffset Next(DateTimeOffset at, string g) => g == "month" ? at.AddMonths(1) : at.AddDays(g == "week" ? 7 : 1);
    private static void Need(bool condition, string code, string message, int status) { if (!condition) throw Error(code, message, status); }
    private static GitHubIntegrationException Error(string code, string message, int status) => new(code, message, status);
    private sealed record Event(string Kind, DateTimeOffset At, long? Actor, Guid? Member, string Attribution);
}
