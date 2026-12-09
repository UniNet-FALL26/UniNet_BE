using System.Net.Mail;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using UniNet.Application.Services;

namespace UniNet.API.Services;

public sealed class PasswordResetEmailWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IOptions<AssessorBrevoOptions> options,
    ILogger<PasswordResetEmailWorker> logger) : BackgroundService
{
    private readonly Channel<(string Email, Uri Page)> requests = Channel.CreateBounded<(string, Uri)>(100);

    public bool Enqueue(string email)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey) || !MailAddress.TryCreate(settings.From, out _) ||
            !Uri.TryCreate(configuration["Auth:PasswordResetUrl"], UriKind.Absolute, out var page) ||
            (page.Scheme != Uri.UriSchemeHttps && !(page.IsLoopback && page.Scheme == Uri.UriSchemeHttp)) ||
            page.Fragment.Length != 0 || page.UserInfo.Length != 0)
            return false;
        return requests.Writer.TryWrite((email, page));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (email, page) in requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var reset = await scope.ServiceProvider.GetRequiredService<PasswordService>().CreateResetToken(email, stoppingToken);
                if (reset is not { } recipient) continue;
                var link = new UriBuilder(page) { Fragment = "token=" + Uri.EscapeDataString(recipient.Token) };
                await scope.ServiceProvider.GetRequiredService<AssessorBrevoSender>().SendMail(
                    recipient.Email, "Đặt lại mật khẩu UniNet",
                    $"Bạn có thể đặt lại mật khẩu UniNet trong vòng 15 phút bằng liên kết sau:\n{link.Uri.AbsoluteUri}\n\nNếu bạn không yêu cầu, hãy bỏ qua email này.",
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Password reset email processing failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }
}
