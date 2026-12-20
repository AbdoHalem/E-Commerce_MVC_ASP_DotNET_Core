using Entities.Data;
using Entities.Models;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Payments;

// A crash before Stripe receives the request leaves no session to emit an expiry event.
public sealed class ReservationCleanup(IServiceScopeFactory scopes, ILogger<ReservationCleanup> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ECommContext>();
                await ReleaseUnlinkedAsync(db, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Reservation cleanup will retry after {ErrorType}", ex.GetType().Name);
            }
        }
    }

    public static async Task ReleaseUnlinkedAsync(ECommContext db, CancellationToken token)
    {
        // Sessions have a fixed one-hour lifetime. Allow an extra 15 minutes for delivery.
        var cutoff = DateTime.UtcNow.AddMinutes(-75);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var stale = await db.PaymentAttempts
            .Where(p => p.Status == PaymentStatus.Reserved && p.CheckoutSessionId == null &&
                p.PaymentIntentId == null && p.Order.OrderDate < cutoff &&
                p.Order.Status == OrderStatus.AwaitingPayment)
            .OrderBy(p => p.Id).Take(50)
            .Include(p => p.Order).ThenInclude(o => o.Items).ThenInclude(i => i.Product)
            .ToListAsync(token);
        foreach (var payment in stale)
        {
            PaymentRules.Release(payment.Order);
            payment.Status = PaymentStatus.Expired;
            payment.Order.Status = OrderStatus.Cancelled;
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }
}
