using ECommerce_WebSite.Models.ViewModels;
using Entities.Models;

namespace ECommerce_WebSite.Payments;

public record HostedCheckout(string Id, string Url);
public enum Signal { Paid, Failed, Expired, Refund, Ignore }
public record Notification(string EventId, string Type, Signal Signal, string? Key,
    string? Intent, string? Session, long? Amount, string? Currency, bool Partial = false);

public interface IPaymentGatewayService
{
    Task<HostedCheckout> CreateAsync(PaymentAttempt payment);
    Task<string> GetPaymentStatusAsync(string intent);
    Task<string> RefundAsync(string intent);
    Notification? Verify(string body, string signature);
}

public interface IWebhookEventStore
{
    Task ProcessOnceAsync(Notification message, string hash,
        Func<Task<WebhookEventStatus>> apply);
}

public interface IOrderPaymentService
{
    Task<HostedCheckout> CheckoutAsync(string owner, int address, Guid request, List<CartItemVM> cart);
    Task ProcessAsync(Notification message, string hash);
    Task<bool> ChangeStatusAsync(int id, OrderStatus target, string? customer, bool admin = false);
}

public class CheckoutException(string message) : Exception(message);

public class RefundException() : Exception("Refund confirmation is outstanding. Shipping is blocked until the refund is resolved.");
