using Microsoft.EntityFrameworkCore;
using UniNet.Domain.Entities;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed record VerificationCommissionRequest(int? AssessorRate);
public sealed record VerificationCommissionResponse(int AssessorRate)
{
    public int UninetRate => 100 - AssessorRate;
}

public sealed partial class FinanceService
{
    public async Task<VerificationCommissionResponse> GetVerificationCommissionAsync(Guid actor, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.FinanceView, ct);
        return new(await VerificationCommission.GetRateAsync(db, ct));
    }

    public async Task<VerificationCommissionResponse> SetVerificationCommissionAsync(Guid actor,
        VerificationCommissionRequest request, CancellationToken ct)
    {
        await NotificationPermissionPolicy.RequireAsync(db, actor, NotificationPermissionPolicy.WalletCredit, ct);
        if (request.AssessorRate is not (>= 0 and <= 100))
            throw Error("VERIFICATION_COMMISSION_INVALID", "The assessor rate must be a whole percentage from 0 to 100.", 400);
        var settings = await db.Set<VerificationCommissionSettings>().SingleAsync(ct);
        settings.AssessorRate = request.AssessorRate.Value;
        await db.SaveChangesAsync(ct);
        return new(settings.AssessorRate);
    }
}

internal static class VerificationCommission
{
    internal const string WalletReferencePrefix = "VERIFICATION-COMMISSION:";

    internal static Task<int> GetRateAsync(UniNetDbContext db, CancellationToken ct) =>
        db.Set<VerificationCommissionSettings>().Select(x => x.AssessorRate).SingleAsync(ct);

    internal static async Task CaptureAsync(UniNetDbContext db, Transaction payment, CancellationToken ct)
    {
        // A historical amount is authoritative; the original rate cannot be reconstructed reliably.
        if (payment.VerificationAssessorAmount.HasValue) return;
        payment.AppliedCommissionRate ??= (short)await GetRateAsync(db, ct);
        payment.VerificationAssessorAmount = decimal.Round(
            payment.Amount * payment.AppliedCommissionRate.Value / 100, 0, MidpointRounding.AwayFromZero);
    }
}
