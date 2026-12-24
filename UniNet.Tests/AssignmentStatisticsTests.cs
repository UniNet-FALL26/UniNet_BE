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
    private static DateTimeOffset StatisticsLocal(int month, int day, int hour = 0) =>
        new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(7));

    private sealed class StatisticsClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    [Fact]
    public void AssignmentStatisticsPeriodUsesMondayVietnamTimeAndClampsShortMonth()
    {
        var (week, month) = AssignmentService.StatisticsPeriods(StatisticsLocal(12, 21));
        Assert.Equal(StatisticsLocal(12, 21), week.CurrentStart);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 17, 0, 0, TimeSpan.Zero), week.CurrentStart.ToUniversalTime());
        Assert.Equal(StatisticsLocal(12, 14), week.PreviousStart);
        Assert.Equal(week.PreviousStart, week.PreviousEndExclusive);
        Assert.Equal(StatisticsLocal(12, 1), month.CurrentStart);
        var periods = AssignmentService.StatisticsPeriods(StatisticsLocal(3, 31, 9));
        Assert.Equal(StatisticsLocal(2, 1), periods.Month.PreviousStart);
        Assert.Equal(StatisticsLocal(3, 1), periods.Month.PreviousEndExclusive);
        var january = AssignmentService.StatisticsPeriods(StatisticsLocal(1, 1, 9));
        Assert.Equal(new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.FromHours(7)), january.Month.PreviousStart);
    }

    [Theory]
    [InlineData(15, 10, 5, 50.0)]
    [InlineData(0, 10, -10, -100.0)]
    [InlineData(0, 0, 0, 0.0)]
    [InlineData(5, 0, 5, null)]
    [InlineData(2, 3, -1, -33.33)]
    public void AssignmentStatisticsGrowthHandlesZeroAndRounding(int current, int previous, int diff, double? growth)
    {
        var result = AssignmentService.CompareCounts(current, previous);
        Assert.Equal(diff, result.Difference);
        Assert.Equal((decimal?)growth, result.GrowthPercentage);
    }

    [Fact]
    public async Task AssignmentStatisticsCountsByEventDateExcludesCancelledAndSupportsAdminPagination()
    {
        await using var f = await Fixture.CreateAsync();
        var caseId = (await f.CreateVerificationAsync()).Verification.Id;
        var assessor = await f.Db.Accounts.Include(a => a.Profile).SingleAsync(a => a.Role == AccountRole.Assessor);
        var zero = f.AddMatchingAssessor("Zero");
        zero.Status = AccountStatus.Suspended;
        f.Other.Role = AccountRole.Admin;
        var now = StatisticsLocal(12, 23, 9);
        var service = new AssignmentService(f.Db, f.Configuration, new StatisticsClock(now));

        VerificationAssignment Case(VerificationAssignmentStatus status, DateTimeOffset assigned, DateTimeOffset? completed = null) => new()
        {
            Id = Guid.NewGuid(), ProjectVerificationId = caseId, AssignedToUserId = assessor.Profile!.Id,
            Status = status, AssignedAt = assigned.ToUniversalTime(), CompletedAt = completed?.ToUniversalTime(),
            CreatedAt = assigned.ToUniversalTime(), UpdatedAt = (completed ?? assigned).ToUniversalTime()
        };
        f.Db.VerificationAssignments.AddRange(
            Case(VerificationAssignmentStatus.Assigned, StatisticsLocal(12, 21)),
            Case(VerificationAssignmentStatus.Overdue, StatisticsLocal(12, 22)),
            Case(VerificationAssignmentStatus.Cancelled, StatisticsLocal(12, 22)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(12, 10), StatisticsLocal(12, 22)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(12, 14), StatisticsLocal(12, 15)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(12, 16, 9), StatisticsLocal(12, 16, 10)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(11, 10), StatisticsLocal(11, 20)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(10, 2), StatisticsLocal(12, 22)),
            Case(VerificationAssignmentStatus.Completed, StatisticsLocal(11, 25), StatisticsLocal(11, 26)),
            Case(VerificationAssignmentStatus.Assigned, StatisticsLocal(10, 1)),
            Case(VerificationAssignmentStatus.Assigned, now)); // exclusive cutoff
        await f.Db.SaveChangesAsync();

        var mine = await service.GetMyStatisticsAsync(assessor.Id);
        Assert.Equal(assessor.Profile!.Id, mine.AssessorId);
        Assert.Equal(new AssignmentCountComparison(2, 1, 1, 100), mine.Weekly);
        Assert.Equal(new AssignmentCountComparison(5, 1, 4, 400), mine.Monthly);
        Assert.Equal(new AssignmentCountComparison(2, 1, 1, 100), mine.CompletedWeekly);
        Assert.Equal(new AssignmentCountComparison(4, 1, 3, 300), mine.CompletedMonthly);
        Assert.Equal(new AssignmentWorkload(3, 1), mine.Workload);
        Assert.Equal(TimeSpan.FromHours(7), mine.AsOf.Offset);
        Assert.Equal(mine, await service.GetAssessorStatisticsAsync(f.Other.Id, assessor.Profile.Id));

        var all = await service.GetAllStatisticsAsync(f.Other.Id, pageSize: 1);
        Assert.Equal(2, all.TotalItems);
        Assert.Equal(2, all.TotalPages);
        Assert.Equal(mine, Assert.Single(all.Assessors));
        var empty = Assert.Single((await service.GetAllStatisticsAsync(f.Other.Id, 2, 1)).Assessors);
        Assert.Equal(zero.Profile!.Id, empty.AssessorId);
        Assert.Equal(new AssignmentCountComparison(0, 0, 0, 0), empty.Weekly);
        Assert.Equal(new AssignmentWorkload(0, 0), empty.Workload);
        Assert.Empty((await service.GetAllStatisticsAsync(f.Other.Id, 3, 1)).Assessors);

        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<AssignmentException>(() => service.GetAllStatisticsAsync(assessor.Id))).Code);
        Assert.Equal("FORBIDDEN", (await Assert.ThrowsAsync<AssignmentException>(() => service.GetMyStatisticsAsync(f.Owner.Id))).Code);
        Assert.Equal("ASSESSOR_NOT_FOUND", (await Assert.ThrowsAsync<AssignmentException>(() => service.GetAssessorStatisticsAsync(f.Other.Id, f.Owner.Profile!.Id))).Code);
    }
}
