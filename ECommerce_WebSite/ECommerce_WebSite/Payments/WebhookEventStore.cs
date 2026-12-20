using Entities.Data;
using Entities.Models;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Payments;

public sealed class WebhookEventStore(ECommContext db) : IWebhookEventStore
{
    public async Task ProcessOnceAsync(Notification message, string hash,
        Func<Task<WebhookEventStatus>> apply)
    {
        var events = db.WebhookEvents;
        if (await events.AnyAsync(x => x.EventId == message.EventId)) return;

        for (var attempt = 0; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            try
            {
                var receipt = new WebhookEvent
                {
                    EventId = message.EventId, EventType = message.Type, PayloadHash = hash
                };
                events.Add(receipt);
                // Claim this ID before touching the order. Roll back both on any failure.
                await db.SaveChangesAsync();
                receipt.Status = await apply();
                receipt.ProcessedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return;
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                if (await events.AnyAsync(x => x.EventId == message.EventId)) return;
                if (ex is not DbUpdateConcurrencyException || attempt >= 2) throw;
            }
        }
    }
}
