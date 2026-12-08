using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UniNet.API.Services;
using UniNet.Application;
using UniNet.Application.Services;

namespace UniNet.API.Controllers;

[ApiController, Route("api/auth")]
public sealed class AuthController(AuthService auth) : ControllerBase
{
    private Guid AccountId => Guid.Parse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? throw new AuthException("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.", 401));
    [AllowAnonymous, HttpPost("register/admin")]
    public Task<AuthResponse> RegisterAdmin(RegisterAdminRequest request, CancellationToken ct) => auth.RegisterAdmin(request, ct);
    [HttpPost("register/student")]
    public Task<AuthResponse> RegisterStudent(RegisterStudentRequest request, CancellationToken ct) => auth.RegisterStudent(request, ct);
    [HttpPost("register/partner")]
    public Task<AuthResponse> RegisterPartner(RegisterPartnerRequest request, CancellationToken ct) => auth.RegisterPartner(request, ct);
    [HttpPost("login")]
    public Task<AuthResponse> Login(LoginRequest request, CancellationToken ct) => auth.Login(request, ct);
    [HttpPost("google")]
    public Task<AuthResponse> Google(GoogleLoginRequest request, CancellationToken ct) => auth.Google(request, ct);
    [HttpPost("refresh")]
    public Task<AuthResponse> Refresh(RefreshRequest request, CancellationToken ct) => auth.Refresh(request, ct);
    [AllowAnonymous, EnableRateLimiting("PasswordRecovery"), HttpPost("forgot-password")]
    public IActionResult ForgotPassword(ForgotPasswordRequest request, [FromServices] PasswordResetEmailWorker emails)
    {
        if (!emails.Enqueue(request.Email))
            throw new AuthException("PASSWORD_RESET_UNAVAILABLE", "Password reset is temporarily unavailable.", 503);
        return Accepted(new { message = "If the account is eligible, a password reset email will be sent." });
    }

    [AllowAnonymous, EnableRateLimiting("PasswordRecovery"), HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, [FromServices] PasswordService passwords, CancellationToken ct)
    {
        await passwords.Reset(request, ct);
        return NoContent();
    }

    [Authorize, EnableRateLimiting("PasswordChange"), HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, [FromServices] PasswordService passwords, CancellationToken ct)
    {
        await passwords.Change(AccountId, request, ct);
        return NoContent();
    }

    [Authorize, HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct) { await auth.Logout(AccountId, request.RefreshToken, ct); return NoContent(); }
    [Authorize, HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll(CancellationToken ct) { await auth.LogoutAll(AccountId, ct); return NoContent(); }
    [Authorize, HttpGet("me")]
    public Task<AccountResponse> Me(CancellationToken ct) => auth.Me(AccountId, ct);
}
