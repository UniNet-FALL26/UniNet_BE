using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Infrastructure.Data;
using Xunit;
using Microsoft.AspNetCore.Authorization;
using UniNet.API.Controllers;

namespace UniNet.Tests;

public sealed class FinanceWalletTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private UniNetDbContext db = null!;
    private FinanceService service = null!;
    private readonly Account owner = Make(AccountRole.Assessor);
    private readonly Account accountant = Make(AccountRole.Accountant);
    private readonly Account moderator = Make(AccountRole.Moderator);
    private static Account Make(AccountRole role) => new() { Email = Guid.NewGuid() + "@finance.test", Role = role, PasswordHash = "fixture", Profile = new() { FullName = role.ToString() } };
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync(); db.Accounts.AddRange(owner, accountant, moderator); await db.SaveChangesAsync(); service = new(db);
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    private async Task Credit(decimal amount = 1000) => await service.CreditAsync(accountant.Id, new(owner.Id, amount, "INCOME-001", "Project income"), default);
    private WithdrawalRequest Request(decimal amount = 600) => new(Guid.NewGuid(), amount, "Bank", "123456", "OWNER");

    [Fact]
    public async Task FinanceExportIncludesAllRowsAndRespectsPermissionsAndPeriod()
    {
        for (var i = 0; i < 35; i++)
            await service.CreditAsync(accountant.Id, new(owner.Id, 100, $"REPORT-{i}", "=SUM(1,2)"), default);
        var report = await service.ExportReportAsync(accountant.Id, null, null, null);
        Assert.Equal(6, report.Count);
        Assert.Equal("Tổng quan", report[0].Name);
        Assert.All(report.Skip(1), sheet =>
        {
            Assert.DoesNotContain(sheet.Headers, header => header.StartsWith("Mã") || header == "Tham chiếu");
            Assert.All(sheet.Rows, row => Assert.Equal(sheet.Headers.Length, row.Length));
        });
        Assert.Equal(35, report.Single(s => s.Name == "Biến động ví").Rows.Count);
        Assert.All(report.Single(s => s.Name == "Biến động ví").Rows, row => Assert.Equal("Ghi nhận ví", row[2]));
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(UniNet.API.Services.FinanceWorkbook.Create(report)));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        using var stream = archive.GetEntry("xl/worksheets/sheet6.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(stream);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(36, xml.Descendants(ns + "row").Count());
        Assert.Empty(xml.Descendants(ns + "f"));
        Assert.Contains(xml.Descendants(ns + "t"), e => e.Value == "=SUM(1,2)");
        Assert.DoesNotContain(xml.Descendants(ns + "t"), e => e.Value.StartsWith("REPORT-"));
        var past = await service.ExportReportAsync(accountant.Id, new DateOnly(2000,1,1), new DateOnly(2000,1,2), null);
        Assert.Empty(past.Single(s => s.Name == "Biến động ví").Rows);
        var ads = await service.ExportReportAsync(accountant.Id, null, null, FinanceTransactionType.Advertisement);
        Assert.Empty(ads.Single(s => s.Name == "Biến động ví").Rows);
        Assert.Empty(ads.Single(s => s.Name == "Rút tiền").Rows);
        await Assert.ThrowsAsync<ProjectVerificationException>(() => service.ExportReportAsync(moderator.Id,null,null,null));
        await Assert.ThrowsAsync<AuthException>(() => service.ExportReportAsync(accountant.Id,new DateOnly(2026,1,2),new DateOnly(2026,1,1),null));
    }

    [Fact]
    public async Task FinanceReportIncludesRefundCompletedInDifferentPeriodAndPartialActualPayment()
    {
        var package = new Package { Id = Guid.NewGuid(), Code = "EXPORT_TEST", Name = "Gói thử", Price = 1000 };
        var paid = new DateTimeOffset(2026,12,1,0,30,0,TimeSpan.FromHours(7));
        var payment = new Transaction { Id = Guid.NewGuid(), UserId = owner.Profile!.Id, Package = package, Amount = 1000,
            PaidAmount = 600, PaidAt = paid, Status = UniNet.Domain.Enums.PaymentStatus.Pending, CreatedAt = paid.AddDays(-1), UpdatedAt = paid };
        var refund = new RefundTransaction { Id = Guid.NewGuid(), Transaction = payment, Amount = 100,
            Status = UniNet.Domain.Enums.PaymentStatus.Success, PaymentProvider = "PayOS", Reason = "Hoàn tiền thử",
            CreatedAt = paid, CompletedAt = paid.AddDays(1), UpdatedAt = paid.AddDays(1) };
        db.AddRange(payment, refund); await db.SaveChangesAsync();
        var dec1 = await service.ExportReportAsync(accountant.Id, new DateOnly(2026,12,1), new DateOnly(2026,12,1), null);
        var row = Assert.Single(dec1.Single(s => s.Name == "Giao dịch thanh toán").Rows);
        Assert.Equal(600m, row[5]); Assert.Equal(400m, row[6]);
        var dec2 = await service.ExportReportAsync(accountant.Id, new DateOnly(2026,12,2), new DateOnly(2026,12,2), null);
        Assert.Empty(dec2.Single(s => s.Name == "Giao dịch thanh toán").Rows);
        Assert.Single(dec2.Single(s => s.Name == "Hoàn tiền").Rows);
        Assert.Equal(100m, dec2[0].Rows.Single(r => (string?)r[0] == "Tiền hoàn trả thành công theo kỳ")[1]);
    }
    [Fact]
    public void ExcelPreservesLargeVndAsExactText()
    {
        var report = new FinanceReportSheet("Tổng quan", ["Tiền"], [new object?[] { 9007199254740993m }]);
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(UniNet.API.Services.FinanceWorkbook.Create([report])));
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(stream);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Contains(xml.Descendants(ns + "t"), e => e.Value == "9007199254740993");
    }
    [Theory]
    [InlineData(AccountRole.Student)]
    [InlineData(AccountRole.Partner)]
    [InlineData(AccountRole.Verifier)]
    [InlineData(AccountRole.Moderator)]
    [InlineData(AccountRole.Accountant)]
    [InlineData(AccountRole.Admin)]
    public async Task WalletEligibilityRejectsNonAssessorOwners(AccountRole role)
    {
        var account = Make(role); db.Add(account); await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<AuthException>(() => service.HistoryAsync(account.Id, default));
        Assert.Equal(403, error.Status);
        await Assert.ThrowsAsync<AuthException>(() => service.RequestAsync(account.Id, Request(), default));
        await Assert.ThrowsAsync<AuthException>(() => service.CreditAsync(accountant.Id, new(account.Id, 100, "ROLE-TEST", "Income"), default));
    }

    [Fact]
    public async Task WalletEligibilityAllowsOnlyActiveAssessorAndRecipientLookupMatches()
    {
        var assessor = Make(AccountRole.Assessor); var student = Make(AccountRole.Student); var partner = Make(AccountRole.Partner);
        db.AddRange(assessor, student, partner); await db.SaveChangesAsync();
        Assert.Equal(0, (await service.HistoryAsync(assessor.Id, default)).Balance.Available);
        var recipients = await service.RecipientsAsync(accountant.Id, "@finance.test", default);
        Assert.Contains(recipients, item => item.AccountId == assessor.Id);
        Assert.DoesNotContain(recipients, item => item.AccountId == student.Id || item.AccountId == partner.Id);
        assessor.Status = AccountStatus.Suspended; await db.SaveChangesAsync();
        Assert.Equal(403, (await Assert.ThrowsAsync<AuthException>(() => service.HistoryAsync(assessor.Id, default))).Status);
    }

    [Fact]
    public void WalletControllerRequiresAuthenticationAndDelegatesCurrentRoleCheckToService()
    {
        var attribute = (AuthorizeAttribute)Assert.Single(typeof(WalletController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        Assert.Null(attribute.Roles);
        Assert.Empty(typeof(WalletController).GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
    }

    [Fact]
    public async Task ReservationsPreventOverdrawAndCancellationReleasesThem()
    {
        await Credit(); var withdrawal = await service.RequestAsync(owner.Id, Request(), default);
        Assert.Equal(400, (await service.WalletAsync(owner.Id, default)).Available);
        await Assert.ThrowsAsync<AuthException>(() => service.RequestAsync(owner.Id, Request(500), default));
        await service.CancelAsync(owner.Id, withdrawal.Id, default);
        Assert.Equal(1000, (await service.WalletAsync(owner.Id, default)).Available);
        await Assert.ThrowsAsync<AuthException>(() => service.CancelAsync(moderator.Id, withdrawal.Id, default));
    }

    [Fact]
    public async Task DurableIdempotencyRejectsChangedPayloadAndDuplicateCredit()
    {
        await Credit(); await Credit();
        await service.CreditAsync(accountant.Id, new(owner.Id, 1000, "income-001", "Project income"), default);
        await Assert.ThrowsAsync<AuthException>(() => service.CreditAsync(accountant.Id, new(owner.Id, 1, "withdrawal:reserved", "Invalid namespace"), default));
        Assert.Equal(1000, (await service.WalletAsync(owner.Id, default)).Balance);
        await Assert.ThrowsAsync<AuthException>(() => service.CreditAsync(accountant.Id, new(owner.Id, 2000, "INCOME-001", "Project income"), default));
        var request = Request(); var first = await service.RequestAsync(owner.Id, request, default);
        await service.CancelAsync(owner.Id, first.Id, default);
        Assert.Equal(first.Id, (await service.RequestAsync(owner.Id, request, default)).Id);
        await Assert.ThrowsAsync<AuthException>(() => service.RequestAsync(owner.Id, request with { Amount = 700 }, default));
    }

    [Fact]
    public async Task ManualPayoutRequiresOrderAndDebitsExactlyOnce()
    {
        await Credit(); var w = await service.RequestAsync(owner.Id, Request(), default);
        await Assert.ThrowsAsync<AuthException>(() => service.ConfirmAsync(accountant.Id, w.Id, new("BANK-ACCOUNT", "TX-001"), default));
        await service.ReviewAsync(accountant.Id, w.Id, new(true, "Approved"), default);
        await service.OrderAsync(accountant.Id, w.Id, default);
        await Assert.ThrowsAsync<AuthException>(() => service.ReviewAsync(accountant.Id, w.Id, new(false, "Reject"), default));
        await service.ConfirmAsync(accountant.Id, w.Id, new("BANK-ACCOUNT", "TX-001"), default);
        await service.ConfirmAsync(accountant.Id, w.Id, new("BANK-ACCOUNT", "TX-001"), default);
        Assert.Equal(400, (await service.WalletAsync(owner.Id, default)).Balance);
        Assert.Single(await db.Set<WalletEntry>().Where(e => e.WithdrawalId == w.Id).ToListAsync());
        await Assert.ThrowsAsync<AuthException>(() => service.ConfirmAsync(accountant.Id, w.Id, new("BANK-ACCOUNT", "TX-OTHER"), default));
    }

    [Fact]
    public async Task RoleScopeAndRevocationAreEnforcedAtBackend()
    {
        db.Set<NotificationPermissionOverride>().Add(new() { AccountId = moderator.Id, Permission = NotificationPermissionPolicy.WalletCredit, IsGranted = true });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ProjectVerificationException>(() => service.CreditAsync(moderator.Id, new(owner.Id, 100, "x", "reason"), default));
        db.Set<NotificationPermissionOverride>().Add(new() { AccountId = accountant.Id, Permission = NotificationPermissionPolicy.WalletCredit, IsGranted = false });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ProjectVerificationException>(() => Credit());
    }

    [Fact]
    public async Task RejectionAfterApprovalPreservesOriginalDecision()
    {
        await Credit(); var w = await service.RequestAsync(owner.Id, Request(), default);
        await service.ReviewAsync(accountant.Id, w.Id, new(true, "Original approval"), default);
        var originalTime = w.ReviewedAt;
        await service.ReviewAsync(accountant.Id, w.Id, new(false, "Recipient incorrect"), default);
        Assert.Equal("Original approval", w.ReviewReason); Assert.Equal(originalTime, w.ReviewedAt);
        Assert.Equal("Recipient incorrect", w.RejectionReason); Assert.Equal(accountant.Id, w.RejectedBy);
        Assert.Equal(1000, (await service.WalletAsync(owner.Id, default)).Available);
    }

    [Fact]
    public async Task RefundRequiresAnotherReviewerAndCannotOverspendReservedPayment()
    {
        var reviewer = Make(AccountRole.Admin); db.Add(reviewer);
        var package = new Package { Id = Guid.NewGuid(), Code = "FINANCE_TEST", Name = "Service", Price = 1000, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var payment = new UniNet.Domain.Entities.Transaction { Id = Guid.NewGuid(), UserId = owner.Profile!.Id, Package = package, Amount = 1000, Status = UniNet.Domain.Enums.PaymentStatus.Success, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.Add(payment); await db.SaveChangesAsync();
        var refund = await service.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 600, "Refund requested"), default);
        await Assert.ThrowsAsync<AuthException>(() => service.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 500, "Too much"), default));
        await Assert.ThrowsAsync<AuthException>(() => service.ReviewRefundAsync(accountant.Id, refund.Id, new(true, "Self approval"), default));
        await Assert.ThrowsAsync<AuthException>(() => service.ConfirmRefundAsync(accountant.Id, refund.Id, new("BANK", "TX"), default));
        await service.ReviewRefundAsync(reviewer.Id, refund.Id, new(true, "Checked"), default);
        await service.ConfirmRefundAsync(accountant.Id, refund.Id, new("BANK", "TX"), default);
        await service.ConfirmRefundAsync(accountant.Id, refund.Id, new("BANK", "TX"), default);
        Assert.Equal(600, (await service.SummaryAsync(accountant.Id, default)).RefundsPaid);
        Assert.Equal(0, (await service.WalletAsync(owner.Id, default)).Balance);
        Assert.Equal(UniNet.Domain.Enums.PaymentStatus.Success, payment.Status);
    }

    [Fact]
    public async Task FailedTimeoutRefundRemainsReservedButRejectedReviewReleasesReservation()
    {
        var reviewer = Make(AccountRole.Admin); db.Add(reviewer);
        var package = new Package { Id = Guid.NewGuid(), Code = "RESERVE_TEST", Name = "Service", Price = 1000, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var payment = new UniNet.Domain.Entities.Transaction { Id = Guid.NewGuid(), UserId = owner.Profile!.Id, Package = package, Amount = 1000, Status = UniNet.Domain.Enums.PaymentStatus.Success, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.Add(payment); db.Add(new RefundTransaction { Id = Guid.NewGuid(), Transaction = payment, Amount = 300, Status = UniNet.Domain.Enums.PaymentStatus.Failed, Reason = VerificationDeadlineTasks.AssignmentTimeout, PaymentProvider = "Manual", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AuthException>(() => service.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 800, "Too much"), default));
        var refund = await service.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 700, "Reserve"), default);
        await service.ReviewRefundAsync(reviewer.Id, refund.Id, new(false, "Rejected"), default);
        await service.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 700, "Replacement"), default);
    }
    [Fact]
    public async Task PayOSRefundRequiresMatchingDestinationAndAmountAndDoesNotStoreDestination()
    {
        var reviewer = Make(AccountRole.Admin); db.Add(reviewer);
        var package = new Package { Id = Guid.NewGuid(), Code = "PAYOS_REFUND_TEST", Name = "Service", Price = 1000 };
        var payment = new Transaction { Id = Guid.NewGuid(), UserId = owner.Profile!.Id, Package = package, Amount = 1000,
            Status = UniNet.Domain.Enums.PaymentStatus.Success, PaymentMethod = "PayOS", ProviderOrderCode = "123", ProviderPaymentLinkId = "link", PaymentRef = "source" };
        db.Add(payment); await db.SaveChangesAsync();
        var finance = new FinanceService(db, new SourceProvider());
        var refund = await finance.CreateRefundAsync(accountant.Id, new(Guid.NewGuid(), payment.Id, 1000, "Refund"), default);
        await finance.ReviewRefundAsync(reviewer.Id, refund.Id, new(true, "Approved"), default);
        var source = await finance.GetRefundPaymentSourceAsync(accountant.Id, refund.Id, default);
        Assert.Equal("001234", source.PaymentSource!.AccountNumber);
        Assert.False(source.RequiresManualVerification);
        var badDestination = await Assert.ThrowsAsync<AuthException>(() => finance.ConfirmVerifiedRefundAsync(
            accountant.Id, refund.Id, new("UNINET-MB", "OUT001", "970422", "999999", 1000), default));
        Assert.Equal("REFUND_DESTINATION_MISMATCH", badDestination.Code);
        var badAmount = await Assert.ThrowsAsync<AuthException>(() => finance.ConfirmVerifiedRefundAsync(
            accountant.Id, refund.Id, new("UNINET-MB", "OUT001", "970422", "001234", 999), default));
        Assert.Equal("REFUND_TRANSFER_MISMATCH", badAmount.Code);
        await finance.ConfirmVerifiedRefundAsync(accountant.Id, refund.Id, new("UNINET-MB", "OUT001", "970422", "001234", 1000), default);
        var stored = await db.RefundTransactions.SingleAsync();
        Assert.Equal(UniNet.Domain.Enums.PaymentStatus.Success, stored.Status);
        Assert.Equal("UNINET-MB", stored.ManualPayingAccount);
        Assert.Equal("OUT001", stored.ManualBankReference);
        Assert.DoesNotContain("001234", stored.ReviewReason ?? "");
    }

    private sealed class SourceProvider : UniNet.Application.Interfaces.IPaymentProvider
    {
        public string Name => "PayOS";
        public void EnsureConfigured() { }
        public Task<ProviderPaymentResult> CreatePaymentAsync(CreateProviderPaymentRequest request, CancellationToken ct) => throw new NotSupportedException();
        public ProviderPaymentResult VerifyWebhook(System.Text.Json.JsonElement payload) => throw new NotSupportedException();
        public Task<ProviderPaymentResult> GetPaymentStatusAsync(string orderCode, CancellationToken ct)
            => Task.FromResult(new ProviderPaymentResult(orderCode, 1000, "VND", "link", UniNet.Domain.Enums.PaymentStatus.Success,
                AmountPaidVnd: 1000, Sources: [new("source", 1000, "970422", "MB", "001234", "Sender")]));
    }
}
