using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Infrastructure.Data;
using UniNet.Domain;
using Xunit;

namespace UniNet.Tests;

public sealed class AuthTests
{
    [Fact]
    public async Task ResetLinkIsSingleUseAndResetRevokesExistingSessions()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection)
        await using (db)
        {
            const string email = "reset@auth.test";
            var account = await auth.RegisterStudent(new("Student", email, "Password123", "Password123", null, null), default);
            var passwords = new PasswordService(db, new EphemeralDataProtectionProvider());
            Assert.Null(await passwords.CreateResetToken("unknown@auth.test", default));
            var link = await passwords.CreateResetToken(" RESET@auth.test ", default);
            Assert.NotNull(link);
            var request = new ResetPasswordRequest(link.Value.Token, "NewPassword456", "NewPassword456");

            await passwords.Reset(request, default);

            var replay = await Assert.ThrowsAsync<AuthException>(() => passwords.Reset(request, default));
            Assert.Equal("INVALID_PASSWORD_RESET_TOKEN", replay.Code);
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<AuthException>(() => auth.Refresh(new(account.RefreshToken), default));
            await Assert.ThrowsAsync<AuthException>(() => auth.Login(new(email, "Password123"), default));
            Assert.Equal(account.Account.Id, (await auth.Login(new(email, "NewPassword456"), default)).Account.Id);
        }
    }

    [Fact]
    public async Task ChangePasswordRequiresCurrentPasswordAndInvalidatesOutstandingResetLink()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection)
        await using (db)
        {
            const string email = "change@auth.test";
            var account = await auth.RegisterStudent(new("Student", email, "Password123", "Password123", null, null), default);
            var passwords = new PasswordService(db, new EphemeralDataProtectionProvider());
            var link = await passwords.CreateResetToken(email, default);
            Assert.NotNull(link);
            var request = new ChangePasswordRequest("WrongPassword1", "NewPassword456", "NewPassword456");

            var error = await Assert.ThrowsAsync<AuthException>(() => passwords.Change(account.Account.Id, request, default));
            Assert.Equal("INVALID_CURRENT_PASSWORD", error.Code);
            await passwords.Change(account.Account.Id, request with { CurrentPassword = "Password123" }, default);

            await Assert.ThrowsAsync<AuthException>(() => passwords.Reset(
                new(link.Value.Token, "OtherPassword789", "OtherPassword789"), default));
            Assert.False(await AccountSessions.IsValidAsync(db, account.Account.Id, 0, default));
            db.ChangeTracker.Clear();
            Assert.Equal(account.Account.Id, (await auth.Login(new(email, "NewPassword456"), default)).Account.Id);
        }
    }

    [Theory]
    [InlineData(AccountRole.Partner)]
    [InlineData(AccountRole.Assessor)]
    [InlineData(AccountRole.Admin)]
    public async Task GoogleRejectsNonStudentRoleBeforeTokenVerification(AccountRole role)
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var error = await Assert.ThrowsAsync<AuthException>(() => auth.Google(new("not-a-token", role), default));
            Assert.Equal("GOOGLE_STUDENT_ONLY", error.Code);
            Assert.Equal(403, error.Status);
            Assert.Empty(await db.Accounts.ToListAsync());
            Assert.Empty(await db.RefreshTokens.ToListAsync());
        }
    }

    [Fact]
    public async Task LogoutRevokesOnlyThatDevicesPushAndLogoutAllRevokesTheRest()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db) {
            var account = await auth.RegisterStudent(new("Student", "push-logout@auth.test", "Password123", "Password123", null, null), default);
            var first = await auth.Login(new("push-logout@auth.test", "Password123", DeviceId: "chat-device-one"), default);
            var chat = new MessagingService(db);
            await chat.RegisterDevice(account.Account.Id, new("chat-device-one", "push-token-device-one", "Web"), default);
            await chat.RegisterDevice(account.Account.Id, new("chat-device-two", "push-token-device-two", "Android"), default);
            await chat.Presence(account.Account.Id, "connection-one", new("chat-device-one", null, true), default);
            await chat.Presence(account.Account.Id, "connection-two", new("chat-device-two", null, true), default);
            await auth.Logout(account.Account.Id, first.RefreshToken, default);
            Assert.False((await db.PushDevices.AsNoTracking().SingleAsync(d => d.DeviceId == "chat-device-one")).IsActive);
            Assert.True((await db.PushDevices.AsNoTracking().SingleAsync(d => d.DeviceId == "chat-device-two")).IsActive);
            Assert.Single(await db.ChatDeviceSessions.ToListAsync());
            await auth.LogoutAll(account.Account.Id, default);
            Assert.Empty(await db.PushDevices.AsNoTracking().Where(d => d.IsActive).ToListAsync()); Assert.Empty(await db.ChatDeviceSessions.ToListAsync());
            Assert.False(await AccountSessions.IsValidAsync(db, account.Account.Id, 0, default));
        }
    }
    [Fact]
    public async Task AdminCreatesCanonicalStaffRolesWithoutDelegatingAccountCreation()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var admin = new Account { Email = "role-admin@auth.test", Role = AccountRole.Admin };
            db.Add(admin); await db.SaveChangesAsync();
            foreach (var role in new[] { AccountRole.Verifier, AccountRole.Moderator, AccountRole.Accountant })
            {
                var created = await auth.CreateStaffAccount(admin.Id, new(role.ToString(), $"{role}@auth.test", "Password123", "Password123", role), default);
                Assert.Equal(role, created.Role);
                Assert.True(created.Profile!.IsVerified);
                Assert.False(created.EmailVerified);
                await Assert.ThrowsAsync<AuthException>(() => auth.CreateStaffAccount(created.Id, new("Other staff", $"other-{role}@auth.test", "Password123", "Password123", AccountRole.Accountant), default));
            }
            var assessorError = await Assert.ThrowsAsync<AuthException>(() => auth.CreateStaffAccount(admin.Id,
                new("Assessor", "assessor@auth.test", "Password123", "Password123", AccountRole.Assessor), default));
            Assert.Equal("INVALID_ROLE", assessorError.Code);
            Assert.False(await db.Accounts.AnyAsync(a => a.Role == AccountRole.Assessor));
            await Assert.ThrowsAsync<AuthException>(() => auth.CreateStaffAccount(admin.Id, new("Other admin", "other-admin@auth.test", "Password123", "Password123", AccountRole.Admin), default));
        }
    }
    [Theory]
    [InlineData(AccountRole.Admin)]
    [InlineData(AccountRole.Accountant)]
    [InlineData(AccountRole.Verifier)]
    [InlineData(AccountRole.Moderator)]
    public async Task StaffCanUpdateOwnBasicProfileWithoutChangingRoleOrVerification(AccountRole role)
    {
        var (connection, db, _, profiles) = await Setup();
        await using (connection) await using (db)
        {
            var account = new Account { Email = "staff@auth.test", Role = role, Status = AccountStatus.Active,
                Profile = new UserProfile { FullName = "Staff", Nickname = "Staff", IsVerified = true } };
            db.Accounts.Add(account); await db.SaveChangesAsync();
            var updated = await profiles.Staff(account.Id, new("New Name", "Nickname", null, "Bio",
                "contact@auth.test", "0901234567", "HCMC"), default);
            Assert.Equal(role, updated.Role);
            Assert.Equal(account.Email, updated.Email);
            Assert.True(updated.Profile!.IsVerified);
            Assert.Equal("New Name", updated.Profile.FullName);
            Assert.Equal("0901234567", updated.Profile.Phone);
            account.Role = AccountRole.Student; await db.SaveChangesAsync();
            var denied = await Assert.ThrowsAsync<AuthException>(() => profiles.Staff(account.Id,
                new("Invalid", null, null, null, null, null, null), default));
            Assert.Equal("FORBIDDEN_ROLE", denied.Code);
        }
    }

    private static async Task<(SqliteConnection, UniNetDbContext, AuthService, ProfileService)> Setup()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "a-test-signing-key-with-at-least-32-bytes-12345",
            ["Jwt:Issuer"] = "UniNet", ["Jwt:Audience"] = "UniNetMobile"
        }).Build();
        return (connection, db, new AuthService(db, configuration), new ProfileService(db));
    }
    [Fact]
    public async Task StudentRegistrationLoginAndProfileUseOneAccount()
    {
        var (connection, db, auth, profiles) = await Setup();
        await using (connection) await using (db)
        {
            var registered = await auth.RegisterStudent(new("Nguyễn Văn A", " Student@Example.com ", "Password123", "Password123", null, null), default);
            Assert.Equal(AccountRole.Student, registered.Account.Role);
            Assert.Equal("student@example.com", registered.Account.Email);
            Assert.True(registered.RequiresProfileCompletion);
            Assert.Single(await db.UserProfiles.ToListAsync());
            var login = await auth.Login(new("student@example.com", "Password123"), default);
            Assert.Equal(registered.Account.Id, login.Account.Id);
            var updated = await profiles.Student(registered.Account.Id, new("Nguyễn Văn A", null, null, "Bio", "UIT", "Software", "S123"), default);
            Assert.True(updated.ProfileComplete);
            Assert.Single(await db.UserProfiles.ToListAsync());
        }
    }
    [Fact]
    public async Task InvalidRegistrationAndDuplicateEmailAreRejected()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            await Assert.ThrowsAsync<AuthException>(() => auth.RegisterStudent(new("A", "a@example.com", "short", "short", null, null), default));
            await auth.RegisterStudent(new("A", "a@example.com", "Password123", "Password123", null, null), default);
            var duplicate = await Assert.ThrowsAsync<AuthException>(() => auth.RegisterPartner(new("P", "A@example.com", "Password123", "Password123", PartnerType.Company, "Representative"), default));
            Assert.Equal("EMAIL_ALREADY_EXISTS", duplicate.Code);
            Assert.Single(await db.Accounts.ToListAsync());
        }
    }
    [Fact]
    public async Task RefreshRotatesAndOldTokenCannotBeReused()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var original = await auth.RegisterStudent(new("A", "a@example.com", "Password123", "Password123", null, null), default);
            Assert.DoesNotContain(await db.RefreshTokens.Select(x => x.TokenHash).ToListAsync(), hash => hash == original.RefreshToken);
            var rotated = await auth.Refresh(new(original.RefreshToken), default);
            Assert.NotEqual(original.RefreshToken, rotated.RefreshToken);
            var error = await Assert.ThrowsAsync<AuthException>(() => auth.Refresh(new(original.RefreshToken), default));
            Assert.Equal("INVALID_REFRESH_TOKEN", error.Code);
            await auth.Logout(original.Account.Id, rotated.RefreshToken, default);
            await Assert.ThrowsAsync<AuthException>(() => auth.Refresh(new(rotated.RefreshToken), default));
            var again = await auth.Login(new("a@example.com", "Password123"), default);
            await auth.LogoutAll(original.Account.Id, default);
            await Assert.ThrowsAsync<AuthException>(() => auth.Refresh(new(again.RefreshToken), default));
        }
    }
    [Fact]
    public async Task FailedRefreshIssuanceDoesNotConsumeTokenOrLeaveReplacement()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var original = await auth.RegisterStudent(new("A", "rollback@example.com", "Password123", "Password123", null, null), default);
            var invalidConfiguration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "short", ["Jwt:Issuer"] = "UniNet", ["Jwt:Audience"] = "UniNetMobile"
            }).Build();
            var broken = new AuthService(db, invalidConfiguration);
            await Assert.ThrowsAnyAsync<Exception>(() => broken.Refresh(new(original.RefreshToken), default));
            db.ChangeTracker.Clear();
            Assert.Null((await db.RefreshTokens.SingleAsync()).RevokedAt);
            var refreshed = await auth.Refresh(new(original.RefreshToken), default);
            Assert.NotEqual(original.RefreshToken, refreshed.RefreshToken);
        }
    }
    [Fact]
    public async Task PartnerCannotUpdateStudentProfile()
    {
        var (connection, db, auth, profiles) = await Setup();
        await using (connection) await using (db)
        {
            var partner = await auth.RegisterPartner(new("Company", "p@example.com", "Password123", "Password123", PartnerType.Company, "Representative"), default);
            var error = await Assert.ThrowsAsync<AuthException>(() => profiles.Student(partner.Account.Id, new("P", null, null, "Bio", "UIT", null, null), default));
            Assert.Equal("FORBIDDEN_ROLE", error.Code);
        }
    }
    [Fact]
    public async Task SuspendedAndDeletedAccountsCannotLogin()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var registered = await auth.RegisterStudent(new("A", "a@example.com", "Password123", "Password123", null, null), default);
            var account = await db.Accounts.SingleAsync(x => x.Id == registered.Account.Id);
            account.Status = AccountStatus.Suspended;
            await db.SaveChangesAsync();
            var suspended = await Assert.ThrowsAsync<AuthException>(() => auth.Login(new("a@example.com", "Password123"), default));
            Assert.Equal("ACCOUNT_SUSPENDED", suspended.Code);
            account.Status = AccountStatus.Deleted;
            await db.SaveChangesAsync();
            var deleted = await Assert.ThrowsAsync<AuthException>(() => auth.Login(new("a@example.com", "Password123"), default));
            Assert.Equal("INVALID_CREDENTIALS", deleted.Code);
        }
    }
    [Fact]
    public async Task InvalidPartnerTypeIsRejected()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var error = await Assert.ThrowsAsync<AuthException>(() => auth.RegisterPartner(new("P", "p@example.com", "Password123", "Password123", (PartnerType)9, "Representative"), default));
            Assert.Equal("INVALID_PARTNER_TYPE", error.Code);
            Assert.Empty(await db.Accounts.ToListAsync());
        }
    }
    [Fact]
    public async Task PartnerRegistrationUsesOrganizationIdentityAndIgnoresRetiredPersonalInputs()
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            var registered = await auth.RegisterPartner(new(" ABC Company ", "partner@example.com", "Password123", "Password123", PartnerType.Company, " Nguyen Van A ", " Partner A "), default);
            Assert.Equal("ABC Company", registered.Account.Profile!.OrganizationName);
            Assert.Equal("ABC Company", registered.Account.Profile.FullName);
            Assert.Equal("ABC Company", registered.Account.Profile.Nickname);
            Assert.Equal("ABC Company", registered.Account.Profile.DisplayName);
            Assert.False(registered.Account.Profile.IsVerified);
            Assert.Empty(await db.CareerProfiles.ToListAsync());
            var login = await auth.Login(new("partner@example.com", "Password123"), default);
            Assert.Equal(registered.Account.Profile, login.Account.Profile);
        }
    }
    [Theory]
    [InlineData("", "Representative", "Partner")]
    [InlineData(" ", "", "Partner")]
    [InlineData("\t", "Representative", " ")]
    public async Task InvalidPartnerNamesDoNotCreateAnAccount(string organization, string fullName, string nickname)
    {
        var (connection, db, auth, _) = await Setup();
        await using (connection) await using (db)
        {
            await Assert.ThrowsAsync<AuthException>(() => auth.RegisterPartner(new(organization, "partner@example.com", "Password123", "Password123", PartnerType.Company, fullName, nickname), default));
            Assert.Empty(await db.Accounts.ToListAsync());
        }
    }
    [Fact]
    public async Task IdentityChangesInvalidateVerificationButCosmeticChangesPreserveHistory()
    {
        var (connection, db, auth, profiles) = await Setup();
        await using (connection) await using (db)
        {
            var registered = await auth.RegisterStudent(new("Student", "student@example.com", "Password123", "Password123", "UIT", "Software", "nickname"), default);
            var user = await db.Users.SingleAsync();
            user.IsVerified = true;
            db.UserVerifications.Add(new UserVerification { UserId = user.Id, VerificationType = VerificationType.Student, Status = VerificationStatus.Approved, VerificationData = "{\"fullName\":\"Student\"}" });
            await db.SaveChangesAsync();
            var cosmetic = await profiles.Student(registered.Account.Id, new("Student", "avatar", null, "new bio", "UIT", "Software", null, "new nickname"), default);
            Assert.True(cosmetic.Profile!.IsVerified);
            var identity = await profiles.Student(registered.Account.Id, new("Changed", "avatar", null, "new bio", "UIT", "Software", null), default);
            Assert.False(identity.Profile!.IsVerified);
            Assert.Equal("new nickname", identity.Profile.Nickname);
            Assert.Equal(VerificationStatus.Approved, (await db.UserVerifications.SingleAsync()).Status);
            Assert.DoesNotContain("verificationData", System.Text.Json.JsonSerializer.Serialize(identity), StringComparison.OrdinalIgnoreCase);
        }
    }
}
