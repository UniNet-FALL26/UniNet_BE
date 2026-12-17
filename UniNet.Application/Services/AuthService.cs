using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Google.Apis.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using UniNet.Application;
using UniNet.Infrastructure.Data;
using UniNet.Domain;

namespace UniNet.Application.Services;

public sealed class AuthService(UniNetDbContext db, IConfiguration configuration, IGoogleTokenVerifier? googleTokenVerifier = null)
{
    private readonly PasswordHasher<Account> hasher = new();
    private static string Email(string value) => value.Trim().ToLowerInvariant();
    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool ValidEmail(string value) => value.Length <= 255 && Regex.IsMatch(value, @"^[^\s@]+@[^\s@]+\.[^\s@]+$");
    private static void Require(bool condition, string code, string message) { if (!condition) throw new AuthException(code, message); }
    private static string Nickname(string? value, string fullName)
    {
        if (value is null) return fullName[..Math.Min(fullName.Length, 100)];
        Require(!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= 100, "INVALID_NICKNAME", "Nickname must be between 1 and 100 characters.");
        return value.Trim();
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string NewRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    private static AuthException InvalidCredentials() => new("INVALID_CREDENTIALS", "Email or password is incorrect.", 401);
    private static void CheckStatus(Account account)
    {
        if (account.Status == AccountStatus.Pending) throw new AuthException("ACCOUNT_PENDING", "Account is pending activation.", 403);
        if (account.Status == AccountStatus.Suspended) throw new AuthException("ACCOUNT_SUSPENDED", "Account has been suspended.", 403);
        if (account.Status == AccountStatus.Deleted) throw InvalidCredentials();
    }
    private static void ValidateCredentials(string email, string password, string confirmation, string name)
    {
        Require(!string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 255, "INVALID_NAME", "Name must be between 1 and 255 characters.");
        Require(ValidEmail(email), "INVALID_EMAIL", "Email is invalid.");
        ValidatePassword(password, confirmation);
    }
    internal static void ValidatePassword(string password, string confirmation)
    {
        Require(password.Length is >= 8 and <= 1024 && password.Any(char.IsLetter) && password.Any(char.IsDigit), "INVALID_PASSWORD", "Password must be between 8 and 1024 characters, and contain both letters and digits.");
        Require(password == confirmation, "PASSWORD_MISMATCH", "Password confirmation does not match.");
    }
    private async Task SaveRegistration(Account account, UserProfile profile, CancellationToken ct)
    {
        account.Profile = profile;
        db.Accounts.Add(account);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Accounts_SingleAdmin" })
        { throw new AuthException("ADMIN_ALREADY_EXISTS", "An Admin account already exists.", 409); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw new AuthException("EMAIL_ALREADY_EXISTS", "Email is already in use.", 409); }
    }
    public async Task<AuthResponse> RegisterStudent(RegisterStudentRequest request, CancellationToken ct)
    {
        var email = Email(request.Email);
        ValidateCredentials(email, request.Password, request.ConfirmPassword, request.FullName);
        Require((request.UniversityName?.Length ?? 0) <= 255 && (request.Major?.Length ?? 0) <= 255, "INVALID_PROFILE", "Profile information is too long.");
        if (await db.Accounts.AnyAsync(x => x.Email == email, ct)) throw new AuthException("EMAIL_ALREADY_EXISTS", "Email is already in use.", 409);
        var account = new Account { Email = email, Role = AccountRole.Student };
        account.PasswordHash = hasher.HashPassword(account, request.Password);
        await SaveRegistration(account, new UserProfile { FullName = request.FullName.Trim(), Nickname = Nickname(request.Nickname, request.FullName.Trim()), UniversityName = Optional(request.UniversityName), Major = Optional(request.Major) }, ct);
        return await Issue(account, null, null, ct);
    }
    public async Task<AuthResponse> RegisterPartner(RegisterPartnerRequest request, CancellationToken ct)
    {
        var email = Email(request.Email);
        ValidateCredentials(email, request.Password, request.ConfirmPassword, request.OrganizationName);
        Require(!string.IsNullOrWhiteSpace(request.OrganizationName) && request.OrganizationName.Trim().Length <= 255, "INVALID_ORGANIZATION_NAME", "Tên tổ chức phải có từ 1 đến 255 ký tự.");
        var organizationName = request.OrganizationName.Trim();
        var nickname = organizationName[..Math.Min(organizationName.Length, 100)];
        Require(request.PartnerType is { } partnerType && Enum.IsDefined(partnerType), "INVALID_PARTNER_TYPE", "Loại đối tác không hợp lệ.");
        if (await db.Accounts.AnyAsync(x => x.Email == email, ct)) throw new AuthException("EMAIL_ALREADY_EXISTS", "Email này đã được sử dụng.", 409);
        var account = new Account { Email = email, Role = AccountRole.Partner };
        account.PasswordHash = hasher.HashPassword(account, request.Password);
        await SaveRegistration(account, new UserProfile { FullName = organizationName, Nickname = nickname, OrganizationName = organizationName, PartnerType = request.PartnerType }, ct);
        return await Issue(account, null, null, ct);
    }
    public async Task<AuthResponse> RegisterAdmin(RegisterAdminRequest request, CancellationToken ct)
    {
        var email = Email(request.Email);
        ValidateCredentials(email, request.Password, request.ConfirmPassword, request.FullName);
        var fullName = request.FullName.Trim();
        var nickname = Nickname(request.Nickname, fullName);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize first-admin registration even when the Accounts table is empty.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE \"Accounts\" IN SHARE ROW EXCLUSIVE MODE", ct);
        if (await db.Accounts.AnyAsync(x => x.Role == AccountRole.Admin, ct))
            throw new AuthException("ADMIN_ALREADY_EXISTS", "An Admin account already exists.", 409);
        if (await db.Accounts.AnyAsync(x => x.Email == email, ct))
            throw new AuthException("EMAIL_ALREADY_EXISTS", "This email is already in use.", 409);

        var account = new Account { Email = email, Role = AccountRole.Admin, Status = AccountStatus.Active };
        account.PasswordHash = hasher.HashPassword(account, request.Password);
        await SaveRegistration(account, new UserProfile { FullName = fullName, Nickname = nickname }, ct);
        var response = await Issue(account, null, null, ct);
        await transaction.CommitAsync(ct);
        return response;
    }

