using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using UniNet.API.Controllers;
using UniNet.Application.Interfaces;
using UniNet.Application.Common;
using UniNet.Application.DTOs;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

// Default test runs never connect to an inherited/local database implicitly.
public sealed class InsightsPostgresFactAttribute : FactAttribute
{
    public InsightsPostgresFactAttribute() { if (Environment.GetEnvironmentVariable("UNINET_INSIGHTS_DISPOSABLE") != "1") Skip = "Requires explicitly provisioned local disposable Insights PostgreSQL on port55479."; }
}
public sealed class InsightsPostgresTheoryAttribute : TheoryAttribute
{
    public InsightsPostgresTheoryAttribute() { if (Environment.GetEnvironmentVariable("UNINET_INSIGHTS_DISPOSABLE") != "1") Skip = "Requires explicitly provisioned local disposable Insights PostgreSQL on port55479."; }
}

public sealed class GitInsightsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EventAt = Now.AddDays(-1);
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact]
    public void WeekBucketsStartOnMondayUtc()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
            GitInsightsService.Bucket(new DateTimeOffset(2026, 12, 6, 23, 59, 0, TimeSpan.Zero), "week"));
    }

    [InsightsPostgresFact]
    public async Task DeduplicatesBranchesPrRelationshipsAndObservationsButNotRepositories()
    {
        await using var f = await Fixture.Create();
        var link = await f.Link();
        await f.Add(link, Commit(), "main"); await f.Add(link, Commit(), "dev");
        await f.Add(link, Commit("pull-request-commits"), "1");
        var second = await f.Link(); await f.Add(second, Commit(), "main");
        var before = await f.Schema();
        var result = await f.Read();
        Assert.Equal(2, result.Metrics["commits"].Total);
        Assert.Equal(2, Assert.Single(result.Metrics["contributors"].Contributors).Count);
        Assert.Equal(before, await f.Schema());
        Assert.All(f.Guard.Commands, sql => Assert.True(sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || sql.StartsWith("SET TRANSACTION READ ONLY")));
        Assert.Equal(0, f.Guard.Saves); Assert.Empty(f.Reader.ChangeTracker.Entries());
        Assert.Equal(0, await f.Owner.GitContributionRuns.CountAsync()); Assert.Equal(0, await f.Owner.Set<ProjectGitEvidenceSnapshot>().CountAsync());
    }

    [InsightsPostgresFact]
    public async Task ReadOnlyDatabaseRoleActuallyCannotWrite()
    {
        await using var f = await Fixture.Create(); await f.Read();
        await using var c = new NpgsqlConnection(f.ReadConnection); await c.OpenAsync();
        await using var command = new NpgsqlCommand("DELETE FROM \"GitActivities\" WHERE false", c);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [InsightsPostgresTheory]
    [InlineData("revoked")]
    [InlineData("unlinked")]
    [InlineData("lost")]
    [InlineData("no-grant")]
    [InlineData("no-visibility")]
    [InlineData("foreign-project")]
    public async Task DoesNotExposeRestrictedOrForeignEvidence(string mode)
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        await f.Add(link, Commit(), "main");
        if (mode == "revoked") { var connection = await f.Owner.GitHubOAuthConnections.SingleAsync(); connection.RevokedAt = Now.AddHours(-1); connection.Status = GitHubOAuthConnectionStatus.Revoked; }
        if (mode == "unlinked") link.UnlinkedAt = Now.AddHours(-1);
        if (mode == "lost") link.AccessStatus = ProjectGitRepositoryAccessStatus.AccessLost;
        if (mode == "no-grant") f.Owner.ProjectGitActivityGrants.RemoveRange(await f.Owner.ProjectGitActivityGrants.ToListAsync());
        if (mode == "no-visibility") f.Owner.ProjectGitActivityVisibilities.RemoveRange(await f.Owner.ProjectGitActivityVisibilities.ToListAsync());
        if (mode == "foreign-project") { var other = f.Project(); f.Owner.Add(other); f.ProjectId = other.Id; }
        await f.Owner.SaveChangesAsync();
        var result = await f.Read(); Assert.Null(result.Metrics["commits"].Total);
        Assert.Equal("UNAVAILABLE", result.Metrics["commits"].Status);
        if (mode is "lost" or "revoked" or "unlinked") Assert.Empty(result.Repositories);
    }

    [InsightsPostgresFact]
    public async Task ViewerAndAssociationFiltersAreProjectScoped()
    {
        await using var f = await Fixture.Create();
        var forbidden = await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(account: Guid.NewGuid())); Assert.Equal(403, forbidden.Status);
        var invalid = await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(new() { RepositoryIds = [Guid.NewGuid()] })); Assert.Equal(400, invalid.Status);
    }

    [InsightsPostgresFact]
    public async Task VerifiedIdentityHistoryIsUsedAndMemberFilterDoesNotGuessLogin()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        await f.Identity(123); await f.Add(link, Commit(), "main");
        var result = await f.Read(new() { MemberId = f.Account.Profile!.Id });
        Assert.Equal(1, result.Metrics["commits"].Total); Assert.Equal(f.Account.Profile.Id, Assert.Single(result.Metrics["contributors"].Contributors).MemberId);
        var history = await f.Owner.ProjectGitMemberIdentityHistory.SingleAsync();
        // Append a revocation; never rewrite immutable history.
        f.Owner.Add(new ProjectGitMemberIdentityHistory { IdentityId = history.IdentityId, ProjectId = f.ProjectId, UserProfileId = f.Account.Profile.Id,
            ExternalAccountId = 123, ExternalUsername = "fixture", PerformedByProfileId = f.Account.Profile.Id,
            VerifiedByConnectionId = link.OAuthConnectionId, NewStatus = ProjectGitMemberIdentityStatus.Inactive, OccurredAt = Now.AddMinutes(-1) });
        await f.Owner.SaveChangesAsync();
        Assert.Null((await f.Read(new() { MemberId = f.Account.Profile.Id })).Metrics["commits"].Total);
        Assert.Null(Assert.Single((await f.Read()).Metrics["contributors"].Contributors).MemberId);
    }

    [InsightsPostgresFact]
    public async Task Top50GroupsOthersWithoutLosingTotals()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        for (var i = 1; i <= 52; i++) await f.Add(link, Commit(sha: i.ToString("x40"), actor: i), "main");
        var result = await f.Read(); var contributors = result.Metrics["contributors"];
        Assert.Equal(52, contributors.Total); Assert.Equal(51, contributors.Contributors.Count);
        Assert.Equal(52, contributors.Contributors.Sum(x => x.Count)); Assert.Equal(2, contributors.Contributors.Single(x => x.Key == "others").Count);
    }

    [InsightsPostgresTheory]
    [InlineData("hash")]
    [InlineData("missing-date")]
    [InlineData("incomplete")]
    [InlineData("ambiguous-author")]
    public async Task MissingInvalidAndAmbiguousFactsAreNotInferred(string kind)
    {
        await using var f = await Fixture.Create(); var link = await f.Link(); var facts = Commit();
        if (kind == "missing-date") facts = facts with { CommitterDate = null };
        if (kind == "incomplete") facts = facts with { Completeness = "Incomplete" };
        if (kind == "ambiguous-author") facts = facts with { Actors = [new("author", "123"), new("author", "456")] };
        await f.Add(link, facts, "main", badHash: kind == "hash");
        var result = await f.Read();
        if (kind != "ambiguous-author") Assert.Null(result.Metrics["commits"].Total);
        else Assert.Equal("unattributed", Assert.Single(result.Metrics["contributors"].Contributors).Key);
    }

    [InsightsPostgresFact]
    public async Task MostRecentIncompleteEvidenceDoesNotFallBackToOlderCompleteFacts()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        await f.Add(link, Commit(), "main", observed: Now.AddHours(-2));
        await f.Add(link, Commit() with { Completeness = "Incomplete" }, "main", observed: Now.AddHours(-1));
        Assert.Null((await f.Read()).Metrics["commits"].Total);
    }

    [InsightsPostgresFact]
    public async Task DateRangeIsHalfOpenUtcAndPulseUsesLifecycleDatesNotActivityTimestamp()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        await f.Add(link, Commit() with { CommitterDate = EventAt.AddDays(-1) }, "main");
        await f.Add(link, Commit(sha: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb") with { CommitterDate = EventAt }, "main");
        var pr = Commit("pull-requests", "11") with { AuthorDate = null, CommitterDate = null, Actors = [new("actor", "123")],
            Details = new(EventAt.AddDays(-1), Now, null, EventAt, null, "closed", true, null, null, null, 11, null, []) };
        await f.Add(link, pr, "");
        var result = await f.Read(new() { StartDate = EventAt, EndDate = Now });
        Assert.Equal(1, result.Metrics["commits"].Total);
        Assert.Equal(1, result.Metrics["pulse"].Categories["pr.merged"]); Assert.False(result.Metrics["pulse"].Categories.ContainsKey("pr.opened"));
        Assert.Equal(2, result.Metrics["heatmap"].Total);
    }

    [InsightsPostgresTheory]
    [InlineData("range")]
    [InlineData("granularity")]
    [InlineData("metrics")]
    [InlineData("member")]
    public async Task RejectsInvalidFilters(string kind)
    {
        await using var f = await Fixture.Create(); var request = new GitInsightsRequest();
        if (kind == "range") request.StartDate = Now.AddDays(-367);
        if (kind == "granularity") request.Granularity = "hour";
        if (kind == "metrics") request.Metrics = ["traffic"];
        if (kind == "member") request.MemberId = Guid.NewGuid();
        Assert.Equal(400, (await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(request))).Status);
    }

    [InsightsPostgresFact]
    public async Task NoSilentRepositoryOrEvidenceTruncationAndCancellation()
    {
        await using var f = await Fixture.Create();
        for (var i = 0; i < 11; i++) await f.Link();
        Assert.Equal(11, (await f.Read()).Repositories.Count); // More than ten is supported.
        var error = await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(limits: new(Repositories: 10))); Assert.Equal(422, error.Status);
        var link = await f.Owner.ProjectGitRepositories.FirstAsync(); await f.Add(link, Commit(), "main");
        Assert.Equal(422, (await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(limits: new(Observations: 0)))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(limits: new(FactsCharacters: 2)))).Status);
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(ct: stop.Token));
        var timeout = await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(limits: new(TimeoutMilliseconds: 0)));
        Assert.Equal(504, timeout.Status);
    }

    [InsightsPostgresFact]
    public async Task RepositoryReadCommandCountDoesNotGrowPerRepository()
    {
        await using var f = await Fixture.Create(); await f.Link();
        await f.Read(); var oneRepository = f.Guard.Commands.Count;
        for (var i = 0; i < 11; i++) await f.Link();
        f.Guard.Commands.Clear();
        var response = await f.Read();
        Assert.Equal(12, response.Repositories.Count);
        Assert.True(f.Guard.Commands.Count <= oneRepository + 1,
            $"Commands grew from {oneRepository} to {f.Guard.Commands.Count} for12 repositories.");
    }

    [InsightsPostgresFact]
    public async Task DeadlineCancelsAnInFlightRead()
    {
        await using var f = await Fixture.Create(); f.Guard.DelayMilliseconds = 1000;
        var error = await Assert.ThrowsAsync<GitHubIntegrationException>(() => f.Read(limits: new(TimeoutMilliseconds: 100)));
        Assert.Equal("INSIGHTS_TIMEOUT", error.Code);
    }

    [InsightsPostgresFact]
    public async Task CoverageIsPartialAndNoDataIsNotAClaimOfZero()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        Assert.Equal("UNAVAILABLE", (await f.Read()).Metrics["commits"].Status);
        await f.Add(link, Commit(), "main");
        var job = await f.Owner.GitSyncJobs.FirstAsync();
        f.Owner.Add(new GitSyncCheckpoint { SyncJobId = job.Id, Category = "commits", ScopeKey = "main", Status = GitSyncCheckpointStatus.InProgress });
        await f.Owner.SaveChangesAsync(); var result = await f.Read();
        Assert.Equal("PARTIAL", result.Metrics["commits"].Status); Assert.Equal(1, result.Coverage.IncompleteScopes);
        Assert.DoesNotContain("protected", JsonSerializer.Serialize(result));
    }

    [InsightsPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppInstallationGrantIsCheckedWithoutProviderCalls(bool revoked)
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        var repo = await f.Owner.GitHubRepositories.SingleAsync();
        var installation = new GitHubAppInstallation { ProviderInstallationId = 11, OwnerAccountId = 12, OwnerLogin = "fixture", OwnerType = "User", Status = GitHubAppInstallationStatus.Active };
        f.Owner.Add(installation); await f.Owner.SaveChangesAsync();
        var grant = new GitHubAppRepositoryGrant { InstallationId = installation.Id, ProviderRepositoryId = repo.ProviderRepositoryId, RevokedAt = revoked ? Now.AddHours(-1) : null };
        f.Owner.Add(grant); await f.Owner.SaveChangesAsync();
        // Test setup uses the actual App credential-source contract.
        link.CredentialSource = GitRepositoryCredentialSource.GitHubApp; link.OAuthConnectionId = null; link.GitHubAppRepositoryGrantId = grant.Id;
        await f.Owner.SaveChangesAsync();
        var result = await f.Read(); Assert.Equal(revoked ? 0 : 1, result.Repositories.Count);
    }

    [InsightsPostgresFact]
    public async Task SameTimeConflictingVersionsAreExcludedRatherThanChosenArbitrarily()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        await f.Add(link, Commit(), "main");
        await f.Add(link, Commit(actor: 456), "main");
        var result = await f.Read(); Assert.Null(result.Metrics["commits"].Total); Assert.True(result.Coverage.ExcludedEvidence > 0);
    }

    [InsightsPostgresFact]
    public async Task RepositoryMetricFiltersStalenessAndUtcBuckets()
    {
        await using var f = await Fixture.Create(); var first = await f.Link(); var second = await f.Link();
        await f.Add(first, Commit(), "main", observed: Now.AddDays(-3)); await f.Add(second, Commit(sha: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"), "main");
        var result = await f.Read(new() { RepositoryIds = [first.Id], Metrics = ["commits"], Granularity = "week" });
        Assert.Single(result.Metrics); Assert.Equal(1, result.Metrics["commits"].Total); Assert.True(Assert.Single(result.Repositories).Stale);
        Assert.All(result.Metrics["commits"].Buckets, b => { Assert.Equal(DayOfWeek.Monday, b.Start.DayOfWeek); Assert.Equal(TimeSpan.Zero, b.Start.Offset); });
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), GitInsightsService.Bucket(EventAt, "month"));
    }

    [InsightsPostgresFact]
    public async Task PureMergeIsRawActivityAndDoesNotRunOfficialScoring()
    {
        await using var f = await Fixture.Create(); var link = await f.Link();
        var facts = Commit(); facts = facts with { Details = facts.Details! with { ParentShas = [Sha, Sha], ParentTreeShas = [Sha, Sha], TreeSha = Sha } };
        await f.Add(link, facts, "main");
        Assert.Equal(1, (await f.Read()).Metrics["commits"].Total);
        Assert.Empty(await f.Owner.GitContributionRuns.ToListAsync());
    }

    [Fact]
    public async Task ControllerRequiresStudentAndForwardsOnlyReadContractWithNoStore()
    {
        var authorization = Assert.Single(typeof(ProjectGitInsightsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal("Student", authorization.Roles);
        Assert.NotNull(typeof(ProjectGitInsightsController).GetMethod("Get")!.GetCustomAttributes(typeof(HttpGetAttribute), true).SingleOrDefault());
        var stub = new StubInsights(); var account = Guid.NewGuid(); var project = Guid.NewGuid(); var request = new GitInsightsRequest();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, account.ToString())], "fixture")) };
        var controller = new ProjectGitInsightsController(stub) { ControllerContext = new ControllerContext { HttpContext = http } };
        await controller.Get(project, request, default);
        Assert.Equal((account, project), stub.Called); Assert.Same(request, stub.Request); Assert.Equal("no-store", http.Response.Headers.CacheControl);
        http.User = new ClaimsPrincipal();
        Assert.Equal(401, (await Assert.ThrowsAsync<GitHubIntegrationException>(() => controller.Get(project, request, default))).Status);
    }
    private sealed class StubInsights : IGitInsightsService
    {
        public (Guid, Guid) Called; public GitInsightsRequest? Request;
        public Task<GitInsightsResponse> GetAsync(Guid accountId, Guid projectId, GitInsightsRequest request, CancellationToken ct)
        { Called = (accountId, projectId); Request = request; return Task.FromResult<GitInsightsResponse>(null!); }
        public Task<GitInsightsRecentCommitsPage> GetRecentCommitsAsync(Guid accountId, Guid projectId, string? cursor, CancellationToken ct)
            => Task.FromResult(new GitInsightsRecentCommitsPage([], null, false));
    }

    private static GitFrozenFacts Commit(string category = "commits", string sha = Sha, long actor = 123) => new(4, category, sha,
        EventAt, EventAt, null, [new("author", actor.ToString()), new("committer", "999")], "Complete",
        new(null, null, null, null, null, null, null, null, null, null, null, null, [], ParentShas: [], TreeSha: Sha));

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class ReadGuard : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public int Saves { get; set; }
        public int DelayMilliseconds { get; set; }
        private void Check(DbCommand command)
        {
            Commands.Add(command.CommandText);
            Assert.True(command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || command.CommandText == "SET TRANSACTION READ ONLY", "Unexpected analytics SQL");
        }
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default) { Check(command); if (DelayMilliseconds > 0) await Task.Delay(DelayMilliseconds, ct); return result; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) { Check(command); return ValueTask.FromResult(result); }
    }
    private sealed class NoSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) => throw new InvalidOperationException("Analytics must never SaveChanges");
    }
    private sealed class Fixture : IAsyncDisposable
    {
        private const string Master = "Host=127.0.0.1;Port=55479;Database=postgres;Username=fixture;Password=insights-synthetic-only;Timeout=5";
        private readonly string name = "insights_" + Guid.NewGuid().ToString("N");
        public UniNetDbContext Owner = null!, Reader = null!;
        public Account Account = null!; public Guid ProjectId;
        public ReadGuard Guard { get; } = new();
        public string ReadConnection => Master.Replace("Database=postgres", "Database=" + name).Replace("Username=fixture;Password=insights-synthetic-only", "Username=insights_reader;Password=reader-synthetic-only");
        public static async Task<Fixture> Create()
        {
            if (Environment.GetEnvironmentVariable("UNINET_INSIGHTS_DISPOSABLE") != "1") throw new InvalidOperationException("Explicit local disposable fixture required on port55479. Never use Production credentials.");
            var f = new Fixture();
            await using var master = new NpgsqlConnection(Master); await master.OpenAsync();
            await using (var create = new NpgsqlCommand("CREATE DATABASE " + f.name, master)) await create.ExecuteNonQueryAsync();
            f.Owner = new(new DbContextOptionsBuilder<UniNetDbContext>().UseNpgsql(Master.Replace("Database=postgres", "Database=" + f.name)).Options);
            await f.Owner.Database.EnsureCreatedAsync();
            f.Account = new Account { Email = "fixture@example.test", Role = AccountRole.Student, Status = AccountStatus.Active, Profile = new UserProfile { FullName = "Fixture", Nickname = "fixture" } };
            f.Owner.Add(f.Account); var project = f.Project(); f.Owner.Add(project); await f.Owner.SaveChangesAsync(); f.ProjectId = project.Id;
            await f.Owner.Database.ExecuteSqlRawAsync("GRANT USAGE ON SCHEMA public TO insights_reader; GRANT SELECT ON ALL TABLES IN SCHEMA public TO insights_reader");
            f.Reader = new(new DbContextOptionsBuilder<UniNetDbContext>().UseNpgsql(f.ReadConnection).AddInterceptors(f.Guard, new NoSave()).Options);
            return f;
        }
        public Project Project() => new() { Creator = Account.Profile!, Title = "Fixture", ProjectField = "Engineering", Description = "Synthetic", Status = ProjectStatus.Active, CreatedAt = Now.AddYears(-1) };
        public async Task<ProjectGitRepository> Link()
        {
            var count = await Owner.GitHubRepositories.CountAsync();
            var repo = new GitHubRepository { ProviderRepositoryId = count + 1, ProviderOwnerId = 1, OwnerLogin = "fixture", Name = "repo" + count, FullName = "fixture/repo" + count, HtmlUrl = "https://github.com/fixture/repo" + count, IsPrivate = true };
            var connection = new GitHubOAuthConnection { AccountId = Account.Id, ProviderAccountId = (count + 1).ToString(), Login = "fixture" + count, AccessTokenEncrypted = "protected-synthetic-only" };
            Owner.AddRange(repo, connection); await Owner.SaveChangesAsync();
            var link = new ProjectGitRepository { ProjectId = ProjectId, GitHubRepositoryId = repo.Id, OAuthConnectionId = connection.Id, LinkedByProfileId = Account.Profile!.Id, AccessStatus = ProjectGitRepositoryAccessStatus.Active, LinkedAt = Now.AddYears(-1) };
            Owner.Add(link); await Owner.SaveChangesAsync(); return link;
        }
        public async Task Identity(long actor)
        {
            var link = await Owner.ProjectGitRepositories.FirstAsync();
            var identity = new ProjectGitMemberIdentity { ProjectId = ProjectId, UserProfileId = Account.Profile!.Id, ExternalAccountId = actor, ExternalUsername = "fixture", VerifiedByConnectionId = link.OAuthConnectionId };
            Owner.Add(identity); await Owner.SaveChangesAsync();
            Owner.Add(new ProjectGitMemberIdentityHistory { IdentityId = identity.Id, ProjectId = ProjectId, UserProfileId = identity.UserProfileId, ExternalAccountId = actor,
                ExternalUsername = "fixture", PerformedByProfileId = identity.UserProfileId, VerifiedByConnectionId = link.OAuthConnectionId, NewStatus = ProjectGitMemberIdentityStatus.Active, OccurredAt = Now.AddDays(-20) });
            await Owner.SaveChangesAsync();
        }
        public async Task Add(ProjectGitRepository link, GitFrozenFacts facts, string scope, DateTimeOffset? observed = null, bool badHash = false)
        {
            var at = observed ?? Now.AddHours(-1);
            var source = await Owner.GitHubProviderObjects.SingleOrDefaultAsync(x => x.GitHubRepositoryId == link.GitHubRepositoryId && x.Category == facts.Category && x.ExternalObjectId == facts.ExternalObjectId);
            if (source is null) { source = new() { GitHubRepositoryId = link.GitHubRepositoryId, Category = facts.Category, ExternalObjectId = facts.ExternalObjectId, PayloadJson = "{}", FirstObservedAt = at, LastObservedAt = at }; Owner.Add(source); await Owner.SaveChangesAsync(); }
            var canonical = GitFrozenFactsCanonicalizer.Canonicalize(facts);
            var version = await Owner.GitEvidenceVersions.SingleOrDefaultAsync(x => x.GitHubProviderObjectId == source.Id && x.ContentHash == canonical.Sha256);
            if (version is null) { version = new() { GitHubProviderObjectId = source.Id, GitHubRepositoryId = link.GitHubRepositoryId, EvidenceSchemaVersion = facts.SchemaVersion, CanonicalizationVersion = 1, ContentHash = badHash ? new string('0',64) : canonical.Sha256, FrozenFactsJson = System.Text.Encoding.UTF8.GetString(canonical.Bytes), EvidenceStatus = facts.Completeness }; Owner.Add(version); await Owner.SaveChangesAsync(); }
            var job = new GitSyncJob { ProjectGitRepositoryId = link.Id, GitHubRepositoryId = link.GitHubRepositoryId, OAuthConnectionId = link.OAuthConnectionId,
                Status = GitSyncJobStatus.Completed, CompletedAt = at, CreatedAt = at.AddMinutes(-1), UpdatedAt = at };
            Owner.Add(job); await Owner.SaveChangesAsync();
            if (!await Owner.ProjectGitActivityGrants.AnyAsync(x => x.ProjectGitRepositoryId == link.Id && x.GitHubProviderObjectId == source.Id)) Owner.Add(new ProjectGitActivityGrant { ProjectGitRepositoryId = link.Id, GitHubProviderObjectId = source.Id, ObservedAt = at });
            if (facts.Category != "pull-request-commits" && !await Owner.GitActivities.AnyAsync(x => x.GitHubProviderObjectId == source.Id))
            {
                var activity = new GitActivity { GitHubProviderObjectId = source.Id, ActivityType = "fixture.observed", OccurredAt = at };
                Owner.Add(activity); await Owner.SaveChangesAsync();
                Owner.Add(new ProjectGitActivityVisibility { ProjectGitRepositoryId = link.Id, GitActivityId = activity.Id, ObservedAt = at });
            }
            Owner.Add(new ProjectEvidenceObservation { ProjectGitRepositoryId = link.Id, GitHubRepositoryId = link.GitHubRepositoryId, GitSyncJobId = job.Id,
                GitEvidenceVersionId = version.Id, Category = facts.Category, ScopeKey = scope, ObservedAt = at, AuthorizationSource = "OAuth", RetrievalCompleteness = "Complete" });
            await Owner.SaveChangesAsync();
        }
        public Task<GitInsightsResponse> Read(GitInsightsRequest? request = null, Guid? account = null, GitInsightsLimits? limits = null, CancellationToken ct = default) =>
            new GitInsightsService(Reader, new FixedClock(), limits ?? new()).GetAsync(account ?? Account.Id, ProjectId, request ?? new(), ct);
        public async Task<string> Schema()
        {
            var rows = await Owner.Database.SqlQueryRaw<string>("SELECT pg_get_constraintdef(oid) AS \"Value\" FROM pg_constraint WHERE connamespace = 'public'::regnamespace ORDER BY oid").ToListAsync();
            var columns = await Owner.Database.SqlQueryRaw<string>("SELECT table_name || ':' || column_name || ':' || data_type AS \"Value\" FROM information_schema.columns WHERE table_schema='public' ORDER BY table_name, ordinal_position").ToListAsync();
            var indexes = await Owner.Database.SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname='public' ORDER BY indexname").ToListAsync();
            return string.Join("\n", rows.Concat(columns).Concat(indexes));
        }
        public async ValueTask DisposeAsync()
        {
            await Reader.DisposeAsync(); await Owner.DisposeAsync(); NpgsqlConnection.ClearAllPools();
            await using var master = new NpgsqlConnection(Master); await master.OpenAsync();
            await using var drop = new NpgsqlCommand("DROP DATABASE " + name + " WITH (FORCE)", master); await drop.ExecuteNonQueryAsync();
        }
    }
}
