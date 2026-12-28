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
    private static async Task<(Guid Case, Guid Assignment, UserProfile Staff)> PrepareFinalReportAsync(Fixture f)
    {
        f.Other.Role = AccountRole.Admin; await f.Db.SaveChangesAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.PayAsync(id, f.Owner);
        var staff = await f.Db.UserProfiles.Include(p => p.Account).SingleAsync(p => p.Account.Role == AccountRole.Assessor);
        var assignment = await new AssignmentService(f.Db, f.Configuration).CreateAsync(f.Other.Id, new(id, staff.Id));
        var v = await f.Db.ProjectVerifications.SingleAsync();
        v.ScheduledStartAt = DateTimeOffset.UtcNow.AddHours(-3); v.ScheduledEndAt = DateTimeOffset.UtcNow.AddHours(-1);
        v.MeetingStartAt = DateTimeOffset.UtcNow.AddHours(-2); v.MeetingEndAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await f.Db.SaveChangesAsync();
        return (id, assignment.Id, staff);
    }

    private static SubmitReportRequest FinalReport(Guid assignment, ProjectVerificationStatus outcome = ProjectVerificationStatus.Verified)
        => new(assignment, "Reviewed task evidence and meeting", "Recommended next steps", outcome,
            AssessmentTestData.Complete(outcome == ProjectVerificationStatus.Verified ? 80 : 40));

    [Theory]
    [InlineData(ProjectVerificationStatus.Verified, true)]
    [InlineData(ProjectVerificationStatus.Failed, true)]
    [InlineData(ProjectVerificationStatus.Verified, false)]
    public async Task FinalReportCreditsCommissionOnlyForAnEligiblePayment(ProjectVerificationStatus outcome, bool eligible)
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var payment = await f.Db.Transactions.SingleAsync();
        payment.Amount = 100_001;
        payment.VerificationAssessorAmount = 50_001;
        payment.AppliedCommissionRate = null; // Historical amount must be preserved without inventing its original rate.
        if (!eligible) payment.FailureReason = "PAYMENT_UNDER_REVIEW";
        await f.Db.SaveChangesAsync();
        var finance = new FinanceService(f.Db);
        Assert.Equal(80, (await finance.GetVerificationCommissionAsync(f.Other.Id, default)).AssessorRate);
        Assert.Equal(70, (await finance.SetVerificationCommissionAsync(f.Other.Id, new(30), default)).UninetRate);
        var service = new ReportService(f.Db);

        Assert.Empty(await f.Db.Set<WalletEntry>().ToListAsync());
        var pending = await finance.HistoryAsync(data.Staff.AccountId, default);
        Assert.Equal(eligible ? 50_001m : 0m, pending.Balance.PendingBalance);
        Assert.Equal(0m, pending.Balance.Available);
        Assert.Equal(eligible ? 1 : 0, pending.PendingIncomes.Count);
        Assert.Equal(100_001m, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
        Assert.Equal("INSUFFICIENT_BALANCE", (await Assert.ThrowsAsync<AuthException>(() => finance.RequestAsync(
            data.Staff.AccountId, new(Guid.NewGuid(), 1, "Bank", "123", "Owner"), default))).Code);
        await service.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment, outcome));
        f.Db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<ReportException>(() =>
            service.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment, outcome)));
        var entries = await f.Db.Set<WalletEntry>().ToListAsync();
        if (eligible)
        {
            var entry = Assert.Single(entries);
            Assert.Equal(data.Staff.AccountId, entry.AccountId);
            Assert.Equal(50_001m, entry.Amount);
            Assert.Equal($"VERIFICATION-COMMISSION:{data.Case:D}".ToUpperInvariant(), entry.SourceReference);
        }
        else Assert.Empty(entries);
        var completed = await finance.HistoryAsync(data.Staff.AccountId, default);
        Assert.Equal(0m, completed.Balance.PendingBalance);
        Assert.Equal(eligible ? 50_001m : 0m, completed.Balance.Available);
        Assert.Empty(completed.PendingIncomes);
        Assert.Null((await f.Db.Transactions.SingleAsync()).AppliedCommissionRate);
        Assert.Equal(eligible ? 0m : 100_001m, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
        Assert.Equal(eligible ? 50_000m : 0m,
            (await finance.SummaryAsync(f.Other.Id, default)).VerificationPlatformRevenue);
    }

    [Fact]
    public async Task ExcessRefundDoesNotReduceAssessmentCommissionOrServiceRevenue()
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var payment = await f.Db.Transactions.SingleAsync();
        var fee = payment.Amount;
        var commission = payment.VerificationAssessorAmount!.Value;
        payment.PaidAmount = fee + 5000;
        var refund = new RefundTransaction
        {
            TransactionId = payment.Id, Amount = 5000, Status = PaymentStatus.Pending,
            Approval = RefundApproval.Pending, Reason = "VERIFICATION_OVERPAYMENT",
            RequestSource = RefundRequestSource.System, PaymentProvider = "Manual"
        };
        f.Db.RefundTransactions.Add(refund);
        await f.Db.SaveChangesAsync();
        var finance = new FinanceService(f.Db);
        Assert.Equal(commission, (await finance.WalletAsync(data.Staff.AccountId, default)).PendingBalance);
        await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        var summary = await finance.SummaryAsync(f.Other.Id, default);
        Assert.Equal(fee + 5000, summary.PaymentsReceived);
        Assert.Equal(5000m, summary.VerificationHeldAmount);
        Assert.Equal(fee - commission, summary.VerificationPlatformRevenue);
        Assert.Equal(commission, (await finance.WalletAsync(data.Staff.AccountId, default)).Available);
        (await f.Db.RefundTransactions.SingleAsync()).Status = PaymentStatus.Success;
        await f.Db.SaveChangesAsync();
        Assert.Equal(0m, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
    }

    [Fact]
    public async Task CancelledVerificationRemainsHeldUntilRefundActuallySucceeds()
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var finance = new FinanceService(f.Db);
        var payment = await f.Db.Transactions.SingleAsync();
        var verification = await f.Db.ProjectVerifications.SingleAsync();
        var assignment = await f.Db.VerificationAssignments.SingleAsync();
        Assert.True((await finance.WalletAsync(data.Staff.AccountId, default)).PendingBalance > 0);
        verification.Status = ProjectVerificationStatus.Cancelled;
        verification.BookingStatus = VerificationBookingStatus.Cancelled;
        assignment.Status = VerificationAssignmentStatus.Cancelled;
        var refund = new RefundTransaction { TransactionId = payment.Id, Amount = payment.Amount, Status = PaymentStatus.Pending, Reason = "Cancelled", PaymentProvider = "Manual" };
        f.Db.RefundTransactions.Add(refund);
        await f.Db.SaveChangesAsync();
        Assert.Equal(0m, (await finance.WalletAsync(data.Staff.AccountId, default)).PendingBalance);
        Assert.Equal(payment.Amount, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
        refund.Status = PaymentStatus.Success;
        await f.Db.SaveChangesAsync();
        Assert.Equal(0m, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
        Assert.Empty(await f.Db.Set<WalletEntry>().ToListAsync());
    }

    [Theory]
    [InlineData(ProjectVerificationStatus.Verified)]
    [InlineData(ProjectVerificationStatus.Failed)]
    public async Task ReportSubmitsOnceAndFinalizesCaseWithoutAdminReview(ProjectVerificationStatus outcome)
    {
        await using var f = await Fixture.CreateAsync(passed: false); var data = await PrepareFinalReportAsync(f);
        var service = new ReportService(f.Db);
        var result = await service.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment, outcome));
        f.Db.ChangeTracker.Clear();
        var v = await f.Db.ProjectVerifications.SingleAsync(); var a = await f.Db.VerificationAssignments.SingleAsync();
        Assert.Equal(outcome, v.Status); Assert.NotNull(v.FinalizedAt); Assert.Equal(data.Staff.Id, v.FinalizedByUserId);
        Assert.Equal(VerificationAssignmentStatus.Completed, a.Status); Assert.NotNull(a.CompletedAt);
        Assert.Equal(data.Case, (await f.Db.VerificationReports.SingleAsync()).ProjectVerificationId);
        Assert.Equal(result.Id, (await service.GetCurrentAsync(data.Assignment, f.Owner.Id)).Id);
        Assert.Equal(result.Findings, (await service.GetDetailAsync(result.Id, f.Other.Id)).Findings);
        var audit = await f.Db.ReportAuditLogs.SingleAsync(); Assert.Equal("Submitted", audit.Action);
        Assert.DoesNotContain(f.Db.Model.GetEntityTypes(), e => e.ClrType.Name == "VerificationAdminAction");
        var error = await Assert.ThrowsAsync<ReportException>(() => service.SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment)));
        Assert.Equal("REPORT_EXISTS", error.Code); Assert.Single(await f.Db.VerificationReports.ToListAsync());
        Assert.Empty(await f.Db.RefundTransactions.ToListAsync());
        Assert.Empty(await f.Db.ProjectModerations.ToListAsync());
    }

    [Fact]
    public async Task OngoingMeetingAllowsReportSubmission()
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        (await f.Db.ProjectVerifications.SingleAsync()).MeetingEndAt = null; await f.Db.SaveChangesAsync();
        var result = await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        f.Db.ChangeTracker.Clear();
        var verification = await f.Db.ProjectVerifications.SingleAsync();
        Assert.Equal(result.Id, (await f.Db.VerificationReports.SingleAsync()).Id);
        Assert.Equal(ProjectVerificationStatus.Verified, verification.Status);
        Assert.NotNull(verification.FinalizedAt);
        Assert.Null(verification.MeetingEndAt);
        Assert.Equal(VerificationAssignmentStatus.Completed, (await f.Db.VerificationAssignments.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnstartedMeetingAndUnassignedStaffCannotSubmitReport(bool futureStart)
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        var verification = await f.Db.ProjectVerifications.SingleAsync();
        verification.MeetingStartAt = futureStart ? DateTimeOffset.UtcNow.AddHours(1) : null;
        verification.MeetingEndAt = null; await f.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<ReportException>(() => new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment)));
        Assert.Equal("MEETING_NOT_STARTED", error.Code);
        var stranger = Fixture.Account("Stranger", AccountRole.Assessor); f.Db.Accounts.Add(stranger); await f.Db.SaveChangesAsync();
        error = await Assert.ThrowsAsync<ReportException>(() => new ReportService(f.Db).SubmitAsync(stranger.Id, FinalReport(data.Assignment)));
        Assert.Equal("ASSIGNMENT_NOT_FOUND", error.Code);
        Assert.Empty(await f.Db.ReportAuditLogs.ToListAsync());
    }

    [Fact]
    public async Task SuitableReplacementStaffCanBeListedDuringMeeting()
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        var next = f.AddMatchingAssessor("Replacement candidate");
        (await f.Db.ProjectVerifications.SingleAsync()).MeetingEndAt = null;
        await f.Db.SaveChangesAsync();
        var service = new AssignmentService(f.Db, f.Configuration);
        var candidates = await service.GetSuitableVerificatorsAsync(data.Case, f.Other.Id, data.Assignment);
        Assert.Contains(candidates, p => p.UserId == next.Profile!.Id);
        Assert.DoesNotContain(candidates, p => p.UserId == data.Staff.Id);
        var error = await Assert.ThrowsAsync<AssignmentException>(() =>
            service.GetSuitableVerificatorsAsync(data.Case, f.Other.Id, Guid.NewGuid()));
        Assert.Equal("ASSIGNMENT_NOT_FOUND", error.Code);
    }

    [Fact]
    public async Task ReplacedStaffCannotSubmitButNewStaffCanFinishAfterMeeting()
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        var next = f.AddMatchingAssessor("NewStaff"); await f.Db.SaveChangesAsync();
        var replacement = await new AssignmentService(f.Db, f.Configuration).ReplaceVerificatorAsync(data.Assignment, f.Other.Id,
            new(next.Profile!.Id, "Reassign before report"));
        var error = await Assert.ThrowsAsync<ReportException>(() => new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment)));
        Assert.Equal("ASSIGNMENT_LOCKED", error.Code);
        await new ReportService(f.Db).SubmitAsync(next.Id, FinalReport(replacement.Id));
        var original = await f.Db.VerificationAssignments.Include(a => a.ReplacedBy).SingleAsync(a => a.Id == data.Assignment);
        Assert.Equal(replacement.Id, original.ReplacedBy!.Id); Assert.Equal(f.Other.Profile!.Id, original.AdminId);
        Assert.Equal("Reassign before report", original.ReplacementReason);
    }

    [Fact]
    public async Task DatabaseRejectsSecondReportForSameCaseAndMismatchedCaseLinks()
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        var another = new VerificationAssignment { Id = Guid.NewGuid(), ProjectVerificationId = data.Case,
            AssignedToUserId = data.Staff.Id, AdminId = f.Other.Profile!.Id };
        f.Db.VerificationAssignments.Add(another); await f.Db.SaveChangesAsync();
        f.Db.VerificationReports.Add(new() { Id = Guid.NewGuid(), AssignmentId = another.Id,
            ProjectVerificationId = data.Case, Summary = "Duplicate" });
        await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
        f.Db.ChangeTracker.Clear();
        var differentCase = (await f.CreateVerificationAsync()).Verification.Id;
        f.Db.VerificationReports.Add(new() { Id = Guid.NewGuid(), AssignmentId = another.Id,
            ProjectVerificationId = differentCase, Summary = "Wrong case association" });
        await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task SubmittedReportRemainsImmutableWithoutHistoricalEntities()
    {
        await using var f = await Fixture.CreateAsync(); var data = await PrepareFinalReportAsync(f);
        await new ReportService(f.Db).SubmitAsync(data.Staff.AccountId, FinalReport(data.Assignment));
        var stored = await f.Db.VerificationReports.SingleAsync(); stored.Summary = "Changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
        f.Db.ChangeTracker.Clear(); stored = await f.Db.VerificationReports.SingleAsync(); f.Db.VerificationReports.Remove(stored);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
        Assert.DoesNotContain(f.Db.Model.GetEntityTypes(), e => e.ClrType.Name == "VerificationReportVersion");
    }

    [Fact]
    public async Task DeadlineAndRefundWorkersRunWithoutNotificationTableAndKeepSystemAudit()
    {
        await using var f = await Fixture.CreateAsync(); var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.PayAsync(id, f.Owner);
        var now = DateTimeOffset.UtcNow;
        (await f.Db.ProjectVerifications.SingleAsync()).AssignmentEligibleAt = now.AddHours(-24);
        await f.Db.SaveChangesAsync(); await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE Notifications");
        await new VerificationDeadlineTasks(f.Db, f.Configuration).RefundTimeoutsAsync(now, default);
        var refund = await f.Db.RefundTransactions.SingleAsync();
        Assert.Equal(RefundRequestSource.System, refund.RequestSource); Assert.Null(refund.RequestedByUserId);
        Assert.Equal(now, refund.RequestedAt);
        await new VerificationRefundTasks(f.Db, new ManualRefundProvider()).RunAsync(now, default);
        refund = await f.Db.RefundTransactions.SingleAsync();
        Assert.Equal(PaymentStatus.Pending, refund.Status); Assert.Equal("MANUAL_REFUND_REQUIRED", refund.FailureReason);
        Assert.Equal(RefundRequestSource.System, refund.RequestSource);
    }

    [Fact]
    public async Task OverdueEscalationAndReplacementRunWithoutNotificationTable()
    {
        await using var f = await Fixture.CreateAsync(); var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.PayAsync(id, f.Owner); var now = DateTimeOffset.UtcNow;
        await PrepareOverdueAsync(f, id, now.AddHours(-48));
        f.AddMatchingAssessor("Replacement"); await f.Db.SaveChangesAsync();
        await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE Notifications");
        var tasks = new VerificationDeadlineTasks(f.Db, f.Configuration);
        await tasks.MarkOverdueAndEscalateAsync(now, default); await tasks.MarkOverdueAndEscalateAsync(now.AddHours(24), default);
        Assert.Equal(2, await f.Db.VerificationAssignments.CountAsync());
        var old = await f.Db.VerificationAssignments.SingleAsync(a => a.ReplacedAt != null);
        Assert.NotNull(old.OverdueMarkedAt); Assert.NotNull(old.EscalatedAt);
    }
}