    public async Task<AccountResponse> CreateStaffAccount(Guid adminAccountId, CreateStaffAccountRequest request, CancellationToken ct)
    {
        var isAdmin = await db.Accounts.AnyAsync(x => x.Id == adminAccountId &&
            x.Role == AccountRole.Admin && x.Status == AccountStatus.Active, ct);
        if (!isAdmin)
            throw new AuthException("FORBIDDEN", "Only an active Admin can create staff accounts.", 403);
        await NotificationPermissionPolicy.RequireAsync(db, adminAccountId, NotificationPermissionPolicy.StaffManage, ct);

        Require(request.Role is AccountRole.Moderator or AccountRole.Verifier or AccountRole.Accountant,
            "INVALID_ROLE", "Only Moderator, Verifier, and Accountant accounts can be created here. Assessor accounts are created through onboarding approval.");
        var email = Email(request.Email);
        ValidateCredentials(email, request.Password, request.ConfirmPassword, request.FullName);
        var fullName = request.FullName.Trim();
        var nickname = Nickname(request.Nickname, fullName);
        if (await db.Accounts.AnyAsync(x => x.Email == email, ct))
            throw new AuthException("EMAIL_ALREADY_EXISTS", "This email is already in use.", 409);

        var account = new Account { Email = email, Role = request.Role, Status = AccountStatus.Active };
        account.PasswordHash = hasher.HashPassword(account, request.Password);
        await SaveRegistration(account, new UserProfile { FullName = fullName, Nickname = nickname, IsVerified = true }, ct);
        return AuthMapping.ToResponse(account);
    }

