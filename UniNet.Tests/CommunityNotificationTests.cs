using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Application.DTOs.Community;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Entities.Community;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class CommunityNotificationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReviewProjectReportUsesSharedModerationFlow(bool violation)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        Account User(string name, AccountRole role) => new() { Email = $"{name}@project-report.test", Role = role,
            Status = AccountStatus.Active, Profile = new UserProfile { FullName = name, Nickname = name } };
        var owner = User("owner", AccountRole.Student);
        var reporter = User("reporter", AccountRole.Student);
        var moderator = User("moderator", AccountRole.Moderator);
        var admin = User("admin", AccountRole.Admin);
        var deniedModerator = User("denied-moderator", AccountRole.Moderator);
        db.Accounts.AddRange(owner, reporter, moderator, admin, deniedModerator);
        db.Set<NotificationPermissionOverride>().Add(new() { AccountId = deniedModerator.Id,
            Permission = NotificationPermissionPolicy.CommunityReview, IsGranted = false });
        var project = new Project { Creator = owner.Profile!, Title = "Recruiting project", Description = "Description",
            ProjectField = "Software", Status = ProjectStatus.Active, Visibility = ProjectVisibility.Public,
            LogoUrl = "https://files.test/logo.png", Technologies = """["React","PostgreSQL"]""",
            Specialization = new Specialization { Code = "SE-REPORT", Name = "Software engineering" },
            RecruitmentStatus = RecruitmentStatus.Open,
            Recruitment = new ProjectRecruitment { Status = ProjectRecruitmentStatus.Open, Description = "Looking for developers",
                Positions = """[{"id":"dev","name":"Developer","quantity":1,"requirements":["React"]}]""" },
            Details = new ProjectDetail
            {
                Description = "Full technical description",
                Features = """["Login","Search"]""",
                Results = """{"problem":"Manual process","solution":"Web application","objectives":["Automate"],"achievements":["Prototype"]}""",
                Documents = """[{"url":"https://files.test/spec.pdf","name":"Specification","type":"document"}]""",
                Media = """[{"url":"https://files.test/demo.png","name":"Demo","type":"image"}]""",
                Links = """[{"label":"Demo","url":"https://example.test"}]""",
                StartDate = new DateOnly(2026, 12, 1)
            },
            Members = [new ProjectMember { User = owner.Profile!, Role = "Leader", Status = ProjectMemberStatus.Active }]
        };
        db.UploadedFiles.Add(new UploadedFile { OwnerAccount = owner, PublicId = "spec", Url = "https://files.test/spec.pdf",
            FileName = "spec.pdf", Format = "pdf", ResourceType = "raw", SizeBytes = 2048 });
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var service = new CommunityService(db, null!);
        await service.ReportProjectAsync(project.Id, reporter.Id, new() { Reason = "Spam" }, default);
        var report = await db.ContentReports.SingleAsync();
        Assert.Null(report.PostId);
        Assert.Equal(project.Id, report.ProjectId);
        Assert.Equal(ProjectStatus.Active, project.Status);
        var duplicate = await Assert.ThrowsAsync<CommunityException>(() =>
            service.ReportProjectAsync(project.Id, reporter.Id, new() { Reason = "Spam" }, default));
        Assert.Equal("PROJECT_ALREADY_REPORTED", duplicate.Code);

        async Task AssertProjectDetail(Guid accountId, ProjectStatus expectedStatus)
        {
            var detail = await service.GetContentReportAsync(accountId, report.Id, default);
            var content = Assert.IsType<UniNet.Application.DTOs.Projects.HubProject>(detail.Project);
            Assert.Equal(project.Id, content.Id);
            Assert.Equal((short)expectedStatus, content.Status);
            Assert.Equal("https://files.test/logo.png", content.LogoUrl);
            Assert.Equal(new[] { "React", "PostgreSQL" }, content.Technologies);
            Assert.Equal("Full technical description", content.Details.Description);
            Assert.Equal(new[] { "Login", "Search" }, content.Details.Features);
            Assert.Equal("Manual process", content.Details.Results.Problem);
            Assert.Equal("Web application", content.Details.Results.Solution);
            Assert.Equal("Automate", Assert.Single(content.Details.Results.Objectives));
            Assert.Equal("Prototype", Assert.Single(content.Details.Results.Achievements));
            var document = Assert.Single(content.Details.Documents);
            Assert.Equal("Specification", document.Name);
            Assert.Equal(2048L, document.SizeBytes);
            Assert.Equal(owner.Profile!.Id, document.UploadedBy!.Id);
            Assert.Equal("Demo", Assert.Single(content.Details.Media).Name);
            Assert.Equal("https://example.test", Assert.Single(content.Details.Links).Url);
            Assert.Equal(DateOnly.FromDateTime(project.CreatedAt.ToOffset(TimeSpan.FromHours(7)).DateTime), content.Details.StartDate);
            Assert.Equal("Software engineering", content.Specialization!.Name);
            Assert.Equal("Looking for developers", content.Recruitment!.Description);
            Assert.Equal("Developer", Assert.Single(content.Recruitment.Positions).Name);
            Assert.Equal(expectedStatus == ProjectStatus.Hidden ? (short)ProjectRecruitmentStatus.Closed : (short)ProjectRecruitmentStatus.Open,
                content.Recruitment.Status);
            Assert.Equal("Leader", Assert.Single(content.Members).Role);
            Assert.Equal(owner.Profile.Id, content.Creator.Id);
            Assert.Null(content.MyReview);
            Assert.Null(content.ChatRoomId);
            Assert.False(content.IsOwner);
            Assert.False(content.IsMember);
        }

        await AssertProjectDetail(admin.Id, ProjectStatus.Active);
        await AssertProjectDetail(moderator.Id, ProjectStatus.Active);
        foreach (var account in new[] { reporter, owner, deniedModerator })
        {
            var forbidden = await Assert.ThrowsAsync<CommunityException>(() =>
                service.GetContentReportAsync(account.Id, report.Id, default));
            Assert.Equal(403, forbidden.Status);
        }

        var result = await service.ReviewContentReportAsync(moderator.Id, report.Id, violation, default);
        Assert.Equal("Project", result.TargetType);
        Assert.Equal(project.Title, result.ProjectTitle);
        Assert.Null(result.PostStatus);
        Assert.Null(result.Project);
        Assert.Equal((short)(violation ? ProjectStatus.Hidden : ProjectStatus.Active), result.ProjectStatus);
        await AssertProjectDetail(admin.Id, violation ? ProjectStatus.Hidden : ProjectStatus.Active);
        await AssertProjectDetail(moderator.Id, violation ? ProjectStatus.Hidden : ProjectStatus.Active);
        db.ChangeTracker.Clear();
        var updated = await db.Projects.Include(p => p.Recruitment).SingleAsync();
        Assert.Equal(violation ? ProjectStatus.Hidden : ProjectStatus.Active, updated.Status);
        Assert.Equal(violation ? ProjectRecruitmentStatus.Closed : ProjectRecruitmentStatus.Open, updated.Recruitment!.Status);
        if (violation)
        {
            var hub = new ProjectHubService(db);
            var edited = await hub.UpdateAsync(project.Id, owner.Id, new() { Title = "Changed" }, default);
            Assert.Equal("Changed", edited.Title);
            Assert.Equal((short)ProjectStatus.Hidden, edited.Status);
            Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<UniNet.Application.ProjectException>(() =>
                hub.UpdateAsync(project.Id, reporter.Id, new() { Title = "Not allowed" }, default))).Code);
            var blockedCompletion = await Assert.ThrowsAsync<UniNet.Application.ProjectException>(() =>
                hub.CompleteAsync(project.Id, owner.Id, default));
            Assert.Equal("PROJECT_HIDDEN", blockedCompletion.Code);
            var verification = new ProjectVerificationService(db, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
            var blockedVerification = await Assert.ThrowsAsync<UniNet.Application.ProjectVerificationException>(() =>
                verification.CreateAsync(project.Id, owner.Id, new(Guid.NewGuid()), default));
            Assert.Equal("PROJECT_HIDDEN", blockedVerification.Code);
            var inaccessible = await Assert.ThrowsAsync<UniNet.Application.ProjectException>(() =>
                hub.GetAsync(project.Id, reporter.Id, default));
            Assert.Equal("PROJECT_NOT_FOUND", inaccessible.Code);
            var deniedReport = await Assert.ThrowsAsync<CommunityException>(() =>
                service.ReportProjectAsync(project.Id, reporter.Id, new() { Reason = "Spam" }, default));
            Assert.Equal("PROJECT_NOT_REPORTABLE", deniedReport.Code);
            await hub.DeleteAsync(project.Id, owner.Id, default);
            Assert.Empty(await db.Projects.ToListAsync());
        }
    }

    [Theory]
    [InlineData(false, ReportStatus.Resolved, CommunityContentStatus.Published)]
    [InlineData(true, ReportStatus.Dismissed, CommunityContentStatus.Hidden)]
    public async Task StaffReviewSetsReportAndPostStatus(
        bool isViolation, ReportStatus expectedReportStatus, CommunityContentStatus expectedPostStatus)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var moderator = new Account { Email = "moderator@review.test", Role = AccountRole.Moderator };
        var student = new Account { Email = "student@review.test", Role = AccountRole.Student,
            Profile = new UserProfile { FullName = "Student", Nickname = "student" } };
        db.Accounts.AddRange(moderator, student);
        var post = new CommunityPost { Id = Guid.NewGuid(), AuthorUser = student.Profile!,
            Status = (short)CommunityContentStatus.Published, Description = "Reported post" };
        var report = new ContentReport { Id = Guid.NewGuid(), Post = post, ReporterUser = student.Profile!,
            Reason = "Spam", Status = (short)ReportStatus.Open };
        db.ContentReports.Add(report);
        await db.SaveChangesAsync();
        var service = new CommunityService(db, null!);

        var forbidden = await Assert.ThrowsAsync<CommunityException>(() =>
            service.ReviewContentReportAsync(student.Id, report.Id, isViolation, default));
        Assert.Equal(403, forbidden.Status);
        var result = await service.ReviewContentReportAsync(moderator.Id, report.Id, isViolation, default);
        Assert.Equal((short)expectedReportStatus, result.Status);
        Assert.Equal((short)expectedPostStatus, result.PostStatus);
        var detail = await service.GetContentReportAsync(moderator.Id, report.Id, default);
        Assert.Equal(result.Status, detail.Status);
        Assert.Null(detail.Project);
        Assert.Equal(result.Status, (await service.ReviewContentReportAsync(moderator.Id, report.Id, isViolation, default)).Status);
        var conflict = await Assert.ThrowsAsync<CommunityException>(() =>
            service.ReviewContentReportAsync(moderator.Id, report.Id, !isViolation, default));
        Assert.Equal(409, conflict.Status);
    }

    [Fact]
    public async Task ReportNotifiesOnlyStaffWithCommunityReviewPermission()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        Account User(string name, AccountRole role) => new() { Email = $"{name}@community-notice.test", Role = role,
            Profile = new UserProfile { FullName = name, Nickname = name } };
        var reporter = User("reporter", AccountRole.Student);
        var moderator = User("moderator", AccountRole.Moderator);
        var deniedAdmin = User("admin", AccountRole.Admin);
        db.Accounts.AddRange(reporter, moderator, deniedAdmin);
        db.Set<NotificationPermissionOverride>().Add(new() { AccountId = deniedAdmin.Id,
            Permission = NotificationPermissionPolicy.CommunityReview, IsGranted = false });
        var post = new CommunityPost { Id = Guid.NewGuid(), AuthorUser = reporter.Profile!, Description = "Post" };
        db.CommunityPosts.Add(post);
        await db.SaveChangesAsync();
        await new CommunityService(db, null!).ReportPostAsync(post.Id, reporter.Id, new CreateReportRequest { Reason = "Spam" });
        var report = await db.ContentReports.SingleAsync();
        var notice = await db.Set<VerificationNotification>().SingleAsync();
        Assert.Equal(moderator.Id, notice.RecipientUserId);
        Assert.Equal("ContentReport", notice.TargetType);
        Assert.Equal(report.Id, notice.TargetId);
        Assert.Equal(NotificationPermissionPolicy.CommunityReview, notice.RequiredPermission);
        Assert.Equal(reporter.Id, notice.SenderUserId);
    }
}
