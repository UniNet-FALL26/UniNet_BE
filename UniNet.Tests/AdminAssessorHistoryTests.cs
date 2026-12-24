using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using Xunit;

namespace UniNet.Tests;

public sealed partial class ProjectVerificationTests
{
    [Fact]
    public async Task AdminHistoryFiltersByAssessorProfileAndReturnsOnlyPagedReportSummaries()
    {
        await using var f = await Fixture.CreateAsync();
        f.Other.Role = AccountRole.Admin;
        var expert = f.AddMatchingAssessor("HistoryExpert");
        var other = f.AddMatchingAssessor("OtherExpert");
        await f.Db.SaveChangesAsync();
        var verificationId = (await f.CreateVerificationAsync()).Verification.Id;
        var now = DateTimeOffset.UtcNow;
        var completed = new VerificationAssignment
        {
            Id = Guid.NewGuid(), ProjectVerificationId = verificationId, AssignedToUserId = expert.Profile!.Id,
            Status = VerificationAssignmentStatus.Completed, AssignedAt = now, CompletedAt = now,
            CreatedAt = now, UpdatedAt = now
        };
        var report = new VerificationReport
        {
            Id = Guid.NewGuid(), AssignmentId = completed.Id, ProjectVerificationId = verificationId,
            Outcome = ProjectVerificationStatus.Verified, Findings = "Private report findings",
            AssessmentJson = JsonSerializer.Serialize(new ProjectAssessmentResult(
                new("TEST", "1", 65, [], []), [], [], 85, ProjectVerificationStatus.Verified)),
            SubmittetAt = now, CreatedAt = now, UpdatedAt = now
        };
        completed.Report = report;
        VerificationAssignment Cancelled(Guid profileId, DateTimeOffset assignedAt) => new()
        {
            Id = Guid.NewGuid(), ProjectVerificationId = verificationId, AssignedToUserId = profileId,
            Status = VerificationAssignmentStatus.Cancelled, AssignedAt = assignedAt, CreatedAt = assignedAt,
            UpdatedAt = assignedAt, CancelledReason = "Cancelled"
        };
        f.Db.VerificationAssignments.AddRange(completed,
            Cancelled(expert.Profile.Id, now.AddDays(-1)), Cancelled(other.Profile!.Id, now.AddDays(-2)));
        await f.Db.SaveChangesAsync();
        expert.Status = AccountStatus.Suspended;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var service = new AssignmentService(f.Db);
        var result = await service.GetAllAssignmentsAsync(f.Other.Id, pageSize: 1, assessorId: expert.Profile.Id);
        Assert.Equal(2, result.TotalItems);
        Assert.Equal(2, result.TotalPages);
        var item = Assert.Single(result.Assignments);
        Assert.Equal(expert.Profile.Id, item.AssignedToUserId);
        Assert.Equal(completed.Id, item.Id);
        Assert.Equal(f.Project.Id, item.ProjectId);
        Assert.Equal(f.Project.Title, item.ProjectTitle);
        Assert.Equal(report.Id, item.ReportId);
        Assert.Equal(ProjectVerificationStatus.Verified, item.Outcome);
        Assert.Equal(85m, item.TotalScore);
        Assert.DoesNotContain(report.Findings!, JsonSerializer.Serialize(result));
        var cancelled = Assert.Single((await service.GetAllAssignmentsAsync(f.Other.Id,
            VerificationAssignmentStatus.Cancelled, assessorId: expert.Profile.Id)).Assignments);
        Assert.Equal(expert.Profile.Id, cancelled.AssignedToUserId);
        Assert.Null(cancelled.ReportId);
        Assert.Null(cancelled.TotalScore);
        Assert.Equal(3, (await service.GetAllAssignmentsAsync(f.Other.Id)).TotalItems);
        Assert.Equal("ASSESSOR_NOT_FOUND", (await Assert.ThrowsAsync<AssignmentException>(
            () => service.GetAllAssignmentsAsync(f.Other.Id, assessorId: expert.Id))).Code);
        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<AssignmentException>(
            () => service.GetAllAssignmentsAsync(f.Owner.Id, assessorId: expert.Profile.Id))).Code);
    }
}
