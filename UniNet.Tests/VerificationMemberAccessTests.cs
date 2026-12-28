using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.DTOs.Projects;
using UniNet.Application.Services;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using Xunit;

namespace UniNet.Tests;

public sealed partial class ProjectVerificationTests
{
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
        Assert.Equal(3, (await hub.UpdateAsync(f.Project.Id, f.Owner.Id,
            new UpdateHubProjectRequest { Description = "A revised project description" }, default)).Version);
        var history = await hub.VersionsAsync(f.Project.Id, f.Owner.Id, 1, 20, default);
        Assert.Equal(new[] { 3, 2, 1 }, history.Items.Select(v => v.Version));
        Assert.Equal("NotVerified", history.Items[0].VerificationStatus);
        var changes = await hub.VersionChangesAsync(f.Project.Id, 2, f.Owner.Id, default);
        Assert.Contains(changes.Changes, c => c.Field == "title" && c.After!.GetValue<string>() == update.Title);
        Assert.Equal(3, (await hub.VersionsAsync(f.Project.Id, f.Other.Id, 1, 20, default)).TotalVersions);
        f.Db.ChangeTracker.Clear();
        var assignment = await new AssignmentService(f.Db).GetDetailAsync(data.Assignment, data.Staff.AccountId);
        Assert.Equal(detail.Project.Title, assignment.Project.Title);
        Assert.Equal(detail.ProjectSnapshotCapturedAt, assignment.ProjectSnapshotCapturedAt);
        Assert.Equal(detail.Project.Title, (await f.Service.GetDetailAsync(data.Case, f.Owner.Id)).Project.Title);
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
