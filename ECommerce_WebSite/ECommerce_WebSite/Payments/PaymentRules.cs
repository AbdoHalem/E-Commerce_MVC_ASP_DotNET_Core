using Entities.Models;

namespace ECommerce_WebSite.Payments;

public static class PaymentRules
{
    public static OrderStatus? CustomerCancellation(OrderStatus from) => from switch
    {
        OrderStatus.Pending or OrderStatus.AwaitingPayment => OrderStatus.Cancelled,
        OrderStatus.Processing => OrderStatus.Refunded,
        _ => null
    };

    public static bool CanChange(OrderStatus from, OrderStatus to, bool admin = true)
    {
        if (!admin) return CustomerCancellation(from) == to;
        return (from, to) switch
        {
            (OrderStatus.Pending, OrderStatus.Processing or OrderStatus.Cancelled) => true,
            (OrderStatus.AwaitingPayment, OrderStatus.Cancelled) => true,
            (OrderStatus.PaymentReview, OrderStatus.Processing or OrderStatus.Cancelled or OrderStatus.Refunded) => true,
            (OrderStatus.Processing, OrderStatus.Shipped or OrderStatus.Refunded) => true,
            (OrderStatus.RefundPending, OrderStatus.Refunded) => true,
            (OrderStatus.Shipped, OrderStatus.Delivered) => true,
            _ => false
        };
    }

    public static WebhookEventStatus Apply(PaymentAttempt p, Notification n)
    {
        if (n.Signal == Signal.Ignore || p.Status == PaymentStatus.Refunded ||
            (p.Status == PaymentStatus.Review || p.Order.Status == OrderStatus.RefundPending) && n.Signal != Signal.Refund)
            return WebhookEventStatus.Ignored;

        if (n.Intent != null && p.PaymentIntentId != null && n.Intent != p.PaymentIntentId)
            return Review(p, "PaymentIntentId mismatch. The event references a different payment intent.");
        if (n.Session != null && p.CheckoutSessionId != null && n.Session != p.CheckoutSessionId)
            return Review(p, "CheckoutSessionId mismatch. The event references a different checkout session.");
        if (n.Key != null && n.Key != p.IdempotencyKey)
            return Review(p, "IdempotencyKey mismatch. The event references a different payment attempt.");

        p.PaymentIntentId ??= n.Intent;
        p.CheckoutSessionId ??= n.Session;
        var order = p.Order;
        if (n.Signal is Signal.Failed or Signal.Expired)
        {
            if (p.Status != PaymentStatus.Reserved || order.Status != OrderStatus.AwaitingPayment) return WebhookEventStatus.Ignored;
            Release(order);
            p.Status = n.Signal == Signal.Failed ? PaymentStatus.Failed : PaymentStatus.Expired;
            order.Status = OrderStatus.Cancelled;
            return WebhookEventStatus.Applied;
        }

        if (n.Partial)
            return Review(p, $"Partial refund received. Full amount {p.Amount}, refunded {Amount(n.Amount)} (minor units).");

        var issues = new List<string>();
        if (string.IsNullOrWhiteSpace(n.Intent))
            issues.Add("Missing PaymentIntentId.");
        if (n.Amount != p.Amount)
            issues.Add($"Amount mismatch (minor units). Expected {p.Amount}, received {Amount(n.Amount)}.");
        if (n.Currency != p.Currency)
            issues.Add($"Currency mismatch. Expected {Currency(p.Currency)}, received {Currency(n.Currency)}.");
        if (p.Amount != order.TotalAmount * 100)
            issues.Add($"Order total mismatch (minor units). Expected {order.TotalAmount * 100:0}, stored {p.Amount}.");
        if (issues.Count > 0)
            return Review(p, string.Join(" ", issues));

        if (n.Signal == Signal.Refund)
        {
            if (order.Status is OrderStatus.AwaitingPayment or OrderStatus.Processing or
                OrderStatus.PaymentReview or OrderStatus.RefundPending)
            {
                Release(order);
                order.Status = OrderStatus.Refunded;
            }
            p.Status = PaymentStatus.Refunded;
            p.ReviewReason = null;
            return WebhookEventStatus.Applied;
        }

        if (p.Status == PaymentStatus.Paid) return WebhookEventStatus.Ignored;
        // A card can succeed after an earlier decline released this reservation.
        if (p.Status != PaymentStatus.Reserved || order.Status != OrderStatus.AwaitingPayment)
            return Review(p, p.ManuallyCancelled
                ? "Late payment webhook received after manual cancellation. Stock was already restored."
                : p.Status == PaymentStatus.Expired
                    ? "Payment succeeded after the reservation expired and stock was released."
                    : "Payment succeeded after cancellation or release of the stock reservation.");
        p.Status = PaymentStatus.Paid;
        order.Status = OrderStatus.Processing;
        return WebhookEventStatus.Applied;
    }

    private static string Amount(long? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "missing";

    private static string Currency(string? value) => string.IsNullOrWhiteSpace(value) ? "missing" :
        value.Length == 3 && value.All(char.IsAsciiLetter) ? value.ToUpperInvariant() : "invalid";

    internal static WebhookEventStatus Review(PaymentAttempt p, string reason)
    {
        p.Status = PaymentStatus.Review;
        p.ReviewReason = reason.Length <= 256 ? reason : reason[..256];
        if (p.Order.Status is OrderStatus.Processing or OrderStatus.AwaitingPayment)
            p.Order.Status = OrderStatus.PaymentReview;
        return WebhookEventStatus.Review;
    }

    public static void Release(Order order)
    {
        foreach (var line in order.Items)
            line.Product.StockQuantity = checked(line.Product.StockQuantity + line.Quantity);
    }
}