    public async Task<AuthResponse> Login(LoginRequest request, CancellationToken ct)
    {
        var email = Email(request.Email);
        if (request.Password.Length > 1024) throw InvalidCredentials();
        var account = await db.Accounts.AsNoTracking().Include(x => x.Profile).SingleOrDefaultAsync(x => x.Email == email, ct);
        if (account?.PasswordHash is null || hasher.VerifyHashedPassword(account, account.PasswordHash, request.Password) == PasswordVerificationResult.Failed) throw InvalidCredentials();
        CheckStatus(account);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        // Recheck the credentials under the account write lock before issuing a session.
        var updated = await db.Accounts.Where(a => a.Id == account.Id && a.PasswordHash == account.PasswordHash &&
                a.SessionVersion == account.SessionVersion && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastLoginAt, now).SetProperty(a => a.UpdatedAt, now), ct);
        if (updated != 1) throw InvalidCredentials();
        var response = await Issue(account, request.DeviceId, request.DeviceName, ct);
        await tx.CommitAsync(ct);
        return response;
    }
    public async Task<AuthResponse> Google(GoogleLoginRequest request, CancellationToken ct)
    {
        RequireGoogleStudent(request.Role);
        var clientIds = configuration.GetSection("Google:ClientIds").Get<string[]>() ?? [];
        clientIds = clientIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
        if (clientIds.Length == 0) throw new AuthException("GOOGLE_NOT_CONFIGURED", "Google Sign-In is not configured.", 503);
        if (string.IsNullOrWhiteSpace(request.IdToken) || request.IdToken.Length > 16384)
            throw new AuthException("INVALID_GOOGLE_TOKEN", "Google token is invalid.", 401);
        GoogleJsonWebSignature.Payload payload;
        try { payload = await (googleTokenVerifier ?? new GoogleTokenVerifier()).Verify(request.IdToken, clientIds).WaitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw new AuthException("INVALID_GOOGLE_TOKEN", "Google token is invalid.", 401); }
        Require(payload.EmailVerified && !string.IsNullOrWhiteSpace(payload.Email) && ValidEmail(payload.Email)
            && !string.IsNullOrWhiteSpace(payload.Subject), "INVALID_GOOGLE_TOKEN", "Google token is invalid.");
        var email = Email(payload.Email);
        var displayName = Optional(payload.Name) ?? email;
        if (displayName.Length > 255) displayName = displayName[..255];
        var account = await db.Accounts.Include(x => x.Profile).SingleOrDefaultAsync(x => x.GoogleId == payload.Subject, ct);
        if (account is not null) RequireGoogleStudent(account.Role);
        if (account is null)
        {
            account = await db.Accounts.Include(x => x.Profile).SingleOrDefaultAsync(x => x.Email == email, ct);
            if (account is null)
            {
                account = new Account { Email = email, GoogleId = payload.Subject, GoogleEmail = email, EmailVerified = true, Role = AccountRole.Student };
                await SaveRegistration(account, new UserProfile { FullName = displayName, Nickname = Nickname(null, displayName), AvatarUrl = Optional(payload.Picture) }, ct);
            }
            else
            {
                RequireGoogleStudent(account.Role);
                if (account.GoogleId is not null && account.GoogleId != payload.Subject) throw new AuthException("INVALID_GOOGLE_TOKEN", "Google token is invalid.", 401);
                CheckStatus(account);
                account.GoogleId = payload.Subject; account.GoogleEmail = email; account.EmailVerified = true;
                if (account.Profile is null)
                {
                    account.Profile = new UserProfile { FullName = displayName, Nickname = Nickname(null, displayName) };
                    db.UserProfiles.Add(account.Profile);
                }
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                { throw new AuthException("EMAIL_ALREADY_EXISTS", "Email is already in use.", 409); }
            }
        }
        CheckStatus(account);
        account.LastLoginAt = DateTimeOffset.UtcNow;
        return await Issue(account, request.DeviceId, request.DeviceName, ct);
    }
    private static void RequireGoogleStudent(AccountRole role)
    {
        if (role != AccountRole.Student)
            throw new AuthException("GOOGLE_STUDENT_ONLY", "Google sign-in is only available to students.", 403);
    }
    public async Task<AuthResponse> Refresh(RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken) || request.RefreshToken.Length > 256) throw new AuthException("INVALID_REFRESH_TOKEN", "Invalid refresh token.", 401);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var hash = Hash(request.RefreshToken);
        var token = await db.RefreshTokens.AsNoTracking().Include(x => x.Account).ThenInclude(x => x.Profile).SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (token is null || token.RevokedAt is not null) throw new AuthException("INVALID_REFRESH_TOKEN", "Invalid refresh token.", 401);
        if (token.ExpiresAt <= DateTimeOffset.UtcNow) throw new AuthException("REFRESH_TOKEN_EXPIRED", "Refresh token has expired.", 401);
        CheckStatus(token.Account);
        // Lock the account before rotating a token, in the same order as session revocation.
        var accountLocked = await db.Accounts.Where(a => a.Id == token.AccountId &&
                a.SessionVersion == token.Account.SessionVersion && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SessionVersion, a => a.SessionVersion), ct);
        if (accountLocked != 1) throw new AuthException("INVALID_REFRESH_TOKEN", "Invalid refresh token.", 401);
        var revokedAt = DateTimeOffset.UtcNow;
        var revoked = await db.RefreshTokens.Where(x => x.Id == token.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(t => t.RevokedAt, revokedAt), ct);
        if (revoked != 1) throw new AuthException("INVALID_REFRESH_TOKEN", "Invalid refresh token.", 401);
        var response = await Issue(token.Account, token.DeviceId, token.DeviceName, ct);
        await transaction.CommitAsync(ct);
        return response;
    }
    public async Task Logout(Guid accountId, string rawToken, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var hash = Hash(rawToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(x => x.AccountId == accountId && x.TokenHash == hash, ct);
        if (token != null) {
            token.RevokedAt ??= DateTimeOffset.UtcNow;
            if (!string.IsNullOrWhiteSpace(token.DeviceId)) {
                var devices = await db.PushDevices.Where(d => d.AccountId == accountId && d.DeviceId == token.DeviceId && d.IsActive).ToListAsync(ct);
                foreach (var device in devices) { device.IsActive = false; device.UpdatedAt = DateTimeOffset.UtcNow; }
                db.ChatDeviceSessions.RemoveRange(await db.ChatDeviceSessions.Where(s => s.AccountId == accountId && s.DeviceId == token.DeviceId).ToListAsync(ct));
            }
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
    public async Task LogoutAll(Guid accountId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var revokedAt = DateTimeOffset.UtcNow;
        await db.Accounts.Where(a => a.Id == accountId).ExecuteUpdateAsync(s => s.SetProperty(a => a.SessionVersion, a => a.SessionVersion + 1).SetProperty(a => a.UpdatedAt, revokedAt), ct);
        await RevokeSessions(db, accountId, revokedAt, ct);
        await tx.CommitAsync(ct);
    }

    internal static async Task RevokeSessions(UniNetDbContext db, Guid accountId, DateTimeOffset revokedAt, CancellationToken ct)
    {
        await db.RefreshTokens.Where(x => x.AccountId == accountId && x.RevokedAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(t => t.RevokedAt, revokedAt), ct);
        await db.PushDevices.Where(x => x.AccountId == accountId && x.IsActive).ExecuteUpdateAsync(x => x.SetProperty(d => d.IsActive, false), ct);
        await db.ChatDeviceSessions.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct);
    }
    public async Task<AccountResponse> Me(Guid accountId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().Include(x => x.Profile).SingleOrDefaultAsync(x => x.Id == accountId, ct)
            ?? throw new AuthException("ACCOUNT_NOT_FOUND", "Account not found.", 404);
        CheckStatus(account);
        return AuthMapping.ToResponse(account);
    }
    private async Task<AuthResponse> Issue(Account account, string? deviceId, string? deviceName, CancellationToken ct)
    {
        var secret = configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is required.");
        if (Encoding.UTF8.GetByteCount(secret) < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 bytes.");
        var now = DateTimeOffset.UtcNow;
        Require((deviceId?.Length ?? 0) <= 255 && (deviceName?.Length ?? 0) <= 255, "INVALID_DEVICE", "Invalid device information.");
        var minutes = Math.Clamp(configuration.GetValue("Jwt:AccessMinutes", 30), 15, 60);
        var expires = now.AddMinutes(minutes);
        var claims = new[] { new Claim(JwtRegisteredClaimNames.Sub, account.Id.ToString()), new Claim(JwtRegisteredClaimNames.Email, account.Email), new Claim(ClaimTypes.Role, account.Role.ToString()), new Claim("token_type", "access"), new Claim("session_version", account.SessionVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(configuration["Jwt:Issuer"], configuration["Jwt:Audience"], claims, now.UtcDateTime, expires.UtcDateTime, credentials);
        var rawRefresh = NewRefreshToken();
        db.RefreshTokens.Add(new RefreshToken { AccountId = account.Id, TokenHash = Hash(rawRefresh), ExpiresAt = now.AddDays(30), DeviceId = Optional(deviceId), DeviceName = Optional(deviceName) });
        await db.SaveChangesAsync(ct);
        var response = AuthMapping.ToResponse(account);
        return new(new JwtSecurityTokenHandler().WriteToken(jwt), rawRefresh, expires, response, !response.ProfileComplete);
    }
}
