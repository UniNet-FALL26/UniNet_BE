using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.DTOs.Projects;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using Xunit;

namespace UniNet.Tests;

public sealed partial class ProjectVerificationTests
{
    [Theory]
    [InlineData(AccountRole.Student, ProjectVerificationStatus.Verified)]
    [InlineData(AccountRole.Partner, ProjectVerificationStatus.Verified)]
    [InlineData(AccountRole.Student, ProjectVerificationStatus.Failed)]
    [InlineData(AccountRole.Partner, ProjectVerificationStatus.Failed)]
    public async Task OutsiderCanReadFinalReportOfPublicCompletedProjectOnly(AccountRole role, ProjectVerificationStatus outcome)
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var outsider = Fixture.Account("Outsider", role);
        f.Db.Accounts.Add(outsider);
        f.Project.Visibility = ProjectVisibility.Public;
        await f.Db.SaveChangesAsync();
        var reports = new ReportService(f.Db);
        await reports.SaveDraftAsync(data.Staff.AccountId, data.Assignment, new(Findings: "Private draft"));
        await Error("FORBIDDEN", () => f.Service.GetFinalResultAsync(data.Case, outsider.Id));
        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<ReportException>(() =>
            reports.GetDraftAsync(outsider.Id, data.Assignment))).Code);

        var submitted = await reports.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment, outcome));
        var result = await f.Service.GetFinalResultAsync(data.Case, outsider.Id);
        Assert.Equal(outcome, result.Status);
        Assert.Equal(submitted.Id, Assert.Single(result.Reports).Id);
        Assert.Equal(submitted.Findings, (await reports.GetDetailAsync(submitted.Id, outsider.Id)).Findings);
        Assert.Equal(submitted.Assessment!.TotalScore, (await reports.GetCurrentAsync(data.Assignment, outsider.Id)).Assessment!.TotalScore);
        await Error("FORBIDDEN", () => f.Service.GetDetailAsync(data.Case, outsider.Id));
        await Error("FORBIDDEN", () => f.Service.GetMyVerificationsAsync(outsider.Id, f.Project.Id));
        await Error("FORBIDDEN", () => f.Service.CancelAsync(data.Case, outsider.Id, new("Not mine")));

        // Old versions remain readable even when the current version has no result.
        var hub = new ProjectHubService(f.Db);
        Assert.Equal(2, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Title = "Revised public project" }, default)).Version);
        Assert.Equal(submitted.Id, Assert.Single((await f.Service.GetFinalResultAsync(data.Case, outsider.Id)).Reports).Id);
        Assert.Equal(submitted.Id, (await reports.GetCurrentAsync(data.Assignment, outsider.Id)).Id);

        async Task Denied()
        {
            await Error("FORBIDDEN", () => f.Service.GetFinalResultAsync(data.Case, outsider.Id));
            Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<ReportException>(() => reports.GetDetailAsync(submitted.Id, outsider.Id))).Code);
            Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<ReportException>(() => reports.GetCurrentAsync(data.Assignment, outsider.Id))).Code);
        }
        f.Project.Visibility = ProjectVisibility.Private;
        await f.Db.SaveChangesAsync();
        await Denied();
        f.Project.Visibility = ProjectVisibility.Public;
        f.Project.Status = ProjectStatus.Hidden;
        await f.Db.SaveChangesAsync();
        await Denied();
        f.Project.Status = ProjectStatus.Active;
        await f.Db.SaveChangesAsync();
        await Denied();
        f.Project.Status = ProjectStatus.Completed;
        outsider.Status = AccountStatus.Suspended;
        await f.Db.SaveChangesAsync();
        Assert.Equal("ACCOUNT_INACTIVE", (await Assert.ThrowsAsync<ProjectVerificationException>(() =>
            f.Service.GetFinalResultAsync(data.Case, outsider.Id))).Code);
        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<ReportException>(() => reports.GetDetailAsync(submitted.Id, outsider.Id))).Code);
        f.Project.Visibility = ProjectVisibility.Private;
        await f.Db.SaveChangesAsync();
        // Team access is unaffected by project visibility.
        Assert.Equal(submitted.Id, (await reports.GetDetailAsync(submitted.Id, f.Owner.Id)).Id);
    }

    [Fact]
    public async Task ActiveMemberCanReadVerificationButCannotRegisterOrChangeBooking()
    {
        await using var f = await Fixture.CreateAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        f.Db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = f.Project.Id, UserId = f.Other.Profile!.Id,
            Role = "Developer", Status = ProjectMemberStatus.Active
        });
        await f.Db.SaveChangesAsync();
        Assert.Equal(id, (await f.Service.GetDetailAsync(id, f.Other.Id)).Verification.Id);
        Assert.Equal(id, Assert.Single((await f.Service.GetMyVerificationsAsync(f.Other.Id)).Verifications).Id);
        Assert.Equal(id, Assert.Single((await f.Service.GetMyVerificationsAsync(f.Other.Id, f.Project.Id)).Verifications).Id);
        var verification = await f.Db.ProjectVerifications.SingleAsync();
        verification.Status = ProjectVerificationStatus.Verified;
        await f.Db.SaveChangesAsync();
        Assert.Equal(ProjectVerificationStatus.Verified, (await f.Service.GetFinalResultAsync(id, f.Other.Id)).Status);
        await Error("FORBIDDEN", () => f.Service.CreateAsync(f.Project.Id, f.Other.Id, new(f.Package.Id)));
        await Error("FORBIDDEN", () => f.Service.ScheduleMeetingAsync(id, f.Other.Id, Fixture.Slot()));
        await Error("FORBIDDEN", () => f.Service.CancelAsync(id, f.Other.Id, new("Cancel")));
    }

    [Theory]
    [InlineData(ProjectMemberStatus.Left, false)]
    [InlineData(ProjectMemberStatus.Kicked, false)]
    [InlineData(ProjectMemberStatus.Active, true)]
    public async Task FormerMemberCannotReadVerifications(ProjectMemberStatus status, bool hasLeftAt)
    {
        await using var f = await Fixture.CreateAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        f.Db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = f.Project.Id, UserId = f.Other.Profile!.Id,
            Role = "Developer", Status = status,
            LeftAt = hasLeftAt ? DateTimeOffset.UtcNow : null
        });
        await f.Db.SaveChangesAsync();
        await Error("FORBIDDEN", () => f.Service.GetDetailAsync(id, f.Other.Id));
        await Error("FORBIDDEN", () => f.Service.GetFinalResultAsync(id, f.Other.Id));
        await Error("FORBIDDEN", () => f.Service.GetMyVerificationsAsync(f.Other.Id, f.Project.Id));
        Assert.Empty((await f.Service.GetMyVerificationsAsync(f.Other.Id)).Verifications);
    }

    [Theory]
    [InlineData("Developer")]
    [InlineData("Leader")]
    public async Task ActiveMemberCanJoinMeetingButCannotStartIt(string role)
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareMeetingAsync(f);
        f.Db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = f.Project.Id, UserId = f.Other.Profile!.Id,
            Role = role, Status = ProjectMemberStatus.Active
        });
        await f.Db.SaveChangesAsync();
        var room = await data.Service.GetOrCreateRoomAsync(data.Assignment, f.Owner.Id);
        Assert.Equal(room.JoinUrl, (await data.Service.GetAsync(data.Assignment, f.Other.Id)).JoinUrl);
        Assert.Equal(room.JoinUrl, (await data.Service.JoinAsync(data.Assignment, f.Other.Id)).JoinUrl);
        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<MeetingException>(() =>
            data.Service.StartAsync(data.Assignment, f.Other.Id))).Code);
    }

    [Fact]
    public async Task ProjectVersionRemainsPinnedAfterEditsAndReportDraftIsVisibleToStudents()
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var hub = new ProjectHubService(f.Db);
        var update = new UpdateHubProjectRequest { Title = "Updated project" };
        var locked = await Assert.ThrowsAsync<ProjectException>(() => hub.UpdateAsync(f.Project.Id, f.Owner.Id, update, default));
        Assert.Equal("PROJECT_VERIFICATION_IN_PROGRESS", locked.Code);

        var reports = new ReportService(f.Db);
        await reports.SaveDraftAsync(data.Staff.AccountId, data.Assignment, new(Findings: "Draft work"));
        var detail = await f.Service.GetDetailAsync(data.Case, f.Owner.Id);
        Assert.True(Assert.Single(detail.Assignments).HasReportDraft);
        Assert.Equal("Draft work", (await reports.GetDraftAsync(f.Owner.Id, data.Assignment)).Draft.Findings);

        await reports.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        Assert.Equal(1, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id,
            new UpdateHubProjectRequest { Title = detail.Project.Title }, default)).Version);
        var edited = await hub.UpdateAsync(f.Project.Id, f.Owner.Id, update, default);
        Assert.Equal(update.Title, edited.Title);
        Assert.Equal((short)ProjectStatus.Completed, edited.Status);
        Assert.Equal(2, edited.Version);
        Assert.Null(edited.Verification);
        Assert.Equal(2, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id,
            new UpdateHubProjectRequest { Description = "A revised project description" }, default)).Version);
        var history = await hub.VersionsAsync(f.Project.Id, f.Owner.Id, 1, 20, default);
        Assert.Equal(new[] { 2, 1 }, history.Items.Select(v => v.Version));
        Assert.Equal("NotVerified", history.Items[0].VerificationStatus);
        var changes = await hub.VersionChangesAsync(f.Project.Id, 2, f.Owner.Id, default);
        Assert.Contains(changes.Changes, c => c.Field == "title" && c.After!.GetValue<string>() == update.Title);
        Assert.Equal(2, (await hub.VersionsAsync(f.Project.Id, f.Other.Id, 1, 20, default)).TotalVersions);
        Assert.Contains(changes.Changes, c => c.Field == "description" && c.After!.GetValue<string>() == "A revised project description");
        f.Db.ChangeTracker.Clear();
        var assignment = await new AssignmentService(f.Db).GetDetailAsync(data.Assignment, data.Staff.AccountId);
        Assert.Equal(detail.Project.Title, assignment.Project.Title);
        Assert.Equal(detail.ProjectSnapshotCapturedAt, assignment.ProjectSnapshotCapturedAt);
        Assert.Equal(detail.Project.Title, (await f.Service.GetDetailAsync(data.Case, f.Owner.Id)).Project.Title);
    }

    [Theory]
    [InlineData(ProjectVerificationStatus.Verified)]
    [InlineData(ProjectVerificationStatus.Failed)]
    public async Task FinalAssessmentSealsVersionAndAllSubsequentEditsUseOneNewVersion(ProjectVerificationStatus outcome)
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment, outcome));
        var original = await f.Db.ProjectVersions.AsNoTracking().SingleAsync();
        var originalCase = (await f.Db.ProjectVerifications.AsNoTracking().SingleAsync()).ProjectSnapshotJson;
        var hub = new ProjectHubService(f.Db);
        var first = await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Title = "Revised title" }, default);
        Assert.Equal(2, first.Version);
        var newId = (await hub.VersionDetailAsync(f.Project.Id, 2, f.Owner.Id, default)).ProjectVersionId;
        var edited = await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new()
        {
            Description = "Revised introduction", Technologies = ["Docker", "C#"],
            Details = first.Details with { Description = "Revised implementation", Features = ["Search"] }
        }, default);
        Assert.Equal(2, edited.Version);
        foreach (var (kind, type, name) in new[] { ("documents", "document", "spec.pdf"), ("media", "image", "demo.png"), ("media", "video", "demo.mp4") })
        {
            var url = "https://files.test/" + name;
            f.Db.UploadedFiles.Add(new() { OwnerAccountId = f.Owner.Id, Url = url, PublicId = name,
                FileName = name, Format = type, ResourceType = type == "document" ? "raw" : type, SizeBytes = 100 });
            await f.Db.SaveChangesAsync();
            var resource = new HubFile(url, name, type);
            Assert.Equal(2, (await hub.AddResourceAsync(f.Project.Id, f.Owner.Id, kind, resource, default)).Version);
            Assert.Equal(2, (await hub.AddResourceAsync(f.Project.Id, f.Owner.Id, kind, resource, default)).Version);
        }
        var latest = await hub.VersionDetailAsync(f.Project.Id, 2, f.Owner.Id, default);
        Assert.Equal(newId, latest.ProjectVersionId);
        Assert.Equal("Revised title", latest.Project.Title);
        Assert.Equal("Revised introduction", latest.Project.Description);
        Assert.Equal("Revised implementation", latest.Project.Details!.Description);
        Assert.Single(latest.Project.Details.Documents);
        Assert.Equal(2, latest.Project.Details.Media.Length);
        Assert.Equal(2, await f.Db.ProjectVersions.CountAsync());
        Assert.Equal(original.SnapshotJson, (await f.Db.ProjectVersions.AsNoTracking().SingleAsync(v => v.Id == original.Id)).SnapshotJson);
        Assert.Equal(originalCase, (await f.Db.ProjectVerifications.AsNoTracking().SingleAsync(v => v.Id == data.Case)).ProjectSnapshotJson);
        var next = await f.CreateVerificationAsync();
        Assert.Equal(2, next.Verification.ProjectVersion);
        Assert.Equal("Revised implementation", next.Project.Details!.Description);
        Assert.Single(next.Project.Details.Documents);
        Assert.Equal(2, next.Project.Details.Media.Length);
        Assert.Equal("PROJECT_VERIFICATION_IN_PROGRESS", (await Assert.ThrowsAsync<ProjectException>(() =>
            hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Title = "Blocked edit" }, default))).Code);
    }

    [Fact]
    public async Task UnassessedAndCancelledVersionsRemainEditableWithoutIncrementing()
    {
        await using var f = await Fixture.CreateAsync();
        var hub = new ProjectHubService(f.Db);
        Assert.Equal(1, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Title = "First edit" }, default)).Version);
        var id = (await hub.VersionDetailAsync(f.Project.Id, 1, f.Owner.Id, default)).ProjectVersionId;
        Assert.Equal(1, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Description = "Second edit" }, default)).Version);
        var first = await f.CreateVerificationAsync();
        Assert.Equal(1, first.Verification.ProjectVersion);
        Assert.Equal("Second edit", first.Project.Description);
        await f.Service.CancelAsync(first.Verification.Id, f.Owner.Id, new("Change project details"));
        Assert.Equal(1, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new() { Title = "After cancellation" }, default)).Version);
        var next = await f.CreateVerificationAsync();
        Assert.Equal(1, next.Verification.ProjectVersion);
        Assert.Equal("After cancellation", next.Project.Title);
        var version = await hub.VersionDetailAsync(f.Project.Id, 1, f.Owner.Id, default);
        Assert.Equal(id, version.ProjectVersionId);
        Assert.Single(await f.Db.ProjectVersions.ToListAsync());
        var previous = await f.Service.GetDetailAsync(first.Verification.Id, f.Owner.Id);
        Assert.Equal("First edit", previous.Project.Title);
    }

    [Fact]
    public async Task LegacyVerifiedProjectAdvancesOnFirstRealEditWithoutRelabelingOldResult()
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        var legacy = await f.Db.ProjectVerifications.SingleAsync(v => v.Id == data.Case);
        // Historical cases with an actual snapshot are linked to v1 by the migration.
        Assert.Equal(1, legacy.ProjectVersion);
        Assert.NotNull(legacy.ProjectVersionId);
        await f.Db.SaveChangesAsync();
        var hub = new ProjectHubService(f.Db);
        var initial = await hub.GetAsync(f.Project.Id, f.Owner.Id, default);
        Assert.Equal(1, initial.Version);
        Assert.Equal(1, initial.Verification!.ProjectVersion);
        Assert.Equal("Verified", initial.CurrentVersionVerificationStatus);
        var noChange = await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new UpdateHubProjectRequest { Title = initial.Title }, default);
        Assert.Equal(1, noChange.Version);
        var edited = await hub.UpdateAsync(f.Project.Id, f.Owner.Id, new UpdateHubProjectRequest { Title = "New version title" }, default);
        Assert.Equal(2, edited.Version);
        Assert.Equal("NotVerified", edited.CurrentVersionVerificationStatus);
        var history = await hub.VersionsAsync(f.Project.Id, f.Owner.Id, 1, 20, default);
        Assert.Equal(1, history.LatestVerifiedVersion);
        Assert.Equal("Verified", history.Items.Single(x => x.Version == 1).VerificationStatus);
        Assert.Equal("NotVerified", history.Items.Single(x => x.Version == 2).VerificationStatus);
        var detailed = await f.Service.GetDetailAsync(data.Case, f.Owner.Id);
        Assert.Equal(1, detailed.Verification.ProjectVersion);
        Assert.Equal(initial.Title, detailed.Project.Title);
    }

    [Fact]
    public async Task VersionComparisonDoesNotInventMissingHistoricalUpdateDates()
    {
        await using var f = await Fixture.CreateAsync();
        var project = await VerificationProjectVersions.Projects(f.Db).SingleAsync(p => p.Id == f.Project.Id);
        var json = await VerificationProjectVersions.CaptureAsync(f.Db, project, default);
        var snapshot = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        snapshot.Remove("UpdatedAt");
        var release = new ProjectVersion
        {
            ProjectId = project.Id, VersionNumber = 1, CreatedByUserId = f.Owner.Profile!.Id,
            CreatedAt = new DateTimeOffset(2026, 12, 20, 8, 30, 0, TimeSpan.Zero),
            SnapshotJson = snapshot.ToJsonString()
        };
        f.Db.ProjectVersions.Add(release);
        f.Project.Version = 2;
        var updatedAt = new DateTimeOffset(2026, 12, 28, 8, 30, 0, TimeSpan.Zero);
        f.Project.UpdatedAt = updatedAt;
        await f.Db.SaveChangesAsync();

        var hub = new ProjectHubService(f.Db);
        var comparison = await hub.VersionChangesAsync(f.Project.Id, 2, f.Owner.Id, default);
        Assert.True(comparison.ComparisonAvailable);
        Assert.Null(comparison.PreviousUpdatedAt);
        Assert.Equal(release.CreatedAt, comparison.PreviousCapturedAt);
        Assert.Equal(updatedAt, comparison.CurrentUpdatedAt);
        Assert.Null(comparison.CapturedAt); // live content, not a captured release

        f.Project.Version = 3;
        await f.Db.SaveChangesAsync();
        comparison = await hub.VersionChangesAsync(f.Project.Id, 3, f.Owner.Id, default);
        Assert.False(comparison.ComparisonAvailable);
        Assert.Null(comparison.PreviousUpdatedAt);
        Assert.Null(comparison.PreviousCapturedAt);
        Assert.Equal(updatedAt, comparison.CurrentUpdatedAt);
    }
}
