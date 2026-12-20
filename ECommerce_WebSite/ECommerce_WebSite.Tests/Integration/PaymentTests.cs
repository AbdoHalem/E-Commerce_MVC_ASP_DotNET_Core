using ECommerce_WebSite.Controllers;
using ECommerce_WebSite.Payments;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Data;
using Entities.Models;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ECommerce_WebSite.Tests.Integration;

public sealed class PaymentTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();
    private readonly Mock<IPaymentGatewayService> gateway = new();
    private readonly Guid request = Guid.NewGuid();

    private ECommContext Open() => new(new DbContextOptionsBuilder<ECommContext>()
        .UseSqlite($"Data Source={path};Pooling=False").Options);

    public PaymentTests()
    {
        using var db = Open();
        db.Database.EnsureCreated();
        db.Users.Add(new App_User { Id = "buyer", FullName = "Buyer" });
        db.Addresses.Add(new Address { Id = 1, UserId = "buyer", City = "Cairo", Country = "EG", Street = "A", Zip = "1" });
        db.Products.Single(x => x.Id == 5).StockQuantity = 1;
        db.SaveChanges();
        gateway.Setup(x => x.CreateAsync(It.IsAny<PaymentAttempt>()))
            .ReturnsAsync((PaymentAttempt p) => new HostedCheckout("cs_" + p.IdempotencyKey, "https://checkout.stripe.com/test"));
    }

    public void Dispose() => File.Delete(path);

    private OrderPaymentService Service(ECommContext db) => new(new UnitOfWork(db), gateway.Object,
        new WebhookEventStore(db), NullLogger<OrderPaymentService>.Instance);

    private async Task<Notification> Reserve(Guid? id = null)
    {
        using var db = Open();
        var session = await Service(db).CheckoutAsync("buyer", 1, id ?? request,
            [new() { ProductId = 5, Quantity = 1, Price = 0.01m }]);
        return new("evt", "checkout.session.completed", Signal.Paid, session.Id[3..], "pi", session.Id, 75000, "egp");
    }

    private async Task Deliver(Notification n)
    {
        using var db = Open();
        await Service(db).ProcessAsync(n, "test");
    }

    [Fact]
    public async Task SameFormAndBothSuccessEventsConfirmOnce()
    {
        var n = await Reserve();
        Assert.Equal(n, await Reserve());
        await Deliver(n with { EventId = "first", Type = "payment_intent.succeeded", Session = null });
        await Deliver(n);
        await Deliver(n with { EventId = "late", Signal = Signal.Expired });
        using var db = Open();
        Assert.Equal(OrderStatus.Processing, db.Orders.Single().Status);
        Assert.Equal(PaymentStatus.Paid, db.PaymentAttempts.Single().Status);
        Assert.Equal(1, db.WebhookEvents.Count(x => x.Status == WebhookEventStatus.Applied));
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task ConcurrentDeliveryClaimsOneReceipt()
    {
        var n = await Reserve();
        using var barrier = new Barrier(2);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            barrier.SignalAndWait();
            await Deliver(n);
        })));
        using var db = Open();
        Assert.Equal(WebhookEventStatus.Applied, db.WebhookEvents.Single().Status);
        Assert.Equal(OrderStatus.Processing, db.Orders.Single().Status);
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
    }

    [Theory]
    [InlineData(Signal.Expired)]
    [InlineData(Signal.Failed)]
    public async Task FailureReleasesOnceAndLatePaymentNeedsReview(Signal signal)
    {
        var n = await Reserve();
        await Deliver(n with { Signal = signal });
        await Deliver(n with { Signal = signal, EventId = "second" });
        using var db = Open();
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        Assert.Equal(OrderStatus.Cancelled, db.Orders.AsNoTracking().Single().Status);
        await Deliver(n with { EventId = "late" });
        Assert.Equal(OrderStatus.Cancelled, db.Orders.Single().Status);
        Assert.Contains(signal == Signal.Expired ? "reservation expired" : "release of the stock reservation",
            db.PaymentAttempts.Single().ReviewReason);
        Assert.Equal(PaymentStatus.Review, db.PaymentAttempts.Single().Status);
    }

    [Theory]
    [InlineData(1, "egp")]
    [InlineData(75000, "usd")]
    public async Task MismatchBlocksFulfillment(long amount, string currency)
    {
        var n = await Reserve();
        await Deliver(n with { Amount = amount, Currency = currency });
        await Deliver(n with { EventId = "later" });
        using var db = Open();
        Assert.Equal(OrderStatus.PaymentReview, db.Orders.Single().Status);
        Assert.Contains(amount == 1 ? "Expected 75000, received 1" : "Expected EGP, received USD",
            db.PaymentAttempts.Single().ReviewReason);
        Assert.Equal(PaymentStatus.Review, db.PaymentAttempts.Single().Status);
        Assert.False(await Service(db).ChangeStatusAsync(1, OrderStatus.Shipped, null, admin: true));
    }

    [Fact]
    public async Task CompetingCheckoutsCannotOversell()
    {
        using var barrier = new Barrier(2);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            barrier.SignalAndWait();
            try { await Reserve(Guid.NewGuid()); return true; }
            catch (CheckoutException) { return false; }
        })));
        Assert.Single(outcomes.Where(x => x));
        using var db = Open();
        Assert.Single(db.PaymentAttempts);
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task OtherCustomerCannotReadCancelOrUseAddress()
    {
        await Reserve();
        using var db = Open();
        var service = Service(db);
        var controller = new OrderController(new UnitOfWork(db), service);
        ControllerTestHelper.SetupControllerContext(controller, "other");
        var order = db.Orders.Single();
        Assert.IsType<NotFoundResult>(await controller.Details(order.Id));
        await controller.Cancel(order.Id);
        await Assert.ThrowsAsync<CheckoutException>(() => service.CheckoutAsync("other", 1, request,
            [new() { ProductId = 5, Quantity = 1 }]));
        Assert.Equal(OrderStatus.AwaitingPayment, order.Status);
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task RefundBeforeSuccessCannotReopenOrder()
    {
        var n = await Reserve();
        await Deliver(n with { Signal = Signal.Refund, Session = null });
        await Deliver(n with { EventId = "late" });
        using var db = Open();
        Assert.Equal(PaymentStatus.Refunded, db.PaymentAttempts.Single().Status);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task UnlinkedReservationExpiresAfterGracePeriod()
    {
        gateway.Setup(x => x.CreateAsync(It.IsAny<PaymentAttempt>())).ThrowsAsync(new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => Reserve());
        using var db = Open();
        db.Orders.Single().OrderDate = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        await ReservationCleanup.ReleaseUnlinkedAsync(db, default);
        await ReservationCleanup.ReleaseUnlinkedAsync(db, default);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        Assert.Equal(PaymentStatus.Expired, db.PaymentAttempts.Single().Status);
    }

    [Fact]
    public async Task LostResponseReplaysThePersistedKey()
    {
        var keys = new List<string>();
        gateway.Setup(x => x.CreateAsync(It.IsAny<PaymentAttempt>()))
            .Returns((PaymentAttempt payment) =>
            {
                keys.Add(payment.IdempotencyKey);
                if (keys.Count == 1) throw new TimeoutException();
                return Task.FromResult(new HostedCheckout("cs_" + payment.IdempotencyKey, "https://checkout.stripe.com/test"));
            });
        await Assert.ThrowsAsync<TimeoutException>(() => Reserve());
        await Reserve();
        Assert.Equal(keys[0], keys[1]);
        using var db = Open();
        Assert.Single(db.Orders);
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task RejectedCreationCompensatesReservation()
    {
        gateway.Setup(x => x.CreateAsync(It.IsAny<PaymentAttempt>())).ThrowsAsync(new CheckoutException("rejected"));
        await Assert.ThrowsAsync<CheckoutException>(() => Reserve());
        using var db = Open();
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        Assert.Equal(PaymentStatus.Failed, db.PaymentAttempts.Single().Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingUnpaidOrderReleasesOnceAndLateSuccessOnlyFlagsPayment(bool admin)
    {
        var n = await Reserve();
        using var db = Open();
        var service = Service(db);
        var id = db.Orders.Single().Id;
        if (admin)
            Assert.True(await service.ChangeStatusAsync(id, OrderStatus.Cancelled, null, admin: true));
        else
        {
            var controller = new OrderController(new UnitOfWork(db), service);
            ControllerTestHelper.SetupControllerContext(controller, "buyer");
            await controller.Cancel(id);
        }
        Assert.Equal(PaymentStatus.Failed, db.PaymentAttempts.Single().Status);
        Assert.False(await service.ChangeStatusAsync(id, OrderStatus.Cancelled, "buyer"));
        await Deliver(n);
        await Deliver(n with { Signal = Signal.Expired, EventId = "expired" });
        db.ChangeTracker.Clear();
        Assert.Equal(OrderStatus.Cancelled, db.Orders.Single().Status);
        Assert.Contains("manual cancellation", db.PaymentAttempts.Single().ReviewReason);
        Assert.Equal(PaymentStatus.Review, db.PaymentAttempts.Single().Status);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        gateway.Verify(x => x.RefundAsync(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessingRefundCallsGatewayBeforeStockReleaseAndIgnoresWebhookReplay(bool admin)
    {
        var n = await Reserve();
        await Deliver(n);
        using var db = Open();
        var service = Service(db);
        var id = db.Orders.Single().Id;
        Assert.False(await service.ChangeStatusAsync(id, OrderStatus.Refunded, "other"));
        gateway.Setup(x => x.RefundAsync("pi")).Returns(async () =>
        {
            using var concurrent = Open();
            Assert.Equal(0, concurrent.Products.Find(5)!.StockQuantity);
            Assert.False(await Service(concurrent).ChangeStatusAsync(id, OrderStatus.Shipped, null, true));
            return "re_test";
        });
        if (admin)
            Assert.True(await service.ChangeStatusAsync(id, OrderStatus.Refunded, null, true));
        else
        {
            var controller = new OrderController(new UnitOfWork(db), service);
            ControllerTestHelper.SetupControllerContext(controller, "buyer");
            await controller.Cancel(id, refund: true);
        }
        Assert.False(await service.ChangeStatusAsync(id, OrderStatus.Refunded, "buyer"));
        await Deliver(n with { Signal = Signal.Refund, EventId = "refund" });
        db.ChangeTracker.Clear();
        Assert.Equal(OrderStatus.Refunded, db.Orders.Single().Status);
        Assert.Equal(PaymentStatus.Refunded, db.PaymentAttempts.Single().Status);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        gateway.Verify(x => x.RefundAsync("pi"), Times.Once);
    }

    [Theory]
    [InlineData(OrderStatus.Processing, PaymentStatus.Paid, 0)]
    [InlineData(OrderStatus.Cancelled, PaymentStatus.Failed, 1)]
    [InlineData(OrderStatus.Refunded, PaymentStatus.Refunded, 1)]
    public async Task AdminCanResolveReview(OrderStatus target, PaymentStatus expected, int stock)
    {
        var n = await Reserve();
        await Deliver(n with { Amount = 1 });
        gateway.Setup(x => x.RefundAsync("pi")).ReturnsAsync("re_test");
        using var db = Open();
        var id = db.Orders.Single().Id;
        var service = Service(db);
        Assert.False(await service.ChangeStatusAsync(id, target, "buyer"));
        Assert.Contains("Amount mismatch", db.PaymentAttempts.Single().ReviewReason);
        Assert.True(await service.ChangeStatusAsync(id, target, null, true));
        db.ChangeTracker.Clear();
        Assert.Equal(target, db.Orders.Single().Status);
        Assert.Equal(expected, db.PaymentAttempts.Single().Status);
        Assert.Null(db.PaymentAttempts.Single().ReviewReason);
        Assert.Equal(stock, db.Products.Find(5)!.StockQuantity);
        gateway.Verify(x => x.RefundAsync("pi"), target == OrderStatus.Refunded ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task UnconfirmedRefundBlocksShipmentUntilAdminRetry()
    {
        await Deliver(await Reserve());
        gateway.SetupSequence(x => x.RefundAsync("pi"))
            .ThrowsAsync(new TimeoutException()).ReturnsAsync("re_test");
        using var db = Open();
        var id = db.Orders.Single().Id;
        await Assert.ThrowsAsync<RefundException>(() => Service(db).ChangeStatusAsync(id, OrderStatus.Refunded, "buyer"));
        db.ChangeTracker.Clear();
        Assert.Equal(OrderStatus.RefundPending, db.Orders.Single().Status);
        Assert.Equal(PaymentStatus.Paid, db.PaymentAttempts.Single().Status);
        Assert.Equal(0, db.Products.Find(5)!.StockQuantity);
        Assert.False(await Service(db).ChangeStatusAsync(id, OrderStatus.Shipped, null, true));
        Assert.True(await Service(db).ChangeStatusAsync(id, OrderStatus.Refunded, null, true));
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task RefundWebhookCanWinWhileGatewayCallIsInFlight()
    {
        var n = await Reserve();
        await Deliver(n);
        gateway.Setup(x => x.RefundAsync("pi")).Returns(async () =>
        {
            await Deliver(n with { Signal = Signal.Refund, EventId = "refund" });
            return "re_test";
        });
        using var db = Open();
        var id = db.Orders.Single().Id;
        Assert.True(await Service(db).ChangeStatusAsync(id, OrderStatus.Refunded, "buyer"));
        db.ChangeTracker.Clear();
        Assert.Equal(OrderStatus.Refunded, db.Orders.Single().Status);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task StaleAdminCancellationCannotReleaseCustomerStockTwice()
    {
        await Reserve();
        using var stale = Open();
        var order = stale.Orders.Include(x => x.Payment).Single();
        using var customer = Open();
        Assert.True(await Service(customer).ChangeStatusAsync(order.Id, OrderStatus.Cancelled, "buyer"));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            Service(stale).ChangeStatusAsync(order.Id, OrderStatus.Cancelled, null, true));
        using var check = Open();
        Assert.Equal(1, check.Products.Find(5)!.StockQuantity);
        Assert.Equal(OrderStatus.Cancelled, check.Orders.Single().Status);
    }

    [Fact]
    public async Task AdminReviewWithoutIntentRestoresStockLocally()
    {
        var n = await Reserve();
        await Deliver(n with { Intent = null });
        using var db = Open();
        var order = db.Orders.Single();
        Assert.Equal(OrderStatus.PaymentReview, order.Status);
        Assert.True(await Service(db).ChangeStatusAsync(order.Id, OrderStatus.Refunded, null, true));
        db.ChangeTracker.Clear();
        Assert.Equal(PaymentStatus.Refunded, db.PaymentAttempts.Single().Status);
        Assert.Equal(OrderStatus.Refunded, db.Orders.Single().Status);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
        gateway.Verify(x => x.RefundAsync(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData("intent", "PaymentIntentId mismatch")]
    [InlineData("session", "CheckoutSessionId mismatch")]
    [InlineData("key", "IdempotencyKey mismatch")]
    [InlineData("missing", "Missing PaymentIntentId")]
    [InlineData("partial", "Partial refund received")]
    [InlineData("total", "Order total mismatch")]
    public async Task ReviewDetailsPersistAndReachAdmin(string trigger, string expected)
    {
        var n = await Reserve();
        using var db = Open();
        if (trigger is "intent" or "partial")
            await Deliver(n with { EventId = "paid" });
        if (trigger == "total")
        {
            db.Orders.Single().TotalAmount = 751;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        var message = trigger switch
        {
            "intent" => n with { Intent = "pi_wrong" },
            "session" => n with { Session = "cs_wrong" },
            "key" => n with { Key = "wrong" },
            "missing" => n with { Intent = null },
            "partial" => n with { Signal = Signal.Refund, Partial = true, Amount = 300 },
            _ => n
        };
        await Deliver(message);
        var payment = db.PaymentAttempts.Single();
        Assert.Equal(PaymentStatus.Review, payment.Status);
        Assert.Contains(expected, payment.ReviewReason);
        Assert.Equal(n.Session, payment.CheckoutSessionId);
        Assert.Equal(n.Key, payment.IdempotencyKey);
        if (trigger == "intent") Assert.Equal(n.Intent, payment.PaymentIntentId);

        var controller = new global::ECommerce_WebSite.Areas.Admin.Controllers.OrderController(new UnitOfWork(db), Service(db));
        var result = Assert.IsType<ViewResult>(await controller.Details(payment.OrderId));
        var model = Assert.IsType<global::ECommerce_WebSite.Areas.Admin.ViewModels.AdminOrderDetailsVM>(result.Model);
        Assert.Equal(payment.ReviewReason, model.ReviewReason);
        Assert.Equal(payment.PaymentIntentId, model.PaymentIntentId);
        Assert.Equal(payment.CheckoutSessionId, model.CheckoutSessionId);
    }

    [Fact]
    public async Task FullRefundWebhookClearsPartialRefundReview()
    {
        var n = await Reserve();
        await Deliver(n);
        await Deliver(n with { Signal = Signal.Refund, Partial = true, Amount = 300, EventId = "partial" });
        await Deliver(n with { Signal = Signal.Refund, EventId = "full" });
        using var db = Open();
        var payment = db.PaymentAttempts.Single();
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Null(payment.ReviewReason);
        Assert.Equal(1, db.Products.Find(5)!.StockQuantity);
    }

    [Fact]
    public async Task ConflictingOrderIdentifiersRequireReviewWithoutFulfillment()
    {
        using var db = Open();
        db.Products.Find(5)!.StockQuantity = 2;
        await db.SaveChangesAsync();
        var first = await Reserve();
        var second = await Reserve(Guid.NewGuid());
        await Deliver(first with { Session = second.Session });
        Assert.Equal(2, db.PaymentAttempts.Count());
        Assert.All(db.PaymentAttempts, payment =>
        {
            Assert.Contains("different payment attempts", payment.ReviewReason);
            Assert.Null(payment.PaymentIntentId);
        });
        Assert.All(db.Orders, order => Assert.Equal(OrderStatus.PaymentReview, order.Status));
    }
}
