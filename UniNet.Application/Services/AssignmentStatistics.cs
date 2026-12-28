using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

public sealed partial class AssignmentService
{
    private readonly TimeProvider statisticsClock = TimeProvider.System;
    private const string StatisticsTimeZone = "Asia/Ho_Chi_Minh";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private sealed record StatisticsAssessor(Guid Id, string FullName);

    public async Task<AssessorAssignmentStatisticsResponse> GetMyStatisticsAsync(Guid accountId,
        CancellationToken ct = default)
    {
        var actor = await GetActorAsync(accountId, AccountRole.Assessor, ct);
        return (await BuildStatisticsAsync([new(actor.Id, actor.FullName)], statisticsClock.GetUtcNow(), ct))[0];
    }

    public async Task<AssessorAssignmentStatisticsResponse> GetAssessorStatisticsAsync(Guid accountId,
        Guid assessorId, CancellationToken ct = default)
    {
        await GetActorAsync(accountId, AccountRole.Admin, ct);
        var assessor = await StatisticsAssessors().Where(a => a.Id == assessorId)
            .Select(a => new StatisticsAssessor(a.Id, a.FullName)).SingleOrDefaultAsync(ct)
            ?? throw new AssignmentException("ASSESSOR_NOT_FOUND", "Assessor not found.", 404);
        return (await BuildStatisticsAsync([assessor], statisticsClock.GetUtcNow(), ct))[0];
    }

    public async Task<AssessorAssignmentStatisticsPage> GetAllStatisticsAsync(Guid accountId, int page = 1,
        int pageSize = 10, CancellationToken ct = default)
    {
        await GetActorAsync(accountId, AccountRole.Admin, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var now = statisticsClock.GetUtcNow();
        var query = StatisticsAssessors();
        var total = await query.CountAsync(ct);
        var assessors = await query.OrderBy(a => a.FullName).ThenBy(a => a.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize)
            .Select(a => new StatisticsAssessor(a.Id, a.FullName)).ToListAsync(ct);
        return new(page, pageSize, total, (int)(((long)total + pageSize - 1) / pageSize),
            await BuildStatisticsAsync(assessors, now, ct));
    }

    // Include suspended assessors and those with no assignments for the admin's historical overview.
    private IQueryable<UserProfile> StatisticsAssessors() => StatisticsDb.UserProfiles.AsNoTracking()
        .Where(p => p.Account.Role == AccountRole.Assessor);

    internal static (AssignmentStatisticsPeriod Week, AssignmentStatisticsPeriod Month) StatisticsPeriods(DateTimeOffset now)
    {
        var local = now.ToOffset(VietnamOffset);
        var today = new DateTimeOffset(local.Date, VietnamOffset);
        var weekStart = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        var monthStart = today.AddDays(1 - today.Day);
        var previousWeek = weekStart.AddDays(-7);
        var previousMonth = monthStart.AddMonths(-1);
        // Full calendar periods, using exclusive midnight boundaries.
        return (new(weekStart, weekStart.AddDays(7), previousWeek, weekStart),
            new(monthStart, monthStart.AddMonths(1), previousMonth, monthStart));
    }

    internal static AssignmentCountComparison CompareCounts(int current, int previous) => new(current, previous,
        current - previous, previous == 0 ? current == 0 ? 0m : null :
        Math.Round((current - previous) * 100m / previous, 2, MidpointRounding.AwayFromZero));

    private async Task<List<AssessorAssignmentStatisticsResponse>> BuildStatisticsAsync(
        List<StatisticsAssessor> assessors, DateTimeOffset now, CancellationToken ct)
    {
        if (assessors.Count == 0) return [];
        var (week, month) = StatisticsPeriods(now);
        // PostgreSQL timestamptz comparisons use UTC parameters, independent of the host time zone.
        var ws = week.CurrentStart.ToUniversalTime();
        var wp = week.PreviousStart.ToUniversalTime();
        var we = week.PreviousEndExclusive.ToUniversalTime();
        var ms = month.CurrentStart.ToUniversalTime();
        var mp = month.PreviousStart.ToUniversalTime();
        var me = month.PreviousEndExclusive.ToUniversalTime();
        var wc = week.CurrentEndExclusive.ToUniversalTime();
        var mc = month.CurrentEndExclusive.ToUniversalTime();
        var earliest = wp < mp ? wp : mp;
        var ids = assessors.Select(a => a.Id).ToArray();

        // One grouped scalar query per page, not one query per assessor or a load of assignment entities.
        // Count sessions by scheduled start; legacy assignments without a schedule fall back to AssignedAt.
        // Completed sessions are a subset of the same calendar cohort; workload is independent of date.
        var counts = await StatisticsDb.VerificationAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.AssignedToUserId) && a.ReplacedAt == null &&
                (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue ||
                 a.Status == VerificationAssignmentStatus.Completed))
            .Select(a => new { a.AssignedToUserId, a.Status, CaseAt = a.ProjectVerification.ScheduledStartAt ?? a.AssignedAt })
            .Where(a => a.CaseAt >= earliest || a.Status != VerificationAssignmentStatus.Completed)
            .GroupBy(a => a.AssignedToUserId)
            .Select(g => new
            {
                Id = g.Key,
                WeekCurrent = g.Count(a => a.CaseAt >= ws && a.CaseAt < wc),
                WeekPrevious = g.Count(a => a.CaseAt >= wp && a.CaseAt < we),
                MonthCurrent = g.Count(a => a.CaseAt >= ms && a.CaseAt < mc),
                MonthPrevious = g.Count(a => a.CaseAt >= mp && a.CaseAt < me),
                CompletedWeekCurrent = g.Count(a => a.Status == VerificationAssignmentStatus.Completed && a.CaseAt >= ws && a.CaseAt < wc),
                CompletedWeekPrevious = g.Count(a => a.Status == VerificationAssignmentStatus.Completed && a.CaseAt >= wp && a.CaseAt < we),
                CompletedMonthCurrent = g.Count(a => a.Status == VerificationAssignmentStatus.Completed && a.CaseAt >= ms && a.CaseAt < mc),
                CompletedMonthPrevious = g.Count(a => a.Status == VerificationAssignmentStatus.Completed && a.CaseAt >= mp && a.CaseAt < me),
                Active = g.Count(a => a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue),
                Overdue = g.Count(a => a.Status == VerificationAssignmentStatus.Overdue)
            }).ToDictionaryAsync(g => g.Id, ct);

        return assessors.Select(a =>
        {
            var c = counts.GetValueOrDefault(a.Id);
            return new AssessorAssignmentStatisticsResponse(a.Id, a.FullName, StatisticsTimeZone, now.ToOffset(VietnamOffset),
                week, month, CompareCounts(c?.WeekCurrent ?? 0, c?.WeekPrevious ?? 0),
                CompareCounts(c?.MonthCurrent ?? 0, c?.MonthPrevious ?? 0),
                CompareCounts(c?.CompletedWeekCurrent ?? 0, c?.CompletedWeekPrevious ?? 0),
                CompareCounts(c?.CompletedMonthCurrent ?? 0, c?.CompletedMonthPrevious ?? 0),
                new(c?.Active ?? 0, c?.Overdue ?? 0));
        }).ToList();
    }
}
