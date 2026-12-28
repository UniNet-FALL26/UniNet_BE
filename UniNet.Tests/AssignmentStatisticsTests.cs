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
    public void AssignmentStatisticsPeriodUsesFullCalendarWeeksAndMonths()
    {
        var (week, month) = AssignmentService.StatisticsPeriods(StatisticsLocal(12, 21));
        Assert.Equal(StatisticsLocal(12, 21), week.CurrentStart);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 17, 0, 0, TimeSpan.Zero), week.CurrentStart.ToUniversalTime());
        Assert.Equal(StatisticsLocal(12, 14), week.PreviousStart);
        Assert.Equal(week.CurrentStart, week.PreviousEndExclusive);
        Assert.Equal(StatisticsLocal(12, 28), week.CurrentEndExclusive);
        Assert.Equal(StatisticsLocal(12, 1), month.CurrentStart);
        var periods = AssignmentService.StatisticsPeriods(StatisticsLocal(3, 31, 9));
        Assert.Equal(StatisticsLocal(2, 1), periods.Month.PreviousStart);
        Assert.Equal(StatisticsLocal(3, 1), periods.Month.PreviousEndExclusive);
        Assert.Equal(StatisticsLocal(4, 1), periods.Month.CurrentEndExclusive);
        var leap = AssignmentService.StatisticsPeriods(new DateTimeOffset(2028, 2, 29, 23, 59, 59, TimeSpan.FromHours(7)));
        Assert.Equal(new DateTimeOffset(2028, 3, 1, 0, 0, 0, TimeSpan.FromHours(7)), leap.Month.CurrentEndExclusive);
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
    public async Task AssignmentStatisticsCountsLegacyCasesExcludesCancelledAndSupportsAdminPagination()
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
            Case(VerificationAssignmentStatus.Assigned, now)); // included in the full calendar period
        await f.Db.SaveChangesAsync();

        var mine = await service.GetMyStatisticsAsync(assessor.Id);
        Assert.Equal(assessor.Profile!.Id, mine.AssessorId);
        Assert.Equal(new AssignmentCountComparison(3, 2, 1, 50), mine.Weekly);
        Assert.Equal(new AssignmentCountComparison(6, 2, 4, 200), mine.Monthly);
        Assert.Equal(new AssignmentCountComparison(0, 2, -2, -100), mine.CompletedWeekly);
        Assert.Equal(new AssignmentCountComparison(3, 2, 1, 50), mine.CompletedMonthly);
        Assert.Equal(new AssignmentWorkload(4, 1), mine.Workload);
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

    [Fact]
    public async Task AssignmentStatisticsCountsScheduledSessionsAcrossCalendarBoundaries()
    {
        await using var f = await Fixture.CreateAsync();
        var assessor = await f.Db.Accounts.Include(a => a.Profile).SingleAsync(a => a.Role == AccountRole.Assessor);
        var now = StatisticsLocal(12, 28, 14);
        var monday = StatisticsLocal(12, 28);
        var nextMonday = monday.AddDays(7);
        var nextMonth = StatisticsLocal(12, 1).AddMonths(1);
        var assigned = monday.AddHours(-3);
        void Add(DateTimeOffset schedule, VerificationAssignmentStatus status, bool replaced = false)
        {
            var verification = new ProjectVerification
            {
                Id = Guid.NewGuid(), ProjectId = f.Project.Id, RequestByUserId = f.Owner.Profile!.Id,
                PackageId = f.Package.Id, Status = ProjectVerificationStatus.Verified,
                ScheduledStartAt = schedule.ToUniversalTime(), ScheduledEndAt = schedule.AddHours(1).ToUniversalTime()
            };
            f.Db.ProjectVerifications.Add(verification);
            f.Db.VerificationAssignments.Add(new()
            {
                Id = Guid.NewGuid(), ProjectVerification = verification, AssignedToUserId = assessor.Profile!.Id,
                Status = status, AssignedAt = assigned.ToUniversalTime(),
                CompletedAt = status == VerificationAssignmentStatus.Completed ? now.ToUniversalTime() : null,
                ReplacedAt = replaced ? now.ToUniversalTime() : null
            });
        }

        Add(monday, VerificationAssignmentStatus.Completed);
        Add(monday.AddHours(14.5), VerificationAssignmentStatus.Assigned); // Sunday assignment, Monday afternoon meeting
        Add(monday.AddTicks(-1), VerificationAssignmentStatus.Overdue);
        Add(nextMonth.AddTicks(-1), VerificationAssignmentStatus.Assigned);
        Add(nextMonth, VerificationAssignmentStatus.Assigned);
        Add(nextMonday.AddTicks(-1), VerificationAssignmentStatus.Assigned);
        Add(nextMonday, VerificationAssignmentStatus.Assigned);
        Add(monday, VerificationAssignmentStatus.Cancelled);
        Add(monday, VerificationAssignmentStatus.Overdue, replaced: true);
        Add(StatisticsLocal(11, 30, 23), VerificationAssignmentStatus.Completed);
        await f.Db.SaveChangesAsync();

        var service = new AssignmentService(f.Db, f.Configuration, new StatisticsClock(now));
        var result = await service.GetMyStatisticsAsync(assessor.Id);
        Assert.Equal(5, result.Weekly.CurrentCount);
        Assert.Equal(1, result.Weekly.PreviousCount);
        Assert.Equal(4, result.Monthly.CurrentCount);
        Assert.Equal(1, result.Monthly.PreviousCount);
        Assert.Equal(1, result.CompletedWeekly.CurrentCount);
        Assert.Equal(1, result.CompletedMonthly.CurrentCount);
        Assert.Equal(1, result.CompletedMonthly.PreviousCount);
        Assert.Equal(new AssignmentWorkload(6, 1), result.Workload);
        Assert.Equal(now, result.AsOf);
        Assert.Equal(nextMonday, result.WeekPeriod.CurrentEndExclusive);
        Assert.Equal(nextMonth, result.MonthPeriod.CurrentEndExclusive);
    }
}
