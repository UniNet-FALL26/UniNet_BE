using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using UniNet.Application;
using UniNet.Application.DTOs.Projects;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class ProjectHubTests
{
    [Fact]
    public async Task CompletedProjectCanEditDetailsAndAppendDemoAcrossSeparateRequests()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        p = await f.Service.CompleteAsync(p.Id, f.Owner.Id, default);
        var release = await f.Db.ProjectVersions.AsNoTracking().SingleAsync(v => v.ProjectId == p.Id);
        var image = new UploadedFile { OwnerAccountId = f.Owner.Id, Url = "https://files.test/demo.png",
            PublicId = "demo-image", FileName = "demo.png", Format = "png", ResourceType = "image", SizeBytes = 100 };
        var video = new UploadedFile { OwnerAccountId = f.Owner.Id, Url = "https://files.test/demo.mp4",
            PublicId = "demo-video", FileName = "demo.mp4", Format = "mp4", ResourceType = "video", SizeBytes = 100 };
        f.Db.UploadedFiles.AddRange(image, video);
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        p = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Details = p.Details with { Description = "Detailed implementation" } }, default);
        Assert.Equal(1, p.Version);
        f.Db.ChangeTracker.Clear();
        p = await f.Service.AddResourceAsync(p.Id, f.Owner.Id, "media", new(image.Url, image.FileName, "image"), default);
        Assert.Equal(1, p.Version);
        f.Db.ChangeTracker.Clear();
        p = await f.Service.AddResourceAsync(p.Id, f.Owner.Id, "media", new(video.Url, video.FileName, "video"), default);
        Assert.Equal(1, p.Version);
        f.Db.ChangeTracker.Clear();
        var detail = await f.Service.VersionDetailAsync(p.Id, 1, f.Owner.Id, default);
        Assert.Equal(release.Id, detail.ProjectVersionId);
        Assert.Equal("Detailed implementation", detail.Project.Details!.Description);
        Assert.Equal(2, detail.Project.Details.Media.Length);
        Assert.Single(await f.Db.ProjectVersions.ToListAsync());
    }

    [Fact]
    public async Task LegacyNullDemoEntriesDoNotBreakProjectReadOrResourceAppend()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var details = await f.Db.ProjectDetails.SingleAsync(d => d.ProjectId == p.Id);
        details.Media = "[null,{\"name\":\"Missing URL\",\"type\":\"image\"}]";
        var upload = new UploadedFile { OwnerAccountId = f.Owner.Id, Url = "https://files.test/demo.png",
            PublicId = "demo-image", FileName = "demo.png", Format = "png", ResourceType = "image", SizeBytes = 100 };
        f.Db.UploadedFiles.Add(upload);
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        Assert.Empty((await f.Service.GetAsync(p.Id, f.Owner.Id, default)).Details.Media);
        var updated = await f.Service.AddResourceAsync(p.Id, f.Owner.Id, "media", new(upload.Url, upload.FileName, "image"), default);
        Assert.Equal(upload.Url, Assert.Single(updated.Details.Media).Url);
    }

    [Theory]
    [InlineData(ProjectMemberStatus.Left)]
    [InlineData(ProjectMemberStatus.Kicked)]
    public async Task HiddenProjectRemainsVisibleToOwnerAndActiveMembersOnly(ProjectMemberStatus formerStatus)
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        // Keep an open recruitment intentionally: Hidden must override it in discovery.
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "dev", Name = "Developer", Quantity = 2 }] }, default);
        f.Db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = p.Id, UserId = f.Other.Profile!.Id,
                Role = "Developer", Status = ProjectMemberStatus.Active },
            new ProjectMember { ProjectId = p.Id, UserId = f.Third.Profile!.Id,
                Role = "Developer", Status = formerStatus, LeftAt = DateTimeOffset.UtcNow });
        var entity = await f.Db.Projects.SingleAsync(x => x.Id == p.Id);
        entity.Status = ProjectStatus.Hidden;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var legacy = new ProjectService(f.Db, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var members = new ProjectMemberService(f.Db);
        foreach (var actor in new[] { f.Owner, f.Other })
        {
            Assert.Equal(p.Id, Assert.Single((await f.Service.MineAsync(actor.Id, 1, 10, null, default)).Items).Id);
            var detail = await f.Service.GetAsync(p.Id, actor.Id, default);
            Assert.Equal((short)ProjectStatus.Hidden, detail.Status);
            Assert.Equal(actor.Id == f.Owner.Id, detail.IsOwner);
            Assert.Equal(p.Id, (await legacy.GetProjectDetailsAsync(p.Id, actor.Id, default)).Id);
            Assert.Equal(p.Id, Assert.Single((await legacy.ListUserProjectsAsync(actor.Id)).projects).Id);
            Assert.Equal(p.Id, Assert.Single((await legacy.GetProjectsByStatusAsync(actor.Id, ProjectStatus.Hidden)).Projects).Id);
            Assert.Equal(2, (await members.GetProjectMembersAsync(p.Id, default, actor.Id)).Members.Count);
            if (actor.Id == f.Owner.Id)
            {
                var edited = await f.Service.UpdateAsync(p.Id, actor.Id, new() { Title = "Edited while hidden" }, default);
                Assert.Equal("Edited while hidden", edited.Title);
                Assert.Equal((short)ProjectStatus.Hidden, edited.Status);
            }
            else
            {
                var blocked = await Assert.ThrowsAsync<ProjectException>(() =>
                    f.Service.UpdateAsync(p.Id, actor.Id, new() { Title = "Not allowed" }, default));
                Assert.Equal("FORBIDDEN", blocked.Code);
            }
            Assert.Empty((await f.Service.DiscoverAsync(actor.Id, 1, 10, null, default)).Items);
        }

        Assert.Empty((await f.Service.MineAsync(f.Third.Id, 1, 10, null, default)).Items);
        Assert.Empty((await legacy.ListUserProjectsAsync(f.Third.Id)).projects);
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.GetAsync(p.Id, f.Third.Id, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectException>(() =>
            legacy.GetProjectDetailsAsync(p.Id, f.Third.Id, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectMemberException>(() =>
            members.GetProjectMembersAsync(p.Id, default, f.Third.Id))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectMemberException>(() =>
            members.GetProjectMembersAsync(p.Id, default))).Status);
        f.Db.ChangeTracker.Clear();
        var partner = await f.Db.Accounts.SingleAsync(a => a.Id == f.Third.Id);
        partner.Role = AccountRole.Partner;
        await f.Db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.GetAsync(p.Id, partner.Id, default))).Status);
    }

    [Fact]
    public async Task HiddenProjectOwnerCanEditContentButCannotRestoreOrRecruit()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var entity = await f.Db.Projects.SingleAsync(p => p.Id == project.Id);
        entity.Status = ProjectStatus.Hidden;
        f.Db.ProjectMembers.Add(new() { ProjectId = project.Id, UserId = f.Other.Profile!.Id,
            Role = "Developer", Status = ProjectMemberStatus.Active });
        f.Db.UploadedFiles.Add(new() { OwnerAccountId = f.Owner.Id, Url = "https://files.test/hidden.pdf",
            PublicId = "hidden", FileName = "hidden.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 1024 });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var edited = await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() { Status = (short)ProjectStatus.Hidden,
            Description = "Corrected description", Details = project.Details with { Description = "Updated details" } }, default);
        Assert.Equal("Corrected description", edited.Description);
        Assert.Equal("Updated details", edited.Details.Description);
        Assert.Equal((short)ProjectStatus.Hidden, edited.Status);
        var file = new HubFile("https://files.test/hidden.pdf", "File", "document");
        Assert.Equal(403, (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.AddResourceAsync(project.Id, f.Other.Id, "documents", file, default))).Status);
        Assert.Single((await f.Service.AddResourceAsync(project.Id, f.Owner.Id, "documents", file, default)).Details.Documents);
        var specialization = new SpecializationService(f.Db);
        var chosen = (await specialization.ListAsync()).First();
        Assert.Equal(403, (await Assert.ThrowsAsync<ProjectException>(() =>
            specialization.SetProjectAsync(f.Other.Id, project.Id, new(chosen.Id), default))).Status);
        await specialization.SetProjectAsync(f.Owner.Id, project.Id, new(chosen.Id), default);

        foreach (var status in new[] { ProjectStatus.Active, ProjectStatus.Pending, ProjectStatus.Completed })
            Assert.Equal("PROJECT_HIDDEN", (await Assert.ThrowsAsync<ProjectException>(() =>
                f.Service.UpdateAsync(project.Id, f.Owner.Id, new() { Status = (short)status }, default))).Code);
        Assert.Equal("PROJECT_HIDDEN", (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.CompleteAsync(project.Id, f.Owner.Id, default))).Code);
        Assert.Equal("PROJECT_HIDDEN", (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.RecruitmentAsync(project.Id, f.Owner.Id, new() { Status = 1,
                Positions = [new() { Id = "dev", Name = "Developer", Quantity = 1 }] }, default))).Code);
        var legacy = new ProjectService(f.Db, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await legacy.UpdateProjectAsync(project.Id, f.Owner.Id, new(Title: "Legacy edit"), default);
        f.Db.ChangeTracker.Clear();
        var stored = await f.Db.Projects.SingleAsync(p => p.Id == project.Id);
        Assert.Equal("Legacy edit", stored.Title);
        Assert.Equal(ProjectStatus.Hidden, stored.Status);
        Assert.Empty((await f.Service.DiscoverAsync(f.Other.Id, 1, 10, null, default)).Items);
        Assert.Equal(403, (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.DeleteAsync(project.Id, f.Other.Id, default))).Status);
        Assert.Equal("PROJECT_HAS_MEMBERS", (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.DeleteAsync(project.Id, f.Owner.Id, default))).Code);
        var admin = await f.Db.Accounts.SingleAsync(a => a.Id == f.Third.Id);
        admin.Role = AccountRole.Admin;
        await f.Db.SaveChangesAsync();
        Assert.Equal(403, (await Assert.ThrowsAsync<ProjectException>(() =>
            specialization.SetProjectAsync(admin.Id, project.Id, new(chosen.Id), default))).Status);
    }

    [Fact]
    public async Task HiddenProjectWithoutProtectedHistoryCanOnlyBeDeletedByCreator()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var entity = await f.Db.Projects.SingleAsync(p => p.Id == project.Id);
        entity.Status = ProjectStatus.Hidden;
        await f.Db.SaveChangesAsync();
        Assert.Equal(403, (await Assert.ThrowsAsync<ProjectException>(() =>
            f.Service.DeleteAsync(project.Id, f.Other.Id, default))).Status);
        await f.Service.DeleteAsync(project.Id, f.Owner.Id, default);
        Assert.False(await f.Db.Projects.AnyAsync(p => p.Id == project.Id));
    }

    [Theory]
    [InlineData("Thư viện tác phẩm")]
    [InlineData("thu vien tac pham")]
    [InlineData("THU VIEN TAC PHAM")]
    [InlineData("thư vien tác pham")]
    [InlineData("thu\u031b vie\u0323n ta\u0301c pha\u0309m")]
    [InlineData("  thu vien tac pham  ")]
    [InlineData("dong doi")]
    [InlineData("ĐỒNG ĐỘI")]
    [InlineData("c++ [web].*")]
    public async Task RecruitmentSearchIgnoresVietnameseAccents(string search)
    {
        await using var f = await Fixture.Create();
        var project = await f.CreateActive(new() { Title = "Thư viện tác phẩm",
            Description = "Tìm đồng đội C++ [web].*" });
        await f.Service.RecruitmentAsync(project.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "dev", Name = "Developer", Quantity = 1 }] }, default);
        var second = await f.CreateActive(new() { Title = "Cộng tác",
            Description = "THU VIEN TAC PHAM: TIM DONG DOI C++ [web].*" });
        await f.Service.RecruitmentAsync(second.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "dev", Name = "Developer", Quantity = 1 }] }, default);
        await f.Internal(); // Non-recruiting projects must not enter discovery results.

        var result = await f.Service.DiscoverAsync(f.Other.Id, 1, 1, search, default);
        Assert.Equal(2, result.Total);
        var next = await f.Service.DiscoverAsync(f.Other.Id, 2, 1, search, default);
        Assert.Equal(2, next.Total);
        Assert.Equal(new[] { project.Id, second.Id }.Order(),
            new[] { Assert.Single(result.Items).Id, Assert.Single(next.Items).Id }.Order());
        Assert.Empty((await f.Service.DiscoverAsync(f.Other.Id, 3, 1, search, default)).Items);
        Assert.Empty((await f.Service.DiscoverAsync(f.Other.Id, 1, 12, "khong ton tai", default)).Items);
        Assert.Empty((await f.Service.DiscoverAsync(f.Other.Id, 1, 12, "[web]+", default)).Items);
    }

    [Theory]
    [InlineData(false, false, ProjectMemberStatus.Left)]
    [InlineData(false, true, ProjectMemberStatus.Kicked)]
    [InlineData(true, false, ProjectMemberStatus.Left)]
    [InlineData(true, true, ProjectMemberStatus.Kicked)]
    public async Task HubRejectsLeavingAndKicking(bool completed, bool asOwner, ProjectMemberStatus status)
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var member = new ProjectMember
        {
            ProjectId = project.Id, UserId = f.Other.Profile!.Id,
            Role = "Developer", Status = ProjectMemberStatus.Active
        };
        f.Db.ProjectMembers.Add(member);
        await f.Db.SaveChangesAsync();
        if (completed)
            await f.Service.CompleteAsync(project.Id, f.Owner.Id, default);

        var error = await Assert.ThrowsAsync<ProjectException>(() => f.Service.MemberAsync(
            project.Id, member.UserId, asOwner ? f.Owner.Id : f.Other.Id, new(Status: (short)status), default));

        Assert.Equal("PROJECT_HUB_MEMBER_REMOVAL_DISABLED", error.Code);
        await f.Db.Entry(member).ReloadAsync();
        Assert.Equal(ProjectMemberStatus.Active, member.Status);
        Assert.Null(member.LeftAt);
    }

    [Theory]
    [InlineData("accept", "đã được chấp nhận")]
    [InlineData("reject", "đã bị từ chối")]
    [InlineData("cancel", "đã được hủy")]
    public async Task RequestDecisionNotificationNamesTheActualOutcome(string decision, string outcome)
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        await f.Service.RecruitmentAsync(project.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "developer", Name = "Developer", Quantity = 1 }] }, default);
        var request = await f.Service.RequestAsync(project.Id, f.Other.Id, new() { PositionId = "developer" }, default);
        await f.Service.DecideAsync(request.Id, decision == "cancel" ? f.Other.Id : f.Owner.Id, new(decision), default);
        var notification = await f.Db.Set<VerificationNotification>().SingleAsync(n => n.Type == "project.join-request.reviewed");
        Assert.Equal($"Yêu cầu tham gia dự án {project.Title} {outcome}.", notification.Message);
        Assert.DoesNotContain("vừa được xử lý", notification.Message);
        Assert.Equal(decision == "cancel" ? f.Owner.Id : f.Other.Id, notification.RecipientUserId);
    }

    [Fact]
    public async Task DocumentMetadataIsRecoveredFromRegistryAndSurvivesRename()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var uploadedAt = DateTimeOffset.Parse("2026-11-17T09:04:00Z");
        var upload = new UploadedFile { OwnerAccountId = f.Other.Id, Url = "https://files.test/original.docx",
            PublicId = "original.docx", FileName = "original.docx", Format = "docx", ResourceType = "raw",
            SizeBytes = 2516582, CreatedAt = uploadedAt };
        f.Db.UploadedFiles.Add(upload); await f.Db.SaveChangesAsync();
        var result = await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() {
            Details = project.Details with { Documents = [new(upload.Url, "Original.docx", "document")] }
        }, default);
        var file = Assert.Single(result.Details.Documents);
        Assert.Equal(upload.SizeBytes, file.SizeBytes); Assert.Equal(uploadedAt, file.UploadedAt);
        Assert.Equal(f.Other.Profile!.Id, file.UploadedBy!.Id); Assert.Equal("Other", file.UploadedBy.FullName);
        result = await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() {
            Details = result.Details with { Documents = [file with { Name = "Renamed.docx" }] }
        }, default);
        f.Db.ChangeTracker.Clear();
        var reloaded = Assert.Single((await f.Service.GetAsync(project.Id, f.Owner.Id, default)).Details.Documents);
        Assert.Equal("Renamed.docx", reloaded.Name); Assert.Equal(upload.SizeBytes, reloaded.SizeBytes);
        Assert.Equal(uploadedAt, reloaded.UploadedAt); Assert.Equal(f.Other.Profile.Id, reloaded.UploadedBy!.Id);
        var listed = Assert.Single((await f.Service.MineAsync(f.Owner.Id, 1, 10, null, default)).Items);
        Assert.Equal(upload.SizeBytes, Assert.Single(listed.Details.Documents).SizeBytes);
    }

    [Fact]
    public async Task ClientCannotForgeDocumentUploadMetadata()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var upload = new UploadedFile { OwnerAccountId = f.Other.Id, Url = "https://files.test/trusted.pdf",
            PublicId = "trusted.pdf", FileName = "trusted.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 1024 };
        f.Db.UploadedFiles.Add(upload); await f.Db.SaveChangesAsync();
        var fake = new HubFile(upload.Url, "trusted.pdf", "document", 1, DateTimeOffset.MinValue,
            new(f.Owner.Profile!.Id, "Fake uploader", null));
        var result = await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() {
            Details = project.Details with { Documents = [fake, fake with { Url = "https://files.test/unknown.pdf" }] }
        }, default);
        Assert.Equal(1024, result.Details.Documents[0].SizeBytes);
        Assert.Equal(upload.CreatedAt, result.Details.Documents[0].UploadedAt);
        Assert.Equal(f.Other.Profile!.Id, result.Details.Documents[0].UploadedBy!.Id);
        Assert.Null(result.Details.Documents[1].SizeBytes); Assert.Null(result.Details.Documents[1].UploadedAt);
        Assert.Null(result.Details.Documents[1].UploadedBy);
    }

    [Fact]
    public async Task NewProjectTimelineIgnoresClientDatesBeforeCompletion()
    {
        await using var f = await Fixture.Create();
        var p = await f.CreateActive(new() { Title = "Timeline", Description = "Dates" });
        var start = DateOnly.FromDateTime(p.CreatedAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
        Assert.Equal(start, p.Details.StartDate); Assert.True(p.Details.StartDateIsCreationDate);
        Assert.Null(p.Details.ActualEndDate);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.UpdateAsync(p.Id, f.Other.Id,
            new() { Timeline = new(start, null) }, default));
        var revisedStart = start.AddYears(-2);
        var saved = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() {
            Timeline = new(revisedStart, start),
            Details = p.Details with { StartDate = revisedStart, ActualEndDate = start,
                StartDateIsCreationDate = false, CompletedAt = DateTimeOffset.UtcNow, Description = "Edited" }
        }, default);
        Assert.Equal(start, saved.Details.StartDate);
        Assert.Null(saved.Details.ActualEndDate); Assert.Equal(1, saved.Status);
        Assert.Null(saved.Details.CompletedAt);
        Assert.Equal("Edited", saved.Details.Description);
        Assert.Null((await f.Db.Projects.SingleAsync()).CompletedAt);
        f.Db.ChangeTracker.Clear();
        var reloaded = await f.Service.GetAsync(p.Id, f.Owner.Id, default);
        Assert.Null(reloaded.Details.ActualEndDate);
        Assert.Equal(start, reloaded.Details.StartDate);
        var stored = await f.Db.ProjectDetails.SingleAsync();
        Assert.Equal(start, stored.StartDate);
        Assert.Null(stored.ActualEndDate);
        Assert.True(stored.StartDateIsCreationDate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletedProjectIgnoresClientDateChanges(bool throughDetails)
    {
        await using var f = await Fixture.Create();
        var created = await f.Internal();
        var completed = await f.Service.CompleteAsync(created.Id, f.Owner.Id, default);
        var earlierStart = completed.Details.StartDate!.Value.AddYears(-3);
        var update = throughDetails
            ? new UpdateHubProjectRequest { Details = completed.Details with { StartDate = earlierStart,
                ActualEndDate = earlierStart, CompletedAt = DateTimeOffset.UtcNow.AddYears(-3) } }
            : new UpdateHubProjectRequest { Timeline = new(earlierStart, earlierStart) };
        var saved = await f.Service.UpdateAsync(created.Id, f.Owner.Id, update, default);
        Assert.Equal(completed.Details.StartDate, saved.Details.StartDate);
        Assert.Equal(completed.Details.ActualEndDate, saved.Details.ActualEndDate);
        Assert.Equal(completed.Details.CompletedAt, saved.Details.CompletedAt);
        var repeated = await f.Service.CompleteAsync(created.Id, f.Owner.Id, default);
        Assert.Equal(completed.Details.CompletedAt, repeated.Details.CompletedAt);
        Assert.Equal(completed.Details.ActualEndDate, repeated.Details.ActualEndDate);
    }

    [Fact]
    public async Task ExistingProjectsWithoutDetailsUseLifecycleDates()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var stored = await f.Db.Projects.Include(p => p.Details).SingleAsync();
        if (stored.Details != null) f.Db.ProjectDetails.Remove(stored.Details);
        stored.Details = null; await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var legacy = await f.Service.GetAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(DateOnly.FromDateTime(legacy.CreatedAt.ToOffset(TimeSpan.FromHours(7)).DateTime), legacy.Details.StartDate);
        Assert.Null(legacy.Details.ActualEndDate); Assert.True(legacy.Details.StartDateIsCreationDate);
        var start = new DateOnly(2020, 1, 1); var actual = start.AddMonths(3);
        var saved = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Timeline = new(start, actual) }, default);
        Assert.Equal(legacy.Details.StartDate, saved.Details.StartDate); Assert.Null(saved.Details.ActualEndDate);
        saved = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Title = "Changed" }, default);
        Assert.Null(saved.Details.ActualEndDate);
        saved = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Timeline = new(null, null) }, default);
        Assert.Equal(legacy.Details.StartDate, saved.Details.StartDate); Assert.Null(saved.Details.ActualEndDate);
    }

    [Fact]
    public async Task LegacyManualDatesCannotPreventCompletion()
    {
        await using var f = await Fixture.Create();
        var created = await f.Internal();
        var detail = await f.Db.ProjectDetails.SingleAsync();
        detail.StartDate = created.Details.StartDate!.Value.AddDays(10);
        detail.ActualEndDate = detail.StartDate.Value.AddDays(10);
        detail.StartDateIsCreationDate = false;
        await f.Db.SaveChangesAsync();
        var completed = await f.Service.CompleteAsync(created.Id, f.Owner.Id, default);
        f.Db.ChangeTracker.Clear();
        var reloaded = await f.Service.GetAsync(created.Id, f.Owner.Id, default);
        Assert.Equal((short)ProjectStatus.Completed, reloaded.Status);
        Assert.Equal(created.Details.StartDate, reloaded.Details.StartDate);
        Assert.Equal(DateOnly.FromDateTime(completed.Details.CompletedAt!.Value.ToOffset(TimeSpan.FromHours(7)).DateTime),
            reloaded.Details.ActualEndDate);
    }

    [Fact]
    public async Task ProjectContractsDoNotExposePlannedEndDates()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        Assert.Null(typeof(CreateHubProjectRequest).GetProperty("ExpectedEndDate"));
        Assert.Null(typeof(HubTimeline).GetProperty("ExpectedEndDate"));
        Assert.Null(typeof(HubDetails).GetProperty("EndDate"));
        Assert.Null(project.Details.ActualEndDate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletionAlwaysStampsEndDateRegardlessOfLegacyFlag(bool automatic)
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        (await f.Db.ProjectDetails.SingleAsync()).StartDateIsCreationDate = automatic;
        await f.Db.SaveChangesAsync();
        var completed = await f.Service.CompleteAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(DateOnly.FromDateTime(completed.Details.CompletedAt!.Value.ToOffset(TimeSpan.FromHours(7)).DateTime),
            completed.Details.ActualEndDate);
        Assert.NotNull(completed.Details.CompletedAt);
    }

    [Fact]
    public async Task CompletingThroughPatchIgnoresSuppliedDatesAndCapturesSystemTimeline()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var stored = await f.Db.Projects.SingleAsync();
        // UTC evening belongs to the next calendar day in Vietnam.
        stored.CreatedAt = new DateTimeOffset(2025, 1, 1, 18, 30, 0, TimeSpan.Zero);
        await f.Db.SaveChangesAsync();
        var completed = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new()
        {
            Status = (short)ProjectStatus.Completed,
            Timeline = new(new(2020, 1, 1), new(2020, 1, 2)),
            Details = p.Details with { StartDate = new(2020, 1, 1), ActualEndDate = new(2020, 1, 2) }
        }, default);
        Assert.Equal(new DateOnly(2025, 1, 2), completed.Details.StartDate);
        Assert.Equal(DateOnly.FromDateTime(completed.Details.CompletedAt!.Value.ToOffset(TimeSpan.FromHours(7)).DateTime),
            completed.Details.ActualEndDate);
        var version = await f.Service.VersionDetailAsync(p.Id, completed.Version, f.Owner.Id, default);
        Assert.Equal(completed.Details.StartDate, version.Project.Details!.StartDate);
        Assert.Equal(completed.Details.ActualEndDate, version.Project.Details.ActualEndDate);
        var ignored = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Timeline = new(null, null) }, default);
        Assert.Equal(completed.Version, ignored.Version);
        Assert.Equal(completed.Details.ActualEndDate, ignored.Details.ActualEndDate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CreationStartsActiveAtVersionOneWithoutModerationRegardlessOfRequestedStatus(short requestedStatus)
    {
        await using var f = await Fixture.Create();
        var result = await f.Service.CreateAsync(f.Owner.Id,
            new() { Title = "New project", Description = "Initial status", Status = requestedStatus }, default);
        Assert.Equal((short)ProjectStatus.Active, result.Status);
        Assert.Equal(1, result.Version);
        Assert.Equal("NotVerified", result.CurrentVersionVerificationStatus);
        Assert.Null(result.Details.CompletedAt);
        var stored = await f.Db.Projects.SingleAsync();
        Assert.Equal(ProjectStatus.Active, stored.Status);
        Assert.Equal(1, stored.Version);
        Assert.Null(stored.CompletedAt);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task CompletedExistingProjectCanInviteFriendsWithoutReopening(short status, bool allowed)
    {
        await using var f = await Fixture.Create();
        var p = await f.Service.CreateAsync(f.Owner.Id, new() { Title = "Existing project", Description = "Completed work", Status = 2 }, default);
        (await f.Db.Projects.SingleAsync()).Status = (ProjectStatus)status;
        await f.Db.SaveChangesAsync(); await f.Befriend(f.Other);
        Task<HubRequest> Send() => f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, Role = "Backend developer" }, default);
        if (!allowed) { await Assert.ThrowsAsync<ProjectException>(() => Send()); return; }
        var invite = await Send();
        Assert.False(await f.Db.ProjectMembers.AnyAsync(m => m.UserId == f.Other.Profile!.Id));
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.DecideAsync(invite.Id, f.Owner.Id, new("accept"), default));
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.RequestAsync(p.Id, f.Third.Id, new() { PositionId = "backend" }, default));
        await f.Service.DecideAsync(invite.Id, f.Other.Id, new("accept"), default);
        var member = await f.Db.ProjectMembers.SingleAsync(m => m.UserId == f.Other.Profile!.Id);
        Assert.Equal("Backend developer", member.Role); Assert.Equal(invite.Id, member.JoinRequestId);
        var saved = await f.Service.GetAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(2, saved.Status);
        Assert.Equal(p.Details.CompletedAt, saved.Details.CompletedAt); Assert.Null(saved.Recruitment);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletingExistingProjectPreservesFriendInvitation(bool patch)
    {
        await using var f = await Fixture.Create();
        var p = await f.CreateActive(new() { Title = "Existing", Description = "External" });
        await f.Befriend(f.Other);
        var invite = await f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, Role = "Designer" }, default);
        if (patch) await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Status = 2 }, default);
        else await f.Service.CompleteAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(ProjectJoinRequestStatus.Pending, (await f.Db.ProjectJoinRequests.SingleAsync()).Status);
        await f.Service.DecideAsync(invite.Id, f.Other.Id, new("accept"), default);
    }

    [Fact]
    public async Task NewProjectsStartActiveWithOwnerAndWithoutRecruitment()
    {
        await using var f = await Fixture.Create();
        var result = await f.Service.CreateAsync(f.Owner.Id, new() { Title = "Game 2D", Description = "A real personal game", Technologies = ["Unity", "C#"] }, default);
        Assert.Equal((short)ProjectStatus.Active, result.Status);
        Assert.Null(result.Recruitment);
        Assert.Equal("Leader", Assert.Single(result.Members).Role);
        Assert.Null(result.ChatRoomId);
        Assert.Empty(await f.Db.ProjectModerations.ToListAsync());
        Assert.Empty(await f.Db.ProjectVerifications.ToListAsync());
        Assert.Empty(await f.Db.ContributionCycles.ToListAsync());
        Assert.Equal(["Unity", "C#"], result.Technologies);
    }

    [Fact]
    public async Task LegacyPrivateProjectsAreReadableWithoutGrantingMembershipOrEditRights()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        Assert.True(project.IsOwner);
        Assert.Equal("Leader", Assert.Single(project.Members).Role);
        (await f.Db.Projects.SingleAsync()).Visibility = ProjectVisibility.Private;
        await f.Db.SaveChangesAsync();
        var viewed = await f.Service.GetAsync(project.Id, f.Other.Id, default);
        Assert.False(viewed.IsOwner);
        Assert.False(viewed.IsMember);
        Assert.Empty((await f.Service.MineAsync(f.Other.Id, 1, 12, null, default)).Items);
        var forbidden = await Assert.ThrowsAsync<ProjectException>(() => f.Service.UpdateAsync(project.Id, f.Other.Id,
            new() { Title = "Hijack" }, default));
        Assert.Equal(403, forbidden.Status);
    }

    [Fact]
    public async Task ProjectEditsRefreshRecentUpdateAndReadsPreserveIt()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var previous = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        (await f.Db.Projects.SingleAsync()).UpdatedAt = previous;
        await f.Db.SaveChangesAsync();
        var saved = await f.Service.UpdateAsync(project.Id, f.Owner.Id,
            new() { Title = "Updated project" }, default);
        Assert.True(saved.UpdatedAt > previous);
        f.Db.ChangeTracker.Clear();
        var reloaded = await f.Service.GetAsync(project.Id, f.Owner.Id, default);
        Assert.Equal(saved.UpdatedAt, reloaded.UpdatedAt);
        Assert.Equal("Updated project", reloaded.Title);
    }

    [Fact]
    public async Task OwnerCanPatchOnlyTheImageAndItPersistsWithoutChangingProjectContent()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        const string url = "https://res.cloudinary.com/test/image/upload/project.png";
        var denied = await Assert.ThrowsAsync<ProjectException>(() => f.Service.UpdateAsync(project.Id, f.Other.Id,
            new() { LogoUrl = url }, default));
        Assert.Equal(403, denied.Status);
        var saved = await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() { LogoUrl = url }, default);
        Assert.Equal(project.Title, saved.Title);
        Assert.Equal(project.Description, saved.Description);
        Assert.Equal(project.Status, saved.Status);
        f.Db.ChangeTracker.Clear();
        var reloaded = await f.Service.GetAsync(project.Id, f.Owner.Id, default);
        Assert.Equal(url, reloaded.LogoUrl);
    }

    [Fact]
    public async Task DetailsAndOwnReviewRoundTripAndDoNotLeakPrivateReview()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var updated = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Visibility = 1,
            Details = new() { Description = "Introduction", Features = ["Save game"],
                StartDate = p.Details.StartDate,
                Results = new() { Problem = "Learning is difficult", Objectives = ["Play to learn"] },
                Links = [new("GitHub", "https://github.com/example/game")] } }, default);
        Assert.Equal("Introduction", updated.Details.Description);
        Assert.Equal("Save game", Assert.Single(updated.Details.Features));
        await f.Service.ReviewAsync(p.Id, f.Owner.Id, new("Private difficulty", "Private lesson"), default);
        f.Db.ChangeTracker.Clear();
        Assert.Equal("Private lesson", (await f.Service.GetAsync(p.Id, f.Owner.Id, default)).MyReview!.LessonsLearned);
        Assert.Null((await f.Service.GetAsync(p.Id, f.Other.Id, default)).MyReview);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.ReviewAsync(p.Id, f.Other.Id, new("x", "y"), default));
    }

    [Fact]
    public async Task ExplicitRecruitmentCreatesCommunityAndAcceptedRequestHistoryIsPreserved()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var recruitment = new SaveHubRecruitmentRequest { Status = 1, Deadline = DateTimeOffset.UtcNow.AddDays(3),
            Positions = [new() { Id = "backend", Name = "Backend developer", Quantity = 1, Technologies = ["C#"] }] };
        var opened = await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, recruitment, default);
        Assert.Equal(1, opened.Visibility);
        Assert.Equal("backend", Assert.Single(opened.Recruitment!.Positions).Id);
        Assert.Single((await f.Service.DiscoverAsync(f.Other.Id, 1, 12, null, default)).Items);
        var request = await f.Service.RequestAsync(p.Id, f.Other.Id, new() { PositionId = "backend", Message = "I can help" }, default);
        var accepted = await f.Service.DecideAsync(request.Id, f.Owner.Id, new("accept"), default);
        Assert.Equal(1, accepted.Status);
        Assert.Equal(2, await f.Db.ProjectMembers.CountAsync());
        var member = await f.Db.ProjectMembers.SingleAsync(m => m.UserId == f.Other.Profile!.Id);
        Assert.Equal(request.Id, member.JoinRequestId);
        Assert.Equal("backend", member.PositionId);
        Assert.Equal(1, await f.Db.ProjectJoinRequests.CountAsync());
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.DecideAsync(request.Id, f.Owner.Id, new("accept"), default));
        var closed = await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, recruitment with { Status = 2 }, default);
        Assert.Empty((await f.Service.DiscoverAsync(f.Other.Id, 1, 12, null, default)).Items);
    }

    [Fact]
    public async Task InvitationCanOnlyBeAcceptedByRecipientAndCannotOverfillPosition()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        await f.Befriend(f.Other);
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "design", Name = "Designer", Quantity = 1 }] }, default);
        var invite = await f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, PositionId = "design" }, default);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.DecideAsync(invite.Id, f.Owner.Id, new("accept"), default));
        await f.Service.DecideAsync(invite.Id, f.Other.Id, new("accept"), default);
        var competing = await Assert.ThrowsAsync<ProjectException>(() => f.Service.RequestAsync(p.Id, f.Third.Id,
            new() { PositionId = "design" }, default));
        Assert.Equal("POSITION_FULL", competing.Code);
        Assert.Equal(2, await f.Db.ProjectMembers.CountAsync());
    }

    [Fact]
    public async Task FriendInvitationNeedsNoRecruitmentAndOnlyRecipientAcceptanceCreatesMembership()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        var denied = await Assert.ThrowsAsync<ProjectException>(() => f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, Role = "UX researcher" }, default));
        Assert.Equal("FRIENDSHIP_REQUIRED", denied.Code);
        await f.Befriend(f.Other);
        var invite = await f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, Role = " UX researcher " }, default);
        Assert.Null(invite.PositionId);
        Assert.Equal("UX researcher", invite.Role);
        Assert.Single(await f.Db.ProjectMembers.ToListAsync());
        Assert.Empty((await f.Service.MyRequestsAsync(f.Third.Id, default, p.Id)).Items);
        Assert.Single((await f.Service.MyRequestsAsync(f.Other.Id, default, p.Id)).Items);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.DecideAsync(invite.Id, f.Owner.Id, new("accept"), default));
        var apply = await Assert.ThrowsAsync<ProjectException>(() => f.Service.RequestAsync(p.Id, f.Third.Id,
            new() { PositionId = "anything" }, default));
        Assert.Equal("RECRUITMENT_CLOSED", apply.Code);
        (await f.Db.Friendships.SingleAsync()).Status = FriendshipStatus.Removed;
        await f.Db.SaveChangesAsync();
        await f.Service.DecideAsync(invite.Id, f.Other.Id, new("accept"), default);
        var member = await f.Db.ProjectMembers.SingleAsync(m => m.UserId == f.Other.Profile!.Id);
        Assert.Equal("UX researcher", member.Role);
        Assert.Null(member.PositionId);
    }

    [Fact]
    public async Task FriendInvitationsSurviveRecruitmentClosureDeadlineAndCompletion()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        await f.Befriend(f.Other);
        var recruitment = new SaveHubRecruitmentRequest { Status = 1, Deadline = DateTimeOffset.UtcNow.AddHours(1),
            Positions = [new() { Id = "dev", Name = "Developer", Quantity = 1 }] };
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, recruitment, default);
        var invite = await f.Service.RequestAsync(p.Id, f.Owner.Id,
            new() { RequestType = 1, InvitedUserId = f.Other.Profile!.Id, Role = "Mentor" }, default);
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, recruitment with { Status = 2 }, default);
        Assert.Equal(ProjectJoinRequestStatus.Pending, (await f.Db.ProjectJoinRequests.SingleAsync()).Status);
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, recruitment, default);
        await new ProjectRecruitmentTasks(f.Db).RunAsync(DateTimeOffset.UtcNow.AddHours(2));
        Assert.Equal(ProjectJoinRequestStatus.Pending, (await f.Db.ProjectJoinRequests.SingleAsync()).Status);
        await f.Service.CompleteAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(ProjectJoinRequestStatus.Pending, (await f.Db.ProjectJoinRequests.SingleAsync()).Status);
        await f.Service.DecideAsync(invite.Id, f.Other.Id, new("accept"), default);
    }

    [Fact]
    public async Task CompletionClosesRecruitmentAndBlocksReopening()
    {
        await using var f = await Fixture.Create();
        var p = await f.Internal();
        await f.Service.RecruitmentAsync(p.Id, f.Owner.Id, new() { Status = 1,
            Positions = [new() { Id = "one", Name = "Developer", Quantity = 1 }] }, default);
        var completed = await f.Service.CompleteAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(2, completed.Status);
        Assert.NotNull(completed.Details.CompletedAt);
        Assert.Equal(2, completed.Recruitment!.Status);
        Assert.Empty(await f.Db.ContributionCycles.ToListAsync());
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.RecruitmentAsync(p.Id, f.Owner.Id,
            new() { Status = 1, Positions = [new() { Id = "one", Name = "Developer", Quantity = 1 }] }, default));
    }

    [Fact]
    public async Task RecruitmentDeadlineExpiresOnlyPendingRequestsAndPreservesAcceptedHistory()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        var now = DateTimeOffset.UtcNow;
        await f.Service.RecruitmentAsync(project.Id, f.Owner.Id, new() { Status = 1,
            Deadline = now.AddHours(1), Positions = [new() { Id = "developer", Name = "Developer", Quantity = 2 }] }, default);
        var accepted = await f.Service.RequestAsync(project.Id, f.Other.Id, new() { PositionId = "developer" }, default);
        await f.Service.DecideAsync(accepted.Id, f.Owner.Id, new("accept"), default);
        var pending = await f.Service.RequestAsync(project.Id, f.Third.Id, new() { PositionId = "developer" }, default);
        f.Db.ChangeTracker.Clear();
        await new ProjectRecruitmentTasks(f.Db).RunAsync(now.AddHours(2));
        f.Db.ChangeTracker.Clear();
        Assert.Equal(ProjectJoinRequestStatus.Accepted, (await f.Db.ProjectJoinRequests.SingleAsync(r => r.Id == accepted.Id)).Status);
        Assert.Equal(ProjectJoinRequestStatus.Expired, (await f.Db.ProjectJoinRequests.SingleAsync(r => r.Id == pending.Id)).Status);
        Assert.Equal(2, await f.Db.ProjectMembers.CountAsync(m => m.Status == ProjectMemberStatus.Active));
        var closed = await f.Service.GetAsync(project.Id, f.Owner.Id, default);
        Assert.Equal(2, closed.Recruitment!.Status);
    }

    [Fact]
    public async Task DangerousUrlsAreRejectedAndClientTimelineIsIgnored()
    {
        await using var f = await Fixture.Create();
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.CreateAsync(f.Owner.Id,
            new() { Title = "Bad", Description = "Bad", LogoUrl = "javascript:alert(1)" }, default));
        Assert.Empty(await f.Db.Projects.ToListAsync());
        var p = await f.Internal();
        var updated = await f.Service.UpdateAsync(p.Id, f.Owner.Id,
            new() { Timeline = new(new(2026, 12, 1), new(2026, 11, 1)) }, default);
        Assert.Equal(p.Details.StartDate, updated.Details.StartDate);
        Assert.Null(updated.Details.ActualEndDate);
    }

    [Theory]
    [InlineData("document", false)]
    [InlineData("image", false)]
    [InlineData("video", false)]
    [InlineData("document", true)]
    [InlineData("image", true)]
    [InlineData("video", true)]
    public async Task ActiveProjectMembersCanAppendTheirUploadsWithoutChangingExistingResources(string type, bool asOwner)
    {
        await using var f = await Fixture.Create(); var p = await f.Internal();
        f.Db.ProjectMembers.Add(new() { ProjectId = p.Id, UserId = f.Other.Profile!.Id, Role = "Developer" });
        var uploader = asOwner ? f.Owner : f.Other;
        var upload = new UploadedFile { OwnerAccountId = uploader.Id, Url = $"https://files.test/new.{type}",
            PublicId = "new", FileName = "New file", Format = type, ResourceType = type == "document" ? "raw" : type, SizeBytes = 1234 };
        f.Db.UploadedFiles.Add(upload); await f.Db.SaveChangesAsync();
        p = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Details = p.Details with {
            Documents = [new("https://files.test/existing.pdf", "Existing document", "document")],
            Media = [new("https://files.test/existing.png", "Existing image", "image")] } }, default);
        var kind = type == "document" ? "documents" : "media";
        var fakeMetadata = new HubFile(upload.Url, "New file", type, 1, DateTimeOffset.MinValue, new(f.Third.Profile!.Id, "Fake", null));
        var result = await f.Service.AddResourceAsync(p.Id, uploader.Id, kind, fakeMetadata, default);
        result = await f.Service.AddResourceAsync(p.Id, uploader.Id, kind, fakeMetadata, default);
        Assert.Equal(type == "document" ? 2 : 1, result.Details.Documents.Length);
        Assert.Equal(type == "document" ? 1 : 2, result.Details.Media.Length);
        var added = Assert.Single(result.Details.Documents.Concat(result.Details.Media), item => item.Url == upload.Url);
        Assert.Equal(upload.SizeBytes, added.SizeBytes); Assert.Equal(uploader.Profile!.Id, added.UploadedBy!.Id);
        Assert.Equal(p.Title, result.Title); Assert.Equal(p.Details.Description, result.Details.Description);
        Assert.Equal(p.Details.StartDate, result.Details.StartDate);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.UpdateAsync(p.Id, f.Other.Id,
            new() { Details = p.Details with { Documents = [] } }, default));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OutsidersAndFormerMembersCannotAddProjectResources(int status)
    {
        await using var f = await Fixture.Create(); var p = await f.Internal();
        if (status >= 0) f.Db.ProjectMembers.Add(new() { ProjectId = p.Id, UserId = f.Other.Profile!.Id,
            Role = "Developer", Status = (ProjectMemberStatus)status });
        f.Db.UploadedFiles.Add(new() { OwnerAccountId = f.Other.Id, Url = "https://files.test/upload.pdf",
            PublicId = "upload", FileName = "upload.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 1024 });
        await f.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<ProjectException>(() => f.Service.AddResourceAsync(p.Id, f.Other.Id,
            "documents", new("https://files.test/upload.pdf", "File", "document"), default));
        Assert.Equal(403, error.Status);
        Assert.Empty((await f.Service.GetAsync(p.Id, f.Owner.Id, default)).Details.Documents);
    }

    [Fact]
    public async Task AppendingResourcesRejectsOtherPeoplesUploadsAndInvalidKinds()
    {
        await using var f = await Fixture.Create(); var p = await f.Internal();
        f.Db.ProjectMembers.Add(new() { ProjectId = p.Id, UserId = f.Other.Profile!.Id, Role = "Developer" });
        f.Db.UploadedFiles.Add(new() { OwnerAccountId = f.Owner.Id, Url = "https://files.test/owner.pdf",
            PublicId = "owner", FileName = "owner.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 1024 });
        await f.Db.SaveChangesAsync();
        var file = new HubFile("https://files.test/owner.pdf", "File", "document");
        var denied = await Assert.ThrowsAsync<ProjectException>(() => f.Service.AddResourceAsync(p.Id, f.Other.Id, "documents", file, default));
        Assert.Equal("PROJECT_UPLOAD_FORBIDDEN", denied.Code);
        var invalidKind = await Assert.ThrowsAsync<ProjectException>(() => f.Service.AddResourceAsync(p.Id, f.Owner.Id, "links", file, default));
        Assert.Equal(400, invalidKind.Status);
        var invalidType = await Assert.ThrowsAsync<ProjectException>(() => f.Service.AddResourceAsync(p.Id, f.Owner.Id, "media", file, default));
        Assert.Equal(400, invalidType.Status);
    }

    [Fact]
    public async Task MemberAppendRespectsResourceLimitWithoutReplacingExistingFiles()
    {
        await using var f = await Fixture.Create(); var p = await f.Internal();
        f.Db.ProjectMembers.Add(new() { ProjectId = p.Id, UserId = f.Other.Profile!.Id, Role = "Developer" });
        f.Db.UploadedFiles.Add(new() { OwnerAccountId = f.Other.Id, Url = "https://files.test/extra.pdf",
            PublicId = "extra", FileName = "extra.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 1024 });
        await f.Db.SaveChangesAsync();
        p = await f.Service.UpdateAsync(p.Id, f.Owner.Id, new() { Details = p.Details with {
            Documents = Enumerable.Range(0, 50).Select(i => new HubFile($"https://files.test/{i}.pdf", $"File {i}", "document")).ToArray() } }, default);
        var error = await Assert.ThrowsAsync<ProjectException>(() => f.Service.AddResourceAsync(p.Id, f.Other.Id,
            "documents", new("https://files.test/extra.pdf", "Extra", "document"), default));
        Assert.Equal(400, error.Status);
        f.Db.ChangeTracker.Clear();
        var stored = await f.Service.GetAsync(p.Id, f.Owner.Id, default);
        Assert.Equal(50, stored.Details.Documents.Length);
        Assert.DoesNotContain(stored.Details.Documents, file => file.Url.EndsWith("extra.pdf"));
    }

    [Fact]
    public async Task PartnerCanReadPublicEvidenceButCannotReadPrivateProjectOrMutate()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        await f.Service.UpdateAsync(project.Id, f.Owner.Id, new() {
            Details = project.Details with { Documents = [new("https://files.test/evidence.pdf", "Evidence", "document")] }
        }, default);
        f.Other.Role = AccountRole.Partner; f.Other.Status = AccountStatus.Active;
        await f.Db.SaveChangesAsync();
        var partnerView = await f.Service.GetAsync(project.Id, f.Other.Id, default);
        Assert.Single(partnerView.Details.Documents);
        Assert.Null(partnerView.ChatRoomId);
        Assert.False(partnerView.IsOwner);
        await Assert.ThrowsAsync<ProjectException>(() => f.Service.UpdateAsync(project.Id, f.Other.Id, new() { Title = "Not allowed" }, default));
        var entity = await f.Db.Projects.SingleAsync(p => p.Id == project.Id);
        entity.Visibility = ProjectVisibility.Private;
        await f.Db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<ProjectException>(() => f.Service.GetAsync(project.Id, f.Other.Id, default))).Status);
    }

    [Fact]
    public async Task HubReturnsLatestAttemptWithoutReusingEarlierScoreOrVerificationDate()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        Assert.Null((await f.Service.GetAsync(project.Id, f.Owner.Id, default)).Verification);
        var earlier = DateTimeOffset.UtcNow.AddDays(-2);
        var package = new Package { Code = "VERIFY", Name = "Verification", Type = PackageType.Verification,
            Role = TargetRole.Student, IsActive = true, Price = 15000 };
        var passed = new ProjectVerification { ProjectId = project.Id, RequestByUserId = f.Owner.Profile!.Id,
            Package = package, Status = ProjectVerificationStatus.Verified, CreatedAt = earlier,
            SubmittedAt = earlier, FinalizedAt = earlier.AddHours(1) };
        f.Db.ProjectVerifications.Add(passed);
        await f.Db.SaveChangesAsync();
        f.Other.Role = AccountRole.Partner;
        await f.Db.SaveChangesAsync();
        var partner = await f.Service.GetAsync(project.Id, f.Other.Id, default);
        Assert.Equal("Verified", partner.Verification!.Status);
        Assert.Equal(passed.FinalizedAt, partner.Verification.VerifiedAt);
        Assert.Null(partner.Verification.TotalScore); // Legacy result without a scored report.
        var pending = new ProjectVerification { ProjectId = project.Id, RequestByUserId = f.Owner.Profile.Id,
            Package = package, Status = ProjectVerificationStatus.Pending, CreatedAt = earlier.AddDays(1),
            SubmittedAt = earlier.AddDays(1), AiScore = 99 };
        f.Db.ProjectVerifications.Add(pending);
        await f.Db.SaveChangesAsync();
        var latest = (await f.Service.GetAsync(project.Id, f.Owner.Id, default)).Verification!;
        Assert.Equal(pending.Id, latest.Id);
        Assert.Equal("Pending", latest.Status);
        Assert.Null(latest.TotalScore);
        Assert.Null(latest.VerifiedAt);
        Assert.Equal(latest, Assert.Single((await f.Service.MineAsync(f.Owner.Id, 1, 10, null, default)).Items).Verification);
    }

    [Fact]
    public async Task PartnerCanReadLegacyVerifiedReportButNotPrivateSnapshot()
    {
        await using var f = await Fixture.Create();
        var project = await f.Internal();
        (await f.Db.Projects.SingleAsync(p => p.Id == project.Id)).Status = ProjectStatus.Completed;
        f.Other.Role = AccountRole.Partner;
        f.Third.Role = AccountRole.Assessor;
        await f.Db.SaveChangesAsync();
        var missing = await Assert.ThrowsAsync<ProjectException>(() => f.Service.GetVerifiedVersionAsync(project.Id, f.Other.Id, default));
        Assert.Equal("VERIFIED_VERSION_NOT_AVAILABLE", missing.Code);
        var now = DateTimeOffset.UtcNow;
        var package = new Package { Code = "VERIFY", Name = "Verification", Type = PackageType.Verification,
            Role = TargetRole.Student, IsActive = true, Price = 15000 };
        var verification = new ProjectVerification { Id = Guid.NewGuid(), ProjectId = project.Id, RequestByUserId = f.Owner.Profile!.Id,
            Package = package, Status = ProjectVerificationStatus.Verified, SubmittedAt = now.AddDays(-1),
            FinalizedAt = now, FinalizedByUserId = f.Third.Profile!.Id };
        var assessment = ProjectAssessmentPolicy.Evaluate(ProjectAssessmentPolicy.Current, AssessmentTestData.Complete(80));
        var assignment = new VerificationAssignment { ProjectVerification = verification,
            AssignedToUserId = f.Third.Profile.Id, Status = VerificationAssignmentStatus.Completed,
            AssignedAt = now.AddHours(-2), CompletedAt = now };
        var report = new VerificationReport { VerificationAssignment = assignment, ProjectVerificationId = verification.Id,
            Findings = "Reviewed", Recommendations = "Improve documentation", Outcome = ProjectVerificationStatus.Verified,
            AssessmentJson = System.Text.Json.JsonSerializer.Serialize(assessment), SubmittetAt = now };
        f.Db.AddRange(verification, assignment, report);
        await f.Db.SaveChangesAsync();

        var hub = await f.Service.GetAsync(project.Id, f.Other.Id, default);
        Assert.Equal("Verified", hub.Verification!.Status);
        Assert.Equal(80m, hub.Verification.TotalScore);
        var version = await f.Service.GetVerifiedVersionAsync(project.Id, f.Other.Id, default);
        Assert.Equal(project.Id, version.ProjectId);
        Assert.Equal(verification.Id, version.VerificationId);
        Assert.Null(version.Project);
        Assert.Null(version.CapturedAt);
        Assert.Equal(ProjectVerificationStatus.Verified, version.Result!.Status);
        Assert.Equal(1, version.ProjectVersion);
        Assert.Equal(80m, Assert.Single(version.Result.Reports).Assessment!.TotalScore);
        var memberResult = await f.Service.GetVerifiedVersionAsync(project.Id, f.Owner.Id, default);
        Assert.Equal(80m, Assert.Single(memberResult.Result!.Reports).Assessment!.TotalScore);

        var entity = await f.Db.Projects.SingleAsync(p => p.Id == project.Id);
        entity.Visibility = ProjectVisibility.Private;
        await f.Db.SaveChangesAsync();
        var denied = await Assert.ThrowsAsync<ProjectException>(() => f.Service.GetVerifiedVersionAsync(project.Id, f.Other.Id, default));
        Assert.Equal("PROJECT_NOT_FOUND", denied.Code);
    }

    private sealed class Fixture(SqliteConnection connection, UniNetDbContext db, Account owner, Account other, Account third) : IAsyncDisposable
    {
        public UniNetDbContext Db => db;
        public Account Owner => owner;
        public Account Other => other;
        public Account Third => third;
        public ProjectHubService Service { get; } = new(db);
        public async Task Befriend(Account other)
        {
            db.Friendships.Add(new() { RequesterAccountId = owner.Id, ReceiverAccountId = other.Id, Status = FriendshipStatus.Accepted });
            await db.SaveChangesAsync();
        }
        public Task<HubProject> Internal() => CreateActive(new() { Title = "Personal", Description = "My project" });

        public Task<HubProject> CreateActive(CreateHubProjectRequest request) =>
            Service.CreateAsync(owner.Id, request, default);
        public static async Task<Fixture> Create()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection)
                .ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
            await db.Database.EnsureCreatedAsync();
            Account Make(string name) => new() { Email = name + "@hub.test", Role = AccountRole.Student,
                Profile = new() { FullName = name, Nickname = name } };
            var owner = Make("Owner"); var other = Make("Other"); var third = Make("Third");
            db.Accounts.AddRange(owner, other, third); await db.SaveChangesAsync();
            return new(connection, db, owner, other, third);
        }
        public async ValueTask DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    }
}
