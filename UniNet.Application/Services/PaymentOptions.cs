using Microsoft.Extensions.Configuration;

namespace UniNet.Application.Services;

public sealed class PaymentOptions
{
    public string? ReturnUrl { get; set; }
    public string? CancelUrl { get; set; }
    public PaymentRedirectOptions? Advertisement { get; set; }
    public PaymentRedirectOptions? Verification { get; set; }
    public int LinkExpirationMinutes { get; set; } = 30;
    public bool AllowUserReconciliation { get; set; } = true;

    public static PaymentOptions Load(IConfiguration configuration)
    {
        try { return configuration.GetSection("Payments").Get<PaymentOptions>() ?? new(); }
        catch (InvalidOperationException)
        {
            throw new TransactionException("PAYMENT_NOT_CONFIGURED", "Payment settings are invalid.", 503);
        }
    }

    public (string ReturnUrl, string CancelUrl) RequireCheckoutConfiguration(bool forVerification)
    {
        var redirects = forVerification ? Verification : Advertisement;
        var section = forVerification ? nameof(Verification) : nameof(Advertisement);
        var returnUrl = redirects == null ? ReturnUrl : redirects.ReturnUrl;
        var cancelUrl = redirects == null ? CancelUrl : redirects.CancelUrl;
        var invalid = new List<string>();
        if (!IsWebUrl(returnUrl)) invalid.Add($"Payments:{section}:ReturnUrl (Payments__{section}__ReturnUrl)");
        if (!IsWebUrl(cancelUrl)) invalid.Add($"Payments:{section}:CancelUrl (Payments__{section}__CancelUrl)");
        if (!forVerification && LinkExpirationMinutes is < 1 or > 1440)
            invalid.Add("Payments:LinkExpirationMinutes (1-1440)");
        if (invalid.Count > 0)
            throw new TransactionException("PAYMENT_NOT_CONFIGURED",
                "Missing or invalid payment configuration: " + string.Join(", ", invalid) + ".", 503);
        return (returnUrl!, cancelUrl!);
    }

    public static bool IsWebUrl(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        string.IsNullOrEmpty(uri.UserInfo);
}

public sealed class PaymentRedirectOptions
{
    public string? ReturnUrl { get; set; }
    public string? CancelUrl { get; set; }
}
