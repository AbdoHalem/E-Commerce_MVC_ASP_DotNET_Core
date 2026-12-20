using ECommerce_WebSite.Models.ViewModels;
using Entities.Models;
using Entities.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;

namespace ECommerce_WebSite.Payments;

public sealed class OrderPaymentService(IUnitOfWork work, IPaymentGatewayService gateway,
    IWebhookEventStore events, ILogger<OrderPaymentService> log) : IOrderPaymentService
{
    public async Task<HostedCheckout> CheckoutAsync(string owner, int address, Guid request, List<CartItemVM> cart)
    {
        if (string.IsNullOrWhiteSpace(owner) || request == Guid.Empty || cart.Count == 0 ||
            cart.Any(x => x.Quantity <= 0) ||
            !(await work.addressRepo.FindAllAsync(a => a.UserId == owner && a.Id == address))
                .Any(a => a.Id == address && a.UserId == owner))
            throw new CheckoutException("Invalid address or basket.");

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{owner}:{request:N}")));
        var payment = (await work.paymentRepo.FindAllAsync(x => x.IdempotencyKey == key &&
            x.Order.UserId == owner, false, x => x.Order, x => x.Order.Items)).SingleOrDefault();
        if (payment == null)
            payment = await ReserveAsync(owner, address, key, cart);
        else if (payment.Status != PaymentStatus.Reserved || payment.Order.ShippingAddressId != address ||
            payment.Order.OrderDate < DateTime.UtcNow.AddMinutes(-25) ||
            !payment.Order.Items.Select(i => (i.ProductId, i.Quantity)).OrderBy(i => i.ProductId)
                .SequenceEqual(cart.Select(i => (i.ProductId, i.Quantity)).OrderBy(i => i.ProductId)))
            throw new CheckoutException("This checkout has changed or closed. Reload your cart.");

        // Never hold inventory locks across a network call. Retries replay the persisted request.
        HostedCheckout checkout;
        try { checkout = await gateway.CreateAsync(payment); }
        catch (CheckoutException)
        {
            await using var tx = await work.BeginTransactionAsync();
            await LoadItemsAsync(payment.Order);
            PaymentRules.Release(payment.Order);
            payment.Status = PaymentStatus.Failed;
            payment.Order.Status = OrderStatus.Cancelled;
            await work.SaveTransactAsync();
            await tx.CommitAsync();
            throw;
        }
        payment.CheckoutSessionId = checkout.Id;
        await work.SaveTransactAsync();
        log.LogInformation("Order {OrderId} reserved for session {CheckoutSessionId}", payment.OrderId, checkout.Id);
        return checkout;
    }

    private async Task<PaymentAttempt> ReserveAsync(string owner, int address, string key, List<CartItemVM> cart)
    {
        await using var tx = await work.BeginTransactionAsync();
        try
        {
            var ids = cart.Select(x => x.ProductId).Distinct().ToArray();
            var products = (await work.productRepo.FindAllAsync(p => ids.Contains(p.Id), false))
                .ToDictionary(p => p.Id);
            var order = new Order
            {
                UserId = owner, ShippingAddressId = address, OrderDate = DateTime.UtcNow,
                OrderNumber = $"ORD-{Guid.NewGuid():N}", Status = OrderStatus.AwaitingPayment
            };
            foreach (var item in cart)
            {
                if (!products.TryGetValue(item.ProductId, out var product) || !product.IsActive ||
                    product.Price <= 0 || product.StockQuantity < item.Quantity)
                    throw new CheckoutException("One or more items are unavailable in that quantity.");
                product.StockQuantity -= item.Quantity;
                order.Items.Add(new Order_Item
                {
                    ProductId = product.Id, Product = product, Quantity = item.Quantity,
                    UnitPrice = product.Price, LineTotal = product.Price * item.Quantity
                });
            }
            order.TotalAmount = order.Items.Sum(x => x.LineTotal);
            if (order.TotalAmount * 100 > 99999999)
                throw new CheckoutException("The total exceeds the checkout limit.");
            order.Payment = new PaymentAttempt
            {
                Order = order, Amount = checked((long)(order.TotalAmount * 100)), IdempotencyKey = key
            };
            work.orderRepo.Add(order);
            await work.SaveTransactAsync();
            await tx.CommitAsync();
            return order.Payment;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public Task ProcessAsync(Notification n, string hash) => events.ProcessOnceAsync(n, hash, async () =>
    {
        if (n.Signal == Signal.Ignore) return WebhookEventStatus.Ignored;
        var matches = await work.paymentRepo.FindAllAsync(x =>
            (n.Key != null && x.IdempotencyKey == n.Key) ||
            (n.Intent != null && x.PaymentIntentId == n.Intent) ||
            (n.Session != null && x.CheckoutSessionId == n.Session), false, x => x.Order);
        if (matches.Count == 0) return WebhookEventStatus.Ignored;
        if (matches.Count > 1)
        {
            // Never copy an identifier from one payment to another or fulfill an ambiguous event.
            foreach (var match in matches.Where(x => x.Status != PaymentStatus.Refunded))
            {
                PaymentRules.Review(match, "Identifier mismatch. PaymentIntentId, CheckoutSessionId or IdempotencyKey point to different payment attempts.");
                log.LogWarning("Conflicting identifiers on event {EventId} for order {OrderId}, intent {PaymentIntentId}",
                    n.EventId, match.OrderId, match.PaymentIntentId);
            }
            return WebhookEventStatus.Review;
        }
        var p = matches[0];
        if (n.Signal != Signal.Paid) await LoadItemsAsync(p.Order);
        var result = PaymentRules.Apply(p, n);
        log.Log(result == WebhookEventStatus.Review ? LogLevel.Warning : LogLevel.Information,
            "Payment {EventId} for order {OrderId}, intent {PaymentIntentId}, session {CheckoutSessionId}: {Result}",
            n.EventId, p.OrderId, p.PaymentIntentId, p.CheckoutSessionId, result);
        return result;
    });

    private async Task LoadItemsAsync(Order order) =>
        order.Items = await work.orderItemRepo.FindAllAsync(x => x.OrderId == order.Id, false, x => x.Product);

    public async Task<bool> ChangeStatusAsync(int id, OrderStatus target, string? customer, bool admin = false)
    {
        var order = await work.orderRepo.GetByIdAsync(id);
        if (order == null || (!admin && (string.IsNullOrWhiteSpace(customer) || customer != order.UserId))
            || !PaymentRules.CanChange(order.Status, target, admin)) return false;

        var payment = (await work.paymentRepo.FindAllAsync(p => p.OrderId == id, false)).SingleOrDefault();
        if (target == OrderStatus.Refunded && !string.IsNullOrWhiteSpace(payment?.PaymentIntentId))
        {
            // Claim the order using its row version before making an irreversible external call.
            // A competing shipment must lose this write or prevent the refund from starting.
            if (order.Status != OrderStatus.RefundPending)
            {
                order.Status = OrderStatus.RefundPending;
                await work.SaveTransactAsync();
            }
            try
            {
                var refundId = await gateway.RefundAsync(payment.PaymentIntentId);
                if (string.IsNullOrWhiteSpace(refundId)) throw new RefundException();
                log.LogInformation("Refund {RefundId} confirmed for order {OrderId}, intent {PaymentIntentId}",
                    refundId, id, payment.PaymentIntentId);
            }
            catch (Exception ex)
            {
                log.LogWarning("Refund unconfirmed for order {OrderId}, intent {PaymentIntentId}: {ErrorType}",
                    id, payment.PaymentIntentId, ex.GetType().Name);
                throw new RefundException();
            }
            // A signed refund event may already have completed the transaction.
            if (await work.orderRepo.Query(o => o.Id == id && o.Status == OrderStatus.Refunded).AnyAsync())
                return true;
        }

        await using var tx = await work.BeginTransactionAsync();
        try
        {
            if (target is OrderStatus.Cancelled or OrderStatus.Refunded)
            {
                await LoadItemsAsync(order);
                PaymentRules.Release(order);
            }
            if (payment != null)
            {
                if (target == OrderStatus.Cancelled) payment.ManuallyCancelled = true;
                if (target is OrderStatus.Processing or OrderStatus.Cancelled or OrderStatus.Refunded)
                    payment.ReviewReason = null;
                payment.Status = target switch
                {
                    OrderStatus.Cancelled => PaymentStatus.Failed,
                    OrderStatus.Refunded => PaymentStatus.Refunded,
                    OrderStatus.Processing => PaymentStatus.Paid,
                    _ => payment.Status
                };
            }
            order.Status = target;
            await work.SaveTransactAsync();
            await tx.CommitAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw;
        }
    }
}
