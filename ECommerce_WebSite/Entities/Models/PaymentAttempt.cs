using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Entities.Models;

public enum PaymentStatus { Reserved, Paid, Failed, Expired, Review, Refunded }
public enum WebhookEventStatus { Received, Applied, Ignored, Review }

[Index(nameof(IdempotencyKey), IsUnique = true)]
[Index(nameof(CheckoutSessionId), IsUnique = true)]
[Index(nameof(PaymentIntentId), IsUnique = true)]
public class PaymentAttempt
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    [MaxLength(128)] public string IdempotencyKey { get; set; } = null!;
    [MaxLength(255)] public string? CheckoutSessionId { get; set; }
    [MaxLength(255)] public string? PaymentIntentId { get; set; }
    [MaxLength(256)] public string? ReviewReason { get; set; }
    public bool ManuallyCancelled { get; set; }
    public long Amount { get; set; } // Minor units
    [MaxLength(3)] public string Currency { get; set; } = "egp";
    [ConcurrencyCheck] public PaymentStatus Status { get; set; }
}

[Index(nameof(EventId), IsUnique = true)]
public class WebhookEvent
{
    public long Id { get; set; }
    [MaxLength(255)] public string EventId { get; set; } = null!;
    [MaxLength(128)] public string EventType { get; set; } = null!;
    public WebhookEventStatus Status { get; set; }
    public DateTime? ProcessedAt { get; set; }
    [MaxLength(64)] public string PayloadHash { get; set; } = null!;
}
