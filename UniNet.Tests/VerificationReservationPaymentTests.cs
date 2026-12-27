using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain.Enums;
using Xunit;

namespace UniNet.Tests;

public sealed partial class TransactionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AdminRecoveryChecksPaymentAndCapacity(bool refundPending, bool noCapacity)
    {
        await using var f = await Fixture.CreateAsync(includeLegacyEvidence: false);
        var checkout = await f.CheckoutAsync();
        f.Verification.ReservedUntil = DateTimeOffset.UtcNow.AddSeconds(-1);
        await f.Db.SaveChangesAsync();
        await new VerificationReservationTasks(f.Db).ExpireAsync(DateTimeOffset.UtcNow);
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        f.Other.Role = UniNet.Domain.AccountRole.Admin;
        if (noCapacity) f.Db.VerificatorAvailabilities.RemoveRange(await f.Db.VerificatorAvailabilities.ToListAsync());
        if (refundPending)
            f.Db.RefundTransactions.Add(new UniNet.Domain.Entities.RefundTransaction
            {
                TransactionId = checkout.Id, Amount = 37000, Status = PaymentStatus.Pending,
                Reason = "Refund requested", PaymentProvider = "PayOS"
            });
        await f.Db.SaveChangesAsync();
        var admin = new AdminProjectVerificationService(f.Db, f.Configuration);
        var request = new RecoverPaidBookingRequest(checkout.Id, "Verified delayed reconciliation; retain original slot");
        if (refundPending || noCapacity)
        {
            var error = await Assert.ThrowsAsync<ProjectVerificationException>(() =>
                admin.RecoverPaidBookingAsync(f.Verification.Id, f.Other.Id, request));
            Assert.Equal(refundPending ? "PAYMENT_NOT_RECOVERABLE" : "BOOKING_CAPACITY_UNAVAILABLE", error.Code);
            return;
        }
        var recovered = await admin.RecoverPaidBookingAsync(f.Verification.Id, f.Other.Id, request);
        Assert.Equal(VerificationBookingStatus.Confirmed, recovered.BookingStatus);
        Assert.NotNull(recovered.BookingConfirmedAt);
        var payment = await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id);
        Assert.Equal(PaymentStatus.Success, payment.Status);
        Assert.False(payment.RequiresReview);
        Assert.Null(payment.DiagnosticCode);
        Assert.Equal<short?>(80, (await f.Db.Transactions.SingleAsync()).AppliedCommissionRate);
        var repeated = await Assert.ThrowsAsync<ProjectVerificationException>(() =>
            admin.RecoverPaidBookingAsync(f.Verification.Id, f.Other.Id, request));
        Assert.Equal("BOOKING_RECOVERY_NOT_ALLOWED", repeated.Code);
    }

    [Fact]
    public async Task CheckoutRequiresLiveHoldAndUsesItsExactDeadline()
    {
        await using var f = await Fixture.CreateAsync();
        f.Verification.BookingStatus = VerificationBookingStatus.None;
        await f.Db.SaveChangesAsync();
        await Error("RESERVATION_REQUIRED", f.CheckoutAsync);
        Assert.Equal(0, f.Provider.CreateCalls);
        f.Verification.BookingStatus = VerificationBookingStatus.Held;
        await f.Db.SaveChangesAsync();
        f.Provider.OnCreate = r =>
        {
            Assert.Equal(f.Verification.ReservedUntil, r.ExpiresAt);
            return Task.FromResult(FakeProvider.Result(r.OrderCode, r.AmountVnd));
        };
        var checkout = await f.CheckoutAsync();
        Assert.Equal(f.Verification.ReservedUntil, checkout.ExpiredAt);
        Assert.Equal(f.Verification.ReservationId, (await f.Db.Transactions.SingleAsync()).VerificationReservationId);
    }

    [Fact]
    public async Task AdminCanReconcileExpiredCheckoutAndRecoverBookingWithoutWebhook()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        var now = DateTimeOffset.UtcNow;
        f.Verification.ReservedUntil = now.AddSeconds(-1);
        await f.Db.SaveChangesAsync();
        await new VerificationReservationTasks(f.Db).ExpireAsync(now);
        f.Provider.StatusResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);

        await Error("FORBIDDEN", () => f.Service.ReconcileForAdminAsync(f.Verification.Id, checkout.Id, f.Owner.Id));
        f.Other.Role = UniNet.Domain.AccountRole.Admin;
        await f.Db.SaveChangesAsync();
        await Error("TRANSACTION_NOT_FOUND", () => f.Service.ReconcileForAdminAsync(Guid.NewGuid(), checkout.Id, f.Other.Id));

        var payment = await f.Service.ReconcileForAdminAsync(f.Verification.Id, checkout.Id, f.Other.Id);
        Assert.Equal(PaymentStatus.Success, payment.Status);
        Assert.Equal(TransactionMapping.LatePaymentReview, payment.DiagnosticCode);
        var admin = new AdminProjectVerificationService(f.Db, f.Configuration);
        var booking = await admin.RecoverPaidBookingAsync(f.Verification.Id, f.Other.Id,
            new(checkout.Id, "Verified payment directly with PayOS"));
        Assert.Equal(VerificationBookingStatus.Confirmed, booking.BookingStatus);
        Assert.Single(await f.Db.VerificationAssignments.ToListAsync());
    }

    [Fact]
    public async Task SuccessfulPaymentConfirmsOnceAndDelayedExpiryCannotRevokeIt()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        Assert.Equal(VerificationBookingStatus.Held, f.Verification.BookingStatus);
        Assert.Equal<short?>(80, (await f.Db.Transactions.SingleAsync()).AppliedCommissionRate);
        f.Other.Role = UniNet.Domain.AccountRole.Admin;
        await f.Db.SaveChangesAsync();
        await new FinanceService(f.Db).SetVerificationCommissionAsync(f.Other.Id, new(60), default);
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        var confirmedAt = f.Verification.BookingConfirmedAt;
        Assert.NotNull(confirmedAt);
        Assert.Equal(VerificationBookingStatus.Confirmed, f.Verification.BookingStatus);
        Assert.Equal(confirmedAt, f.Verification.AssignmentEligibleAt);
        Assert.Equal(29_600m, (await f.Db.Transactions.SingleAsync()).VerificationAssessorAmount);
        Assert.Equal<short?>(80, (await f.Db.Transactions.SingleAsync()).AppliedCommissionRate);
        Assert.Empty(await f.Db.Set<UniNet.Domain.Entities.WalletEntry>().ToListAsync());
        await f.Service.HandlePayOSWebhookAsync(default);
        await new VerificationReservationTasks(f.Db).ExpireAsync(DateTimeOffset.UtcNow.AddDays(1));
        await f.Db.Entry(f.Verification).ReloadAsync();
        Assert.Equal(VerificationBookingStatus.Confirmed, f.Verification.BookingStatus);
        Assert.Equal(confirmedAt, f.Verification.BookingConfirmedAt);
        var error = await Assert.ThrowsAsync<ProjectVerificationException>(() => new ProjectVerificationService(f.Db, f.Configuration)
            .ScheduleMeetingAsync(f.Verification.Id, f.Owner.Id, new(f.Verification.ScheduledStartAt!.Value.AddHours(1),
                f.Verification.ScheduledEndAt!.Value.AddHours(1))));
        Assert.Equal("VERIFICATION_LOCKED", error.Code);
    }

    [Fact]
    public async Task PaymentPreservesNamedAssessorAndExistingOffGridReservation()
    {
        await using var f = await Fixture.CreateAsync();
        var window = await f.Db.VerificatorAvailabilities.SingleAsync();
        window.CreatedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(2).AddHours(10).AddMinutes(30), TimeSpan.Zero);
        f.Verification.ScheduledStartAt = start;
        f.Verification.ScheduledEndAt = start.AddHours(1);
        f.Verification.ReservedVerificatorUserId = window.UserId;
        var other = new UniNet.Domain.Account
        {
            Email = "other-assessor@payment.test", Role = UniNet.Domain.AccountRole.Assessor,
            Profile = new() { FullName = "Other assessor", Nickname = "Other assessor", VerificatorAvailabilities = [new()
                { StartAt = window.StartAt, EndAt = window.EndAt, CreatedAt = window.CreatedAt.AddDays(-1) }] }
        };
        f.Db.Accounts.Add(other);
        f.Db.AssessorSpecializations.Add(new() { Assessor = other.Profile!, SpecializationId = f.Project.SpecializationId!.Value });
        await f.Db.SaveChangesAsync();
        var checkout = await f.CheckoutAsync();
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        Assert.Equal(VerificationBookingStatus.Confirmed, f.Verification.BookingStatus);
        Assert.Equal(start, f.Verification.ScheduledStartAt);
        Assert.Equal(window.UserId, (await f.Db.VerificationAssignments.SingleAsync()).AssignedToUserId);
    }

    [Fact]
    public async Task ConfirmationAssignsEarliestMatchingAvailableAssessorAndAdminCanReplace()
    {
        await using var f = await Fixture.CreateAsync();
        var later = await f.Db.VerificatorAvailabilities.Include(a => a.User).SingleAsync();
        var registered = DateTimeOffset.UtcNow.AddDays(-1);
        later.CreatedAt = registered;
        var specializationId = f.Project.SpecializationId!.Value;
        void AddAssessor(string name, DateTimeOffset createdAt, bool matching, bool coversSlot)
        {
            var account = new UniNet.Domain.Account
            {
                Email = name + "@test.com", Role = UniNet.Domain.AccountRole.Assessor,
                Profile = new()
                {
                    FullName = name, Nickname = name, VerificatorAvailabilities = [new()
                    {
                        StartAt = later.StartAt,
                        EndAt = coversSlot ? later.EndAt : f.Verification.ScheduledStartAt!.Value,
                        CreatedAt = createdAt
                    }]
                }
            };
            f.Db.Accounts.Add(account);
            if (matching)
                f.Db.AssessorSpecializations.Add(new() { Assessor = account.Profile!, SpecializationId = specializationId });
        }
        AddAssessor("FirstEligible", registered.AddMinutes(-1), matching: true, coversSlot: true);
        AddAssessor("WrongSpecialization", registered.AddMinutes(-2), matching: false, coversSlot: true);
        AddAssessor("Unavailable", registered.AddMinutes(-3), matching: true, coversSlot: false);
        f.Other.Role = UniNet.Domain.AccountRole.Admin;
        await f.Db.SaveChangesAsync();

        var checkout = await f.CheckoutAsync();
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        await f.Service.HandlePayOSWebhookAsync(default);

        var assignment = await f.Db.VerificationAssignments.Include(a => a.AssignedToUser).SingleAsync();
        Assert.Equal("FirstEligible", assignment.AssignedToUser.FullName);
        Assert.Null(assignment.AdminId);
        var finance = new FinanceService(f.Db);
        Assert.Equal(29_600m, (await finance.WalletAsync(assignment.AssignedToUser.AccountId, default)).PendingBalance);
        Assert.Equal(0m, (await finance.WalletAsync(later.User.AccountId, default)).PendingBalance);
        var replacement = await new AssignmentService(f.Db).ReplaceVerificatorAsync(assignment.Id, f.Other.Id,
            new(later.UserId, "Manual replacement"));
        Assert.Equal(later.UserId, replacement.AssignedToUserId);
        Assert.Equal(f.Other.Profile!.Id, replacement.AdminId);
        Assert.Equal(VerificationAssignmentStatus.Cancelled, assignment.Status);
        Assert.Equal(0m, (await finance.WalletAsync(assignment.AssignedToUser.AccountId, default)).PendingBalance);
        Assert.Equal(29_600m, (await finance.WalletAsync(later.User.AccountId, default)).PendingBalance);
        Assert.Equal(37_000m, (await finance.SummaryAsync(f.Other.Id, default)).VerificationHeldAmount);
    }

    [Fact]
    public async Task ExpiredReservationRecordsLateMoneyWithoutConfirmingOrLosingCharge()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        f.Verification.ReservedUntil = DateTimeOffset.UtcNow.AddSeconds(-1);
        await f.Db.SaveChangesAsync();
        await new VerificationReservationTasks(f.Db).ExpireAsync(DateTimeOffset.UtcNow);
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        await f.Service.HandlePayOSWebhookAsync(default);
        var paid = await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id);
        Assert.Equal(PaymentStatus.Success, paid.Status);
        Assert.Equal(TransactionMapping.LatePaymentReview, paid.DiagnosticCode);
        Assert.True(paid.RequiresReview);
        Assert.Equal(VerificationBookingStatus.Expired, f.Verification.BookingStatus);
        Assert.Null(f.Verification.BookingConfirmedAt);
        Assert.Null(f.Verification.AssignmentEligibleAt);
        Assert.Single(await f.Db.Transactions.ToListAsync());
        Assert.Empty(await f.Db.RefundTransactions.ToListAsync());
    }

    [Fact]
    public async Task OldCheckoutCannotConfirmRenewedReservation()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        var oldToken = f.Verification.ReservationId;
        f.Provider.StatusResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Failed) with { AmountPaidVnd = 0 };
        await f.Service.ReconcileAsync(checkout.Id, f.Owner.Id);
        f.Verification.ReservationId = Guid.NewGuid();
        f.Verification.ReservedUntil = DateTimeOffset.UtcNow.AddMinutes(30);
        await f.Db.SaveChangesAsync();
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        Assert.Equal(VerificationBookingStatus.Held, f.Verification.BookingStatus);
        Assert.NotEqual(oldToken, f.Verification.ReservationId);
        Assert.Equal(TransactionMapping.LatePaymentReview,
            (await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id)).DiagnosticCode);
    }

    [Fact]
    public async Task MissingEvidenceDoesNotBlockCheckoutAndConfirmation()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        f.Configuration["EvidenceModeration:PolicyVersion"] = "changed";
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        var paid = await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id);
        Assert.Equal(PaymentStatus.Success, paid.Status);
        Assert.Null(paid.DiagnosticCode);
        Assert.Equal(VerificationBookingStatus.Confirmed, f.Verification.BookingStatus);
        Assert.NotNull(f.Verification.BookingConfirmedAt);
        await f.Service.HandlePayOSWebhookAsync(default);
        Assert.Single(await f.Db.Transactions.ToListAsync());
        var assignment = Assert.Single(await f.Db.VerificationAssignments.ToListAsync());
        Assert.Null(assignment.AdminId);
        Assert.Equal(f.Verification.ReservedVerificatorUserId, assignment.AssignedToUserId);
        Assert.Empty(await f.Db.RefundTransactions.ToListAsync());
    }

    [Fact]
    public async Task IncompleteProjectStillCannotCheckoutOrConfirmPayment()
    {
        await using var f = await Fixture.CreateAsync();
        f.Project.Status = ProjectStatus.Active;
        await f.Db.SaveChangesAsync();
        await Error("PROJECT_NOT_COMPLETED", f.CheckoutAsync);
        Assert.Equal(0, f.Provider.CreateCalls);
        f.Project.Status = ProjectStatus.Completed;
        await f.Db.SaveChangesAsync();
        var checkout = await f.CheckoutAsync();
        f.Project.Status = ProjectStatus.Active;
        await f.Db.SaveChangesAsync();
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        var paid = await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id);
        Assert.Equal(PaymentStatus.Success, paid.Status);
        Assert.Equal(TransactionMapping.BookingPaymentReview, paid.DiagnosticCode);
        Assert.Equal(VerificationBookingStatus.Held, f.Verification.BookingStatus);
        Assert.Null(f.Verification.BookingConfirmedAt);
    }

    [Fact]
    public async Task CancellationDuringProviderCallCannotConfirmBooking()
    {
        await using var f = await Fixture.CreateAsync();
        f.Provider.OnCreate = async r =>
        {
            await new ProjectVerificationService(f.Db, f.Configuration).CancelAsync(f.Verification.Id, f.Owner.Id, new("Cannot attend"));
            return FakeProvider.Result(r.OrderCode, r.AmountVnd, PaymentStatus.Success);
        };
        var paid = await f.CheckoutAsync();
        Assert.Equal(PaymentStatus.Success, paid.Status);
        Assert.True(paid.RequiresReview);
        Assert.Equal(VerificationBookingStatus.Cancelled, f.Verification.BookingStatus);
        Assert.Null(f.Verification.BookingConfirmedAt);
    }

    [Fact]
    public async Task PaymentCannotConfirmWhenCapacityWasReducedDuringCheckout()
    {
        await using var f = await Fixture.CreateAsync();
        var checkout = await f.CheckoutAsync();
        var staff = await f.Db.Accounts.SingleAsync(a => a.Role == UniNet.Domain.AccountRole.Assessor);
        staff.Status = UniNet.Domain.AccountStatus.Suspended;
        await f.Db.SaveChangesAsync();
        f.Provider.WebhookResult = FakeProvider.Result(checkout.ProviderOrderCode!, 37000, PaymentStatus.Success);
        await f.Service.HandlePayOSWebhookAsync(default);
        Assert.Equal(TransactionMapping.BookingPaymentReview,
            (await f.Service.GetAsync(f.Verification.Id, checkout.Id, f.Owner.Id)).DiagnosticCode);
        Assert.Equal(VerificationBookingStatus.Held, f.Verification.BookingStatus);
    }
}
