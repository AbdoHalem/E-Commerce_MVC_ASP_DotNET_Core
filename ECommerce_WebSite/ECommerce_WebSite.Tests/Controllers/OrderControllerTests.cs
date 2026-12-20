using ECommerce_WebSite.Payments;
using Microsoft.Extensions.Logging.Abstractions;
using ECommerce_WebSite.Controllers;
using ECommerce_WebSite.Extensions;
using ECommerce_WebSite.Models.ViewModels;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Moq;
using System.Linq.Expressions;

namespace ECommerce_WebSite.Tests.Controllers
{
    public class OrderControllerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IEntityRepo<Order>> _mockOrderRepo;
        private readonly Mock<IEntityRepo<Order_Item>> _mockOrderItemRepo;
        private readonly Mock<IEntityRepo<Product>> _mockProductRepo;
        private readonly Mock<IEntityRepo<Address>> _mockAddressRepo;
        private readonly Mock<IDbContextTransaction> _mockTransaction;
        private readonly OrderController _controller;
        private readonly TestSession _session;

        private const string TestUserId = "user-123";
        private const string CartSessionKey = "MyCartSession";

        public OrderControllerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockOrderRepo = new Mock<IEntityRepo<Order>>();
            _mockOrderItemRepo = new Mock<IEntityRepo<Order_Item>>();
            _mockProductRepo = new Mock<IEntityRepo<Product>>();
            _mockAddressRepo = new Mock<IEntityRepo<Address>>();
            _mockTransaction = new Mock<IDbContextTransaction>();

            _mockUnitOfWork.Setup(u => u.orderRepo).Returns(_mockOrderRepo.Object);
            _mockUnitOfWork.Setup(u => u.orderItemRepo).Returns(_mockOrderItemRepo.Object);
            _mockUnitOfWork.Setup(u => u.productRepo).Returns(_mockProductRepo.Object);
            _mockUnitOfWork.Setup(u => u.addressRepo).Returns(_mockAddressRepo.Object);
            _mockUnitOfWork.Setup(u => u.BeginTransactionAsync()).ReturnsAsync(_mockTransaction.Object);

