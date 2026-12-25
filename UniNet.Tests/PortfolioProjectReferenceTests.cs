using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class PortfolioProjectReferenceTests
{
    [Theory]
    [InlineData(true, ProjectStatus.Completed, true)]
    [InlineData(false, ProjectStatus.Completed, true)]
    [InlineData(false, ProjectStatus.Active, false)]
    [InlineData(false, ProjectStatus.Pending, false)]
    public async Task CreatorAndMembersCanLinkOnlyCompletedProjects(bool creator, ProjectStatus status, bool allowed)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var owner = new Account { Email = "owner@example.com", Role = AccountRole.Student, Profile = new UserProfile { FullName = "Owner", Nickname = "Owner" } };
        var member = new Account { Email = "member@example.com", Role = AccountRole.Student, Profile = new UserProfile { FullName = "Member", Nickname = "Member" } };
        var outsider = new Account { Email = "outsider@example.com", Role = AccountRole.Student, Profile = new UserProfile { FullName = "Outsider", Nickname = "Outsider" } };
        db.Accounts.AddRange(owner, member, outsider);
        var project = new Project { Creator = owner.Profile!, Title = "Source title", Description = "Source description", LogoUrl = "https://example.test/project-before.png", ProjectField = "Software", Technologies = "[\".NET\",null,{\"name\":\"Docker\"}]", MemberTarget = 2, Status = status, CompletedAt = DateTimeOffset.UtcNow };
        project.Members.Add(new ProjectMember { Id = Guid.NewGuid(), User = member.Profile!, Role = "Developer", Status = ProjectMemberStatus.Active });
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var service = new PortfolioService(db);
        var account = creator ? owner : member;
        var request = new PortfolioContent { Projects = [new() { ProjectId = project.Id, Title = "Spoofed title", PersonalContribution = "Built APIs", Featured = true }] };
        Assert.Equal(allowed ? 1 : 0, (await service.EligibleProjectList(account.Id, default)).Length);
        await Assert.ThrowsAsync<AuthException>(() => service.Save(outsider.Id, request, default));
        if (!allowed)
        {
            await Assert.ThrowsAsync<AuthException>(() => service.Save(account.Id, request, default));
            return;
        }
        var saved = await service.Save(account.Id, request, default);
        var item = Assert.Single(saved.Portfolio.Projects);
        Assert.Equal("Source title", item.Title);
        Assert.Equal(new[] { ".NET", "Docker" }, item.Technologies);
        Assert.Equal(project.LogoUrl, item.CoverUrl);
        Assert.Equal("Built APIs", item.PersonalContribution);
        Assert.Null(item.Verification);
        Assert.DoesNotContain("Spoofed title", account.Profile!.CareerProfile!.ProjectsJson!);
        var visitor = await service.Read(account.Profile.Id, null, default);
        Assert.Null(Assert.Single(visitor.Portfolio.Projects).Verification);
        Assert.Null(Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects).Verification);
        await Assert.ThrowsAsync<AuthException>(() => service.Save(account.Id, request with { Projects = [request.Projects[0], request.Projects[0]] }, default));
        var package = new Package { Id = Guid.NewGuid(), Code = "VERIFY", Name = "Verification", Type = PackageType.Verification, Role = TargetRole.Student, IsActive = true, Price = 15000 };
        // Existing requests were created before version tracking and may have no snapshot.
        var verification = new ProjectVerification { Id = Guid.NewGuid(), Project = project, ProjectVersion = null, RequestByUser = owner.Profile!, Package = package, Status = ProjectVerificationStatus.Pending };
        db.ProjectVerifications.Add(verification);
        await db.SaveChangesAsync();
        Assert.Null(Assert.Single((await service.Read(account.Profile.Id, null, default)).Portfolio.Projects).Verification);
        Assert.Null(Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects).Verification);
        Assert.Single(await service.EligibleProjectList(account.Id, default));
        verification.Status = ProjectVerificationStatus.Failed;
        verification.FinalizedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var failed = Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects).Verification!;
        Assert.Equal("Failed", failed.Status);
        Assert.Null(failed.VerifiedAt);
        Assert.Equal(failed, Assert.Single((await service.Read(account.Profile.Id, null, default)).Portfolio.Projects).Verification);
        Assert.Equal(failed, Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects).Verification);
        Assert.Equal(failed, Assert.Single(await service.EligibleProjectList(account.Id, default)).Verification);
        verification.Status = ProjectVerificationStatus.Verified;
        await db.SaveChangesAsync();
        var passed = Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects).Verification!;
        Assert.Equal("Verified", passed.Status);
        Assert.Equal(1, passed.ProjectVersion);
        Assert.Equal(verification.FinalizedAt, passed.VerifiedAt);
        Assert.Equal(passed.VerifiedAt, Assert.Single((await service.Read(account.Profile!.Id, null, default)).Portfolio.Projects).Verification!.VerifiedAt);
        Assert.Equal(passed, Assert.Single(await service.EligibleProjectList(account.Id, default)).Verification);
        Assert.Equal(passed, Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects).Verification);
        var hub = new ProjectHubService(db);
        var history = await hub.VersionsAsync(project.Id, account.Id, 1, 20, default);
        Assert.Equal(1, history.LatestVerifiedVersion);
        Assert.Equal("Verified", Assert.Single(history.Items).VerificationStatus);
        Assert.Equal(0, history.LegacyVerificationCount);
        // A legacy terminal decision can lack its finalization timestamp. Do not
        // invent a date or remove an otherwise valid official result from the CV.
        var originalFinalizedAt = verification.FinalizedAt;
        verification.FinalizedAt = null;
        await db.SaveChangesAsync();
        var undated = Assert.Single((await service.Read(account.Profile.Id, null, default)).Portfolio.Projects).Verification!;
        Assert.Equal("Verified", undated.Status);
        Assert.Null(undated.VerifiedAt);
        verification.FinalizedAt = originalFinalizedAt;
        await db.SaveChangesAsync();
        // A new pending attempt does not erase the last official portfolio result.
        db.ProjectVerifications.Add(new ProjectVerification { Project = project, ProjectVersion = project.Version, RequestByUser = owner.Profile!,
            Package = package, Status = ProjectVerificationStatus.Pending, SubmittedAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        Assert.Equal(passed, Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects).Verification);
        if (!creator)
        {
            project.Members.Single().Status = ProjectMemberStatus.Kicked;
            await db.SaveChangesAsync();
            Assert.Empty(await service.EligibleProjectList(account.Id, default));
            await Assert.ThrowsAsync<AuthException>(() => service.Save(account.Id, request, default));
            project.Members.Single().Status = ProjectMemberStatus.Active;
            await db.SaveChangesAsync();
        }
        project.Title = "Updated source";
        project.LogoUrl = "https://example.test/project-after.png";
        await db.SaveChangesAsync();
        Assert.Equal("Updated source", Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects).Title);
        Assert.Equal(project.LogoUrl, Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects).CoverUrl);
        // A newly edited v2 has no v2 verification. Keep the owner's selection,
        // but never publish v1's verification as a result for v2.
        project.Version = 2;
        await db.SaveChangesAsync();
        var retained = Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects);
        Assert.Equal(2, retained.Version);
        Assert.Null(retained.Verification);
        var currentPublic = Assert.Single((await service.Read(account.Profile!.Id, null, default)).Portfolio.Projects);
        var currentSnapshot = Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects);
        Assert.Equal(project.Id, currentPublic.ProjectId);
        Assert.Equal(project.Id, currentSnapshot.ProjectId);
        Assert.Equal(2, currentPublic.Version);
        Assert.Equal(2, currentSnapshot.Version);
        Assert.Null(currentPublic.Verification);
        Assert.Null(currentSnapshot.Verification);
        Assert.Null(Assert.Single(await service.EligibleProjectList(account.Id, default)).Verification);
        var v2 = await hub.VersionsAsync(project.Id, account.Id, 1, 20, default);
        Assert.Equal(new[] { 2, 1 }, v2.Items.Select(x => x.Version));
        Assert.Equal("NotVerified", v2.Items[0].VerificationStatus);
        var comparison = await hub.VersionChangesAsync(project.Id, 2, account.Id, default);
        Assert.Equal(1, comparison.PreviousVersion);
        Assert.False(comparison.ComparisonAvailable);
        Assert.Empty(comparison.Changes);
        Assert.Equal(project.Title, comparison.Project.Title);
        project.Status = ProjectStatus.Active;
        await db.SaveChangesAsync();
        Assert.Empty((await service.Me(account.Id, default)).Portfolio.Projects);
    }
}
