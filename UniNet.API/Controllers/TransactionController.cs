using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniNet.Application;
using UniNet.Application.Interfaces;

namespace UniNet.API.Controllers;

[ApiController, Authorize(Roles = "Student"), Route("api/project-verifications/{verificationId:guid}/payments")]
public sealed class TransactionController(ITransactionService transactions) : ControllerBase
{
    private Guid AccountId => Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id)
        ? id : throw new TransactionException("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.", 401);

    /// <summary>Tạo checkout cho reservation còn hạn, hoặc trả lại attempt Pending cùng reservation. Hạn link bằng hạn giữ slot.</summary>
    [HttpPost]
    public async Task<ActionResult<TransactionResponse>> Create(Guid verificationId, CancellationToken ct)
    {
        var result = await transactions.CreateAsync(verificationId, AccountId, ct);
        return CreatedAtAction(nameof(Get), new { verificationId, transactionId = result.Id }, result);
    }

    /// <summary>Kiểm tra giao dịch cũ, giữ lại khung giờ nếu còn chỗ và tạo lại QR đã hết hạn.</summary>
    [HttpPost("renew")]
    public Task<TransactionResponse> Renew(Guid verificationId,
        [FromServices] IVerificationPaymentRenewalService renewal, CancellationToken ct)
        => renewal.RenewAsync(verificationId, AccountId, ct);

    [HttpGet]
    public Task<TransactionsResponse> GetHistory(Guid verificationId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
        => transactions.GetHistoryAsync(verificationId, AccountId, page, pageSize, ct);

    /// <summary>Đọc trạng thái đã lưu; background worker tự đối soát với PayOS.</summary>
    [HttpGet("{transactionId:guid}")]
    public Task<TransactionResponse> Get(Guid verificationId, Guid transactionId, CancellationToken ct)
        => transactions.GetAsync(verificationId, transactionId, AccountId, ct);

    [HttpPost("{transactionId:guid}/reconcile")]
    public async Task<TransactionResponse> Reconcile(Guid verificationId, Guid transactionId, CancellationToken ct)
    {
        var accountId = AccountId;
        await transactions.GetAsync(verificationId, transactionId, accountId, ct);
        return await transactions.ReconcileAsync(transactionId, accountId, ct);
    }

    /// <summary>PayOS webhook được xác thực bằng checksum signature, không dùng JWT.</summary>
    [AllowAnonymous, HttpPost("~/api/webhooks/payos"), RequestSizeLimit(65536)]
    public Task<PaymentWebhookResponse> PayOSWebhook([FromBody] JsonElement payload, CancellationToken ct)
        => transactions.HandlePayOSWebhookAsync(payload, ct);
}
