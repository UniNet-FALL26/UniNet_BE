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
        var project = new Project { Creator = owner.Profile!, Title = "Source title", Description = "Source description", LogoUrl = "https://example.test/project-before.png", ProjectField = "Software", Technologies = "[\".NET\",null,{\"name\":\"Docker\"}]", MemberTarget = 2, Status = status, CompletedAt = DateTimeOffset.UtcNow, UpdatedAt = new DateTimeOffset(2026, 12, 20, 8, 30, 0, TimeSpan.Zero) };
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
        // Certification is tied to the immutable release selected by the student.
        var release = await db.ProjectVersions.SingleAsync(v => v.ProjectId == project.Id);
        var verification = new ProjectVerification { Id = Guid.NewGuid(), Project = project, ProjectVersion = 1, ProjectVersionId = release.Id, ProjectSnapshotJson = release.SnapshotJson, RequestByUser = owner.Profile!, Package = package, Status = ProjectVerificationStatus.Pending };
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
        var pending = new ProjectVerification { Project = project, ProjectVersion = project.Version, ProjectVersionId = release.Id, RequestByUser = owner.Profile!,
            Package = package, Status = ProjectVerificationStatus.Pending, SubmittedAt = DateTimeOffset.UtcNow.AddHours(1) };
        db.ProjectVerifications.Add(pending);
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
        pending.Status = ProjectVerificationStatus.Cancelled;
        await db.SaveChangesAsync();
        var updated = await hub.UpdateAsync(project.Id, owner.Id, new UniNet.Application.DTOs.Projects.UpdateHubProjectRequest
        { Title = "Updated source", LogoUrl = "https://example.test/project-after.png" }, default);
        Assert.Equal(2, updated.Version);
        var retained = Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects);
        Assert.Equal("Source title", retained.Title);
        Assert.Equal("https://example.test/project-before.png", retained.CoverUrl);
        Assert.Equal(1, retained.Version);
        Assert.Equal(passed, retained.Verification);
        var currentPublic = Assert.Single((await service.Read(account.Profile!.Id, null, default)).Portfolio.Projects);
        var currentSnapshot = Assert.Single((await service.ApplicationSnapshot(account.Id, default)).Portfolio.Projects);
        Assert.Equal(project.Id, currentPublic.ProjectId);
        Assert.Equal(project.Id, currentSnapshot.ProjectId);
        Assert.Equal(1, currentPublic.Version);
        Assert.Equal(1, currentSnapshot.Version);
        Assert.Equal(passed, currentPublic.Verification);
        Assert.Equal(passed, currentSnapshot.Verification);
        Assert.Null(Assert.Single(await service.EligibleProjectList(account.Id, default)).Verification);
        var v2 = await hub.VersionsAsync(project.Id, account.Id, 1, 20, default);
        Assert.Equal(new[] { 2, 1 }, v2.Items.Select(x => x.Version));
        Assert.Equal("NotVerified", v2.Items[0].VerificationStatus);
        var comparison = await hub.VersionChangesAsync(project.Id, 2, account.Id, default);
        Assert.Equal(1, comparison.PreviousVersion);
        Assert.True(comparison.ComparisonAvailable);
        Assert.Contains(comparison.Changes, x => x.Field == "title");
        Assert.Equal(project.Title, comparison.Project.Title);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 8, 30, 0, TimeSpan.Zero), comparison.PreviousUpdatedAt);
        Assert.Equal(updated.UpdatedAt, comparison.CurrentUpdatedAt);
        Assert.Equal(release.CreatedAt, comparison.PreviousCapturedAt);
        Assert.NotEqual(comparison.PreviousUpdatedAt, comparison.CurrentUpdatedAt);
        var viewed = await hub.VersionDetailAsync(project.Id, 1, outsider.Id, default);
        Assert.Equal("Source title", viewed.Project.Title);
        Assert.Equal(passed, viewed.Verification);
        Assert.Equal(2, (await hub.VersionsAsync(project.Id, outsider.Id, 1, 20, default)).TotalVersions);
        var firstComparison = await hub.VersionChangesAsync(project.Id, 1, outsider.Id, default);
        Assert.True(firstComparison.ComparisonAvailable);
        Assert.Null(firstComparison.PreviousUpdatedAt);
        Assert.Null(firstComparison.PreviousCapturedAt);
        Assert.Equal(comparison.PreviousUpdatedAt, firstComparison.CurrentUpdatedAt);
        var partner = new Account { Email = "partner-version@example.com", Role = AccountRole.Partner, Profile = new UserProfile { FullName = "Partner", Nickname = "Partner" } };
        var admin = new Account { Email = "admin-version@example.com", Role = AccountRole.Admin, Profile = new UserProfile { FullName = "Admin", Nickname = "Admin" } };
        var assessor = new Account { Email = "assessor-version@example.com", Role = AccountRole.Assessor, Profile = new UserProfile { FullName = "Assessor", Nickname = "Assessor" } };
        db.Accounts.AddRange(partner, admin, assessor);
        await db.SaveChangesAsync();
        foreach (var viewer in new[] { partner, admin })
        {
            Assert.Equal("Source title", (await hub.VersionDetailAsync(project.Id, 1, viewer.Id, default)).Project.Title);
            Assert.Equal(2, (await hub.VersionsAsync(project.Id, viewer.Id, 1, 20, default)).TotalVersions);
            Assert.True((await hub.VersionChangesAsync(project.Id, 1, viewer.Id, default)).ComparisonAvailable);
        }
        await Assert.ThrowsAsync<ProjectException>(() => hub.VersionChangesAsync(project.Id, 2, assessor.Id, default));
        db.VerificationAssignments.Add(new VerificationAssignment { ProjectVerificationId = verification.Id,
            AssignedToUserId = assessor.Profile!.Id, Status = VerificationAssignmentStatus.Completed, AssignedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        Assert.True((await hub.VersionChangesAsync(project.Id, 2, assessor.Id, default)).ComparisonAvailable);
        var selectedV2 = await service.Save(account.Id, request with { Projects = [request.Projects[0] with { Version = 2 }] }, default);
        Assert.Equal("Updated source", Assert.Single(selectedV2.Portfolio.Projects).Title);
        Assert.Null(Assert.Single(selectedV2.Portfolio.Projects).Verification);
        // An unassessed version retains its ID and follows subsequent edits.
        // The previously evaluated release stays unchanged.
        var pinnedV2 = Assert.Single(selectedV2.Portfolio.Projects);
        var furtherEdit = await hub.UpdateAsync(project.Id, owner.Id,
            new UniNet.Application.DTOs.Projects.UpdateHubProjectRequest { Title = "Updated source again" }, default);
        Assert.Equal(2, furtherEdit.Version);
        var refreshedV2 = Assert.Single((await service.Me(account.Id, default)).Portfolio.Projects);
        Assert.Equal(pinnedV2.ProjectVersionId, refreshedV2.ProjectVersionId);
        Assert.Equal(2, refreshedV2.Version);
        Assert.Equal("Updated source again", refreshedV2.Title);
        Assert.Null(refreshedV2.Verification);
        Assert.Equal("Source title", (await hub.VersionDetailAsync(project.Id, 1, owner.Id, default)).Project.Title);
        project.Visibility = ProjectVisibility.Private;
        await db.SaveChangesAsync();
        foreach (var viewer in new[] { outsider, partner })
        {
            Assert.Equal("PROJECT_NOT_FOUND", (await Assert.ThrowsAsync<ProjectException>(() => hub.VersionsAsync(project.Id, viewer.Id, 1, 20, default))).Code);
            await Assert.ThrowsAsync<ProjectException>(() => hub.VersionDetailAsync(project.Id, 1, viewer.Id, default));
            await Assert.ThrowsAsync<ProjectException>(() => hub.VersionChangesAsync(project.Id, 1, viewer.Id, default));
        }
        Assert.Equal(2, (await hub.VersionsAsync(project.Id, admin.Id, 1, 20, default)).TotalVersions);
        Assert.True((await hub.VersionChangesAsync(project.Id, 1, admin.Id, default)).ComparisonAvailable);
        project.Status = ProjectStatus.Active;
        await db.SaveChangesAsync();
        Assert.Empty((await service.Me(account.Id, default)).Portfolio.Projects);
    }
}
