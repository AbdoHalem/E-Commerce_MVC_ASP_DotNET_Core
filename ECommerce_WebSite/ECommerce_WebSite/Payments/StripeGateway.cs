using Entities.Models;
using Stripe;
using Stripe.Checkout;

namespace ECommerce_WebSite.Payments;

public sealed class StripeGateway(IConfiguration config) : IPaymentGatewayService
{
    private StripeClient Client()
    {
        var key = config["Stripe:SecretKey"];
        if (key?.StartsWith("sk_test_", StringComparison.Ordinal) != true)
            throw new CheckoutException("Stripe Test Mode is unavailable.");
        return new StripeClient(key);
    }

    public async Task<HostedCheckout> CreateAsync(PaymentAttempt payment)
    {
        if (!Uri.TryCreate(config["Stripe:StoreUrl"], UriKind.Absolute, out var origin)
            || origin.Scheme != "https" || string.IsNullOrWhiteSpace(config["Stripe:WebhookSecret"]))
            throw new CheckoutException("Stripe Test Mode is unavailable.");

        var metadata = new Dictionary<string, string> { ["halem_attempt"] = payment.IdempotencyKey };
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            ExpiresAt = DateTime.SpecifyKind(payment.Order.OrderDate, DateTimeKind.Utc).AddHours(1),
            AllowedPaymentMethodTypes = ["card"],
            SuccessUrl = new Uri(origin, $"/Order/Details/{payment.OrderId}").AbsoluteUri,
            CancelUrl = new Uri(origin, "/Order/Index").AbsoluteUri,
            Metadata = metadata,
            PaymentIntentData = new() { Metadata = metadata },
            LineItems = [new()
            {
                Quantity = 1,
                PriceData = new()
                {
                    Currency = payment.Currency,
                    UnitAmount = payment.Amount,
                    ProductData = new() { Name = $"Halem Store • Stripe Test Mode • Order {payment.OrderId}" }
                }
            }]
        };
        try
        {
            var session = await Client().V1.Checkout.Sessions.CreateAsync(options,
                new RequestOptions { IdempotencyKey = payment.IdempotencyKey });
            return new(session.Id, session.Url);
        }
        catch (StripeException ex) when ((int)ex.HttpStatusCode is 400 or 401 or 403)
        {
            throw new CheckoutException("Stripe rejected this test checkout. Please review your order.");
        }
    }

    public async Task<string> GetPaymentStatusAsync(string intent) =>
        (await Client().V1.PaymentIntents.GetAsync(intent)).Status;

    public async Task<string> RefundAsync(string intent)
    {
        var refunds = Client().V1.Refunds;
        var refund = await refunds.CreateAsync(new RefundCreateOptions { PaymentIntent = intent },
            new RequestOptions { IdempotencyKey = $"full-refund-{intent}" });
        // A replay can return the original pending response even after settlement.
        if (refund.Status == "pending")
            refund = await refunds.GetAsync(refund.Id);
        if (refund.Status != "succeeded") throw new RefundException();
        return refund.Id;
    }

    public Notification? Verify(string body, string signature)
    {
        var secret = config["Stripe:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(secret)) return null;
        Event e;
        try { e = EventUtility.ConstructEvent(body, signature, secret); }
        catch (Exception ex) when (ex is StripeException or FormatException or ArgumentException
            or IndexOutOfRangeException or OverflowException or Newtonsoft.Json.JsonException) { return null; }
        if (e.Livemode || string.IsNullOrEmpty(e.Id)) return null;
        const string tag = "halem_attempt";
        return (e.Type, e.Data.Object) switch
        {
            ("checkout.session.completed" or "checkout.session.expired", Session s) =>
                new(e.Id, e.Type, e.Type == "checkout.session.expired" ? Signal.Expired :
                    s.PaymentStatus == "paid" ? Signal.Paid : Signal.Ignore,
                    s.Metadata?.GetValueOrDefault(tag), s.PaymentIntentId, s.Id, s.AmountTotal, s.Currency),
            ("payment_intent.succeeded" or "payment_intent.payment_failed", PaymentIntent p) =>
                new(e.Id, e.Type, e.Type == "payment_intent.succeeded" ? Signal.Paid : Signal.Failed,
                    p.Metadata?.GetValueOrDefault(tag), p.Id, null, p.AmountReceived, p.Currency),
            ("charge.refunded", Charge c) =>
                new(e.Id, e.Type, Signal.Refund, c.Metadata?.GetValueOrDefault(tag),
                    c.PaymentIntentId, null, c.AmountRefunded, c.Currency, !c.Refunded),
            _ => new(e.Id, e.Type, Signal.Ignore, null, null, null, null, null)
        };
    }
}
