using System.Text.Json;

namespace UniNet.Application.Interfaces;

public interface IPaymentProvider
{
    string Name { get; }
    void EnsureConfigured();
    Task<ProviderPaymentResult> CreatePaymentAsync(CreateProviderPaymentRequest request, CancellationToken ct);
    Task<ProviderPaymentResult> GetPaymentStatusAsync(string orderCode, CancellationToken ct);
    Task<ProviderPaymentResult> CancelPaymentAsync(string orderCode, CancellationToken ct) =>
        throw new PaymentProviderException("PAYMENT_CANCELLATION_UNSUPPORTED", "This provider cannot close a payment link.");
    ProviderPaymentResult VerifyWebhook(JsonElement payload);
}
