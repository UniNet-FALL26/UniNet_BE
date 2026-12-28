using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UniNet.Domain.Enums;

namespace UniNet.Domain.Entities
{
    public sealed class Transaction
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public Guid PackageId { get; set; }
        public PaymentStatus Status { get; set; }
        public decimal Amount { get; set; }
        // Cumulative amount confirmed by the provider, independent of the package price.
        public decimal? PaidAmount { get; set; }
        public decimal? VerificationAssessorAmount { get; set; }
        public short? AppliedCommissionRate { get; set; }
        public string? PaymentRef { get; set; }
        public string? PaymentQrCode { get; set; }
        public string? VerificationCheckoutUrl { get; set; }
        public string? PaymentMethod { get; set; }
        public string? ProviderOrderCode { get; set; }
        public string? ProviderPaymentLinkId { get; set; }

        public DateTimeOffset? PaidAt { get; set; }
        public DateTimeOffset? ExpiredAt { get; set; }
        public string? FailureReason { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public UserProfile User { get; set; } = null!;
        public Package Package { get; set; } = null!;
        public Guid? VerificationId { get; set; }
        // The reservation for which this payment was created.
        public Guid? VerificationReservationId { get; set; }
        public ProjectVerification? Verification { get; set; }
        public AdvertisementTransaction? AdvertisementTransaction { get; set; }
        public List<RefundTransaction> RefundTransactions { get; set; } = [];
    }
}