            var payments = new Mock<IEntityRepo<PaymentAttempt>>();
            payments.Setup(x => x.FindAllAsync(It.IsAny<Expression<Func<PaymentAttempt, bool>>>(), false,
                It.IsAny<Expression<Func<PaymentAttempt, object>>[]>())).ReturnsAsync([]);
            _mockUnitOfWork.SetupGet(x => x.paymentRepo).Returns(payments.Object);
            var gateway = new Mock<IPaymentGatewayService>();
            gateway.Setup(x => x.CreateAsync(It.IsAny<PaymentAttempt>())).ReturnsAsync(new HostedCheckout("cs", "https://checkout.stripe.com/test"));
            _controller = new OrderController(_mockUnitOfWork.Object, new OrderPaymentService(
                _mockUnitOfWork.Object, gateway.Object, Mock.Of<IWebhookEventStore>(), NullLogger<OrderPaymentService>.Instance));
            _session = ControllerTestHelper.SetupControllerContext(_controller, TestUserId);
        }

        #region ===================== DETAILS (IDOR SECURITY) =====================
        [Fact]
        public async Task Details_OrderBelongsToAnotherUser_ReturnsNotFound()
        {
            // Arrange: Order belongs to "attacker-999", not TestUserId
            var otherUserOrder = new Order { Id = 10, UserId = "other-user-999" };
            _mockOrderRepo.Setup(r => r.GetByIdAsync(10)).ReturnsAsync(otherUserOrder);

            // Act
            var result = await _controller.Details(10);

            // Assert
            result.Should().BeOfType<NotFoundResult>();
        }
        #endregion

        #region ===================== CHECKOUT POST TESTS =====================
        [Fact]
        public async Task CheckoutPost_EmptyCart_RedirectsToCatalog()
        {
            // Act (Session has no cart)
            var result = await _controller.Checkout(new CheckoutVM { SelectedAddressId = 1 });

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            redirect.ControllerName.Should().Be("Catalog");
        }

        [Fact]
        public async Task CheckoutPost_AddressBelongsToAnotherUser_ReturnsViewWithModelError()
        {
            // Arrange
            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Laptop", Price = 10000m, Quantity = 1 }
            });

            // User only owns Address Id = 5, but submits SelectedAddressId = 99
            _mockAddressRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Address, bool>>>(), true))
                .ReturnsAsync([new Address { Id = 5, UserId = TestUserId }]);

            var model = new CheckoutVM { SelectedAddressId = 99 };

            // Act
            var result = await _controller.Checkout(model);

            // Assert
            var viewResult = result.Should().BeOfType<ViewResult>().Subject;
            _controller.ModelState.IsValid.Should().BeFalse();
            _controller.ModelState.Should().ContainKey(nameof(CheckoutVM.SelectedAddressId));
            _mockUnitOfWork.Verify(u => u.BeginTransactionAsync(), Times.Never);
        }

        [Fact]
        public async Task CheckoutPost_ValidOrder_RecalculatesPriceFromDbDeductsStockAndCommits()
        {
            // Arrange: Session has stale/tampered price (100m), while real DB price is 5000m
            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Monitor", Price = 100m, Quantity = 2 }
            });

            _mockAddressRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Address, bool>>>(), true))
                .ReturnsAsync([new Address { Id = 1, UserId = TestUserId }]);

            var dbProduct = new Product { Id = 1, Name = "Monitor", Price = 5000m, StockQuantity = 10, IsActive = true };
            _mockProductRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Product, bool>>>(), false))
                .ReturnsAsync([dbProduct]);

            Order? capturedOrder = null;
            _mockOrderRepo.Setup(r => r.Add(It.IsAny<Order>()))
                .Callback<Order>(o => capturedOrder = o);

            // Act
            var result = await _controller.Checkout(new CheckoutVM { SelectedAddressId = 1 });

            // Assert
            result.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("https://checkout.stripe.com/test");

            // 1. Verify fresh DB price was used (2 * 5000 = 10000, NOT 200)
            capturedOrder.Should().NotBeNull();
            capturedOrder!.TotalAmount.Should().Be(10000m);
            capturedOrder.UserId.Should().Be(TestUserId);

            // 2. Verify stock was deducted
            dbProduct.StockQuantity.Should().Be(8);

            // 3. Verify transaction committed & session cleared
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Exactly(2));
            _mockTransaction.Verify(t => t.CommitAsync(default), Times.Once);
            _session.GetJson<List<CartItemVM>>(CartSessionKey).Should().BeNull();
        }

        [Fact]
        public async Task CheckoutPost_InsufficientStock_RollsBackTransactionAndReturnsView()
        {
            // Arrange: User wants 5, but DB only has 2
            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Headphones", Price = 1000m, Quantity = 5 }
            });

            _mockAddressRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Address, bool>>>(), true))
                .ReturnsAsync([new Address { Id = 1, UserId = TestUserId }]);

            var dbProduct = new Product { Id = 1, Name = "Headphones", Price = 1000m, StockQuantity = 2, IsActive = true };
            _mockProductRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Product, bool>>>(), false))
                .ReturnsAsync([dbProduct]);

            // Act
            var result = await _controller.Checkout(new CheckoutVM { SelectedAddressId = 1 });

            // Assert
            result.Should().BeOfType<ViewResult>();
            _controller.ModelState.IsValid.Should().BeFalse();
            _mockTransaction.Verify(t => t.RollbackAsync(default), Times.Once);
            _mockTransaction.Verify(t => t.CommitAsync(default), Times.Never);
        }

        [Fact]
        public async Task CheckoutPost_ConcurrencyConflict_RollsBackAndShowsFriendlyError()
        {
            // Arrange
            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Last Laptop", Price = 30000m, Quantity = 1 }
            });

            _mockAddressRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Address, bool>>>(), true))
                .ReturnsAsync([new Address { Id = 1, UserId = TestUserId }]);

            var dbProduct = new Product { Id = 1, Name = "Last Laptop", Price = 30000m, StockQuantity = 1, IsActive = true };
            _mockProductRepo.Setup(r => r.FindAllAsync(It.IsAny<Expression<Func<Product, bool>>>(), false))
                .ReturnsAsync([dbProduct]);

            // Simulate another buyer winning the race condition at SaveChangesAsync
            _mockUnitOfWork.Setup(u => u.SaveTransactAsync())
                .ThrowsAsync(new DbUpdateConcurrencyException("RowVersion mismatch"));

            // Act
            var result = await _controller.Checkout(new CheckoutVM { SelectedAddressId = 1 });

            // Assert
            result.Should().BeOfType<ViewResult>();
            _controller.ModelState.Values.SelectMany(v => v.Errors)
                .Should().Contain(e => e.ErrorMessage.Contains("Stock levels changed"));
            _mockTransaction.Verify(t => t.RollbackAsync(default), Times.Once);
        }
        #endregion

        #region ===================== CANCEL ORDER TESTS =====================
        [Fact]
        public async Task Cancel_PendingOrderOwnedByUser_RestoresStockAndCommits()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Mouse", StockQuantity = 4 };
            var order = new Order { Id = 50, UserId = TestUserId, Status = OrderStatus.Pending };
            var orderItems = new List<Order_Item>
            {
                new() { OrderId = 50, ProductId = 1, Quantity = 3, Product = product }
            };

            _mockOrderRepo.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(order);
            _mockOrderItemRepo.Setup(r => r.FindAllAsync(
                    It.IsAny<Expression<Func<Order_Item, bool>>>(),
                    false,
                    It.IsAny<Expression<Func<Order_Item, object>>[]>()))
                .ReturnsAsync(orderItems);

            // Act
            var result = await _controller.Cancel(50);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            order.Status.Should().Be(OrderStatus.Cancelled);
            product.StockQuantity.Should().Be(7); // 4 + 3 restored
            _mockTransaction.Verify(t => t.CommitAsync(default), Times.Once);
        }

        [Fact]
        public async Task Cancel_OrderBelongsToAnotherUser_DoesNotCancelAndSetsError()
        {
            // Arrange
            var otherUserOrder = new Order { Id = 50, UserId = "other-user", Status = OrderStatus.Pending };
            _mockOrderRepo.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(otherUserOrder);

            // Act
            var result = await _controller.Cancel(50);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            otherUserOrder.Status.Should().Be(OrderStatus.Pending); // Unchanged
            _controller.TempData["ErrorMessage"].Should().NotBeNull();
            _mockUnitOfWork.Verify(u => u.BeginTransactionAsync(), Times.Never);
        }

        [Theory]
        [InlineData(OrderStatus.Shipped)]
        [InlineData(OrderStatus.Delivered)]
        [InlineData(OrderStatus.Cancelled)]
        public async Task Cancel_OrderIsNotPending_DoesNotCancelAndSetsError(OrderStatus nonPendingStatus)
        {
            // Arrange
            var order = new Order { Id = 50, UserId = TestUserId, Status = nonPendingStatus };
            _mockOrderRepo.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(order);

            // Act
            var result = await _controller.Cancel(50);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            order.Status.Should().Be(nonPendingStatus); // Unchanged
            _controller.TempData["ErrorMessage"].Should().Be("Order cannot be cancelled. It might have already been processed or shipped.");
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Never);
        }

        [Fact]
        public async Task Cancel_ConcurrencyExceptionOccurs_RollsBackAndSetsErrorMessage()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Mouse", StockQuantity = 4 };
            var order = new Order { Id = 50, UserId = TestUserId, Status = OrderStatus.Pending };
            var orderItems = new List<Order_Item>
            {
                new() { OrderId = 50, ProductId = 1, Quantity = 3, Product = product }
            };

            _mockOrderRepo.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(order);
            _mockOrderItemRepo.Setup(r => r.FindAllAsync(
                    It.IsAny<Expression<Func<Order_Item, bool>>>(),
                    false,
                    It.IsAny<Expression<Func<Order_Item, object>>[]>()))
                .ReturnsAsync(orderItems);

            _mockUnitOfWork.Setup(u => u.SaveTransactAsync())
                .ThrowsAsync(new DbUpdateConcurrencyException("Concurrency conflict"));

            // Act
            var result = await _controller.Cancel(50);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _mockTransaction.Verify(t => t.RollbackAsync(default), Times.Once);
            _mockTransaction.Verify(t => t.CommitAsync(default), Times.Never);
            _controller.TempData["ErrorMessage"].Should().Be("Order status changed while cancelling. Please refresh and try again.");
        }
        #endregion
    }
}
