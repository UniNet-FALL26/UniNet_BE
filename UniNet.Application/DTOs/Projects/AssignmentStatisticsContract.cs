namespace UniNet.Application;

public record AssignmentCountComparison(int CurrentCount, int PreviousCount, int Difference,
    decimal? GrowthPercentage);

public record AssignmentStatisticsPeriod(DateTimeOffset CurrentStart, DateTimeOffset CurrentEndExclusive,
    DateTimeOffset PreviousStart, DateTimeOffset PreviousEndExclusive);

// ActiveCount includes overdue assignments; OverdueCount is a subset.
public record AssignmentWorkload(int ActiveCount, int OverdueCount);

public record AssessorAssignmentStatisticsResponse(Guid AssessorId, string FullName, string TimeZone,
    DateTimeOffset AsOf, AssignmentStatisticsPeriod WeekPeriod, AssignmentStatisticsPeriod MonthPeriod,
    AssignmentCountComparison Weekly, AssignmentCountComparison Monthly,
    AssignmentCountComparison CompletedWeekly, AssignmentCountComparison CompletedMonthly,
    AssignmentWorkload Workload);

public record AssessorAssignmentStatisticsPage(int Page, int PageSize, int TotalItems, int TotalPages,
    List<AssessorAssignmentStatisticsResponse> Assessors);
