using ECommerce_WebSite.Payments;
using Entities.Models;

namespace ECommerce_WebSite.Tests;

public class PaymentRulesTests
{
    [Theory]
    [InlineData(OrderStatus.Pending, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.AwaitingPayment, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Processing, OrderStatus.Refunded)]
    public void CustomerCanOnlySelectTheDisplayedAction(OrderStatus from, OrderStatus target)
    {
        Assert.Equal(target, PaymentRules.CustomerCancellation(from));
        Assert.Equal(target, Enum.GetValues<OrderStatus>().Single(to => PaymentRules.CanChange(from, to, false)));
    }

    [Theory]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Refunded)]
    public void NeitherRoleCanReopenTerminalOrders(OrderStatus status)
    {
        Assert.Null(PaymentRules.CustomerCancellation(status));
        Assert.DoesNotContain(Enum.GetValues<OrderStatus>(), to => PaymentRules.CanChange(status, to));
    }

    [Fact]
    public void OnlyAdminsResolveReview()
    {
        Assert.Null(PaymentRules.CustomerCancellation(OrderStatus.PaymentReview));
        Assert.Equal(new[] { OrderStatus.Processing, OrderStatus.Cancelled, OrderStatus.Refunded },
            Enum.GetValues<OrderStatus>().Where(to => PaymentRules.CanChange(OrderStatus.PaymentReview, to)));
        Assert.False(PaymentRules.CanChange(OrderStatus.Processing, OrderStatus.Cancelled));
        Assert.False(PaymentRules.CanChange(OrderStatus.AwaitingPayment, OrderStatus.Refunded));
        Assert.False(PaymentRules.CanChange(OrderStatus.RefundPending, OrderStatus.Shipped));
    }

    [Fact]
    public void ReviewExplainsAllMissingPaymentDataAndBoundsTheReason()
    {
        var p = new PaymentAttempt
        {
            Order = new Order { Status = OrderStatus.AwaitingPayment, TotalAmount = 10 },
            Amount = 1000
        };
        var n = new Notification("evt", "payment_intent.succeeded", Signal.Paid, null, null, null, null, null);
        Assert.Equal(WebhookEventStatus.Review, PaymentRules.Apply(p, n));
        Assert.Contains("Missing PaymentIntentId", p.ReviewReason);
        Assert.Contains("Expected 1000, received missing", p.ReviewReason);
        Assert.Contains("Expected EGP, received missing", p.ReviewReason);
        Assert.InRange(p.ReviewReason!.Length, 1, 256);
    }
}
