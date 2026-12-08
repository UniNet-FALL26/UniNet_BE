using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class PasswordService(UniNetDbContext db, IDataProtectionProvider protection)
{
    private readonly PasswordHasher<Account> hasher = new();
    private readonly ITimeLimitedDataProtector resetTokens =
        protection.CreateProtector("UniNet.Auth.PasswordReset.v1").ToTimeLimitedDataProtector();

    public async Task<(string Email, string Token)?> CreateResetToken(string email, CancellationToken ct)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a =>
            a.Email == normalized && a.Status == AccountStatus.Active && a.PasswordHash != null, ct);
        return account is null ? null :
            (account.Email, resetTokens.Protect($"{account.Id:D}.{PasswordStamp(account)}", TimeSpan.FromMinutes(15)));
    }

    public async Task Reset(ResetPasswordRequest request, CancellationToken ct)
    {
        AuthService.ValidatePassword(request.NewPassword, request.ConfirmPassword);
        string[] payload;
        try { payload = resetTokens.Unprotect(request.Token).Split('.', 2); }
        catch (CryptographicException) { throw InvalidResetToken(); }
        catch (FormatException) { throw InvalidResetToken(); }
        if (payload.Length != 2 || !Guid.TryParseExact(payload[0], "D", out var accountId))
            throw InvalidResetToken();
        var account = await FindActiveAccount(accountId, ct);
        if (account?.PasswordHash is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(payload[1]), Encoding.UTF8.GetBytes(PasswordStamp(account))))
            throw InvalidResetToken();
        if (!await UpdatePassword(account, request.NewPassword, ct)) throw InvalidResetToken();
    }

    public async Task Change(Guid accountId, ChangePasswordRequest request, CancellationToken ct)
    {
        AuthService.ValidatePassword(request.NewPassword, request.ConfirmPassword);
        var account = await FindActiveAccount(accountId, ct);
        if (account?.PasswordHash is null)
            throw new AuthException("LOCAL_PASSWORD_UNAVAILABLE", "This account cannot change a local password.", 409);
        if (hasher.VerifyHashedPassword(account, account.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new AuthException("INVALID_CURRENT_PASSWORD", "Current password is incorrect.");
        if (!await UpdatePassword(account, request.NewPassword, ct))
            throw new AuthException("PASSWORD_CHANGE_CONFLICT", "Account credentials changed. Sign in and try again.", 409);
    }

    private Task<Account?> FindActiveAccount(Guid id, CancellationToken ct) =>
        db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.Status == AccountStatus.Active, ct);

    private async Task<bool> UpdatePassword(Account account, string password, CancellationToken ct)
    {
        var hash = hasher.HashPassword(account, password);
        var now = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var updated = await db.Accounts.Where(a => a.Id == account.Id && a.Status == AccountStatus.Active &&
                a.Email == account.Email && a.PasswordHash == account.PasswordHash && a.SessionVersion == account.SessionVersion)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.PasswordHash, hash)
                .SetProperty(a => a.SessionVersion, a => a.SessionVersion + 1).SetProperty(a => a.UpdatedAt, now), ct);
        if (updated != 1) return false;
        await AuthService.RevokeSessions(db, account.Id, now, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static string PasswordStamp(Account account) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"{account.Email}\n{account.SessionVersion}\n{account.PasswordHash}")));

    private static AuthException InvalidResetToken() =>
        new("INVALID_PASSWORD_RESET_TOKEN", "The password reset link is invalid or has expired.");
}
