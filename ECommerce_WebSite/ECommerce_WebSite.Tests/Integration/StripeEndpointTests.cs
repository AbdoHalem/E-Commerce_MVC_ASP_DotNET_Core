using System.Net;
using System.Security.Cryptography;
using System.Text;
using ECommerce_WebSite.Payments;
using Entities.Data;
using Entities.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerce_WebSite.Tests.Integration;

public class StripeEndpointTests
{
    private readonly string secret = Guid.NewGuid().ToString("N");

    [Fact]
    public void InvalidSignatureIsRejected()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Stripe:WebhookSecret"] = secret }).Build();
        var gateway = new StripeGateway(config);
        Assert.Null(gateway.Verify("{}", ""));
        Assert.Null(gateway.Verify("{}", "malformed"));
        Assert.Null(gateway.Verify("{}", $"t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()},v1=deadbeef"));
    }

    [Fact]
    public void DuplicatePaidSignalCannotUndoShipping()
    {
        var payment = new PaymentAttempt
        {
            Order = new Order { Status = OrderStatus.AwaitingPayment, TotalAmount = 10 }, Amount = 1000
        };
        var message = new Notification("evt", "payment_intent.succeeded", Signal.Paid, null, "pi", null, 1000, "egp");
        Assert.Equal(WebhookEventStatus.Applied, PaymentRules.Apply(payment, message));
        payment.Order.Status = OrderStatus.Shipped;
        Assert.Equal(WebhookEventStatus.Ignored, PaymentRules.Apply(payment, message));
        Assert.Equal(OrderStatus.Shipped, payment.Order.Status);
        Assert.False(PaymentRules.CanChange(OrderStatus.AwaitingPayment, OrderStatus.Processing));
    }

    [Fact]
    public async Task SignedRetryReturnsOkTwiceAndCreatesOneReceipt()
    {
        using var root = new CustomWebApplicationFactory();
        using var factory = root.WithWebHostBuilder(b => b.UseSetting("Stripe:WebhookSecret", secret));
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ECommContext>();
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Order = new Order
            {
                User = new App_User { Id = "buyer", FullName = "Test" }, UserId = "buyer",
                Address = new Address { UserId = "buyer", City = "Cairo", Country = "EG", Street = "A", Zip = "1" },
                OrderNumber = "test", TotalAmount = 750, Status = OrderStatus.AwaitingPayment
            },
            PaymentIntentId = "pi_retry", IdempotencyKey = "test", Amount = 75000
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        const string path = "/webhooks/stripe";
        var body = $$$"""
            {"id":"evt_retry","object":"event","api_version":"{{{Stripe.StripeConfiguration.ApiVersion}}}",
             "type":"payment_intent.succeeded","livemode":false,
             "data":{"object":{"object":"payment_intent","id":"pi_retry","currency":"egp","amount_received":75000}} }
            """;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, new StringContent(body))).StatusCode);
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{time}.{body}"))).ToLowerInvariant();
        client.DefaultRequestHeaders.Add("Stripe-Signature", $"t={time},v1={signature}");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, new StringContent(body + " "))).StatusCode);
        Assert.Empty(db.WebhookEvents);
        for (var i = 0; i < 2; i++)
        {
            var response = await client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(OrderStatus.Processing, db.Orders.Single().Status);
        Assert.Equal("evt_retry", db.WebhookEvents.Single().EventId);
    }
}
