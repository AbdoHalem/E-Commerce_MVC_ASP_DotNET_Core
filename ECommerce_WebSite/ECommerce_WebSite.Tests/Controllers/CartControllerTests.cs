using ECommerce_WebSite.Controllers;
using ECommerce_WebSite.Extensions;
using ECommerce_WebSite.Models.ViewModels;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace ECommerce_WebSite.Tests.Controllers
{
    public class CartControllerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IEntityRepo<Product>> _mockProductRepo;
        private readonly CartController _controller;
        private readonly TestSession _session;
        private const string CartSessionKey = "MyCartSession";

        public CartControllerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockProductRepo = new Mock<IEntityRepo<Product>>();

            // Wire up unitOfWork.productRepo to return our mocked product repository
            _mockUnitOfWork.Setup(u => u.productRepo).Returns(_mockProductRepo.Object);

            _controller = new CartController(_mockUnitOfWork.Object);
            _session = ControllerTestHelper.SetupControllerContext(_controller);
        }

        #region // ===================== INDEX TESTS =====================
        [Fact]
        public void Index_WhenSessionIsEmpty_ReturnsViewWithEmptyCart()
        {
            // Act
            var result = _controller.Index();

            // Assert
            var viewResult = result.Should().BeOfType<ViewResult>().Subject;
            var model = viewResult.Model.Should().BeOfType<CartVM>().Subject;
            model.Items.Should().BeEmpty();
        }

        [Fact]
        public void Index_WhenSessionHasItems_ReturnsViewWithCartItems()
        {
            // Arrange
            var existingCart = new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Laptop", Price = 20000m, Quantity = 2 }
            };
            _session.SetJson(CartSessionKey, existingCart);

            // Act
            var result = _controller.Index();

            // Assert
            var viewResult = result.Should().BeOfType<ViewResult>().Subject;
            var model = viewResult.Model.Should().BeOfType<CartVM>().Subject;
            model.Items.Should().HaveCount(1);
            model.Items[0].ProductName.Should().Be("Laptop");
        }
        #endregion

        #region ===================== ADD TESTS =====================
        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public async Task Add_InvalidQuantity_SetsTempDataErrorAndRedirectsToCatalog(int invalidQty)
        {
            // Act
            var result = await _controller.Add(productId: 1, quantity: invalidQty);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            redirect.ControllerName.Should().Be("Catalog");
            _controller.TempData["Error"].Should().Be("Quantity must be more than 0");

            // Ensure DB was never queried for invalid input
            _mockProductRepo.Verify(r => r.GetByIdAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Add_ProductDoesNotExist_ReturnsNotFound()
        {
            // Arrange
            _mockProductRepo.Setup(r => r.GetByIdAsync(99)).ReturnsAsync((Product?)null);

            // Act
            var result = await _controller.Add(productId: 99, quantity: 1);

            // Assert
            result.Should().BeOfType<NotFoundResult>();
        }

        [Fact]
        public async Task Add_ProductIsInactive_ReturnsNotFound()
        {
            // Arrange
            var inactiveProduct = new Product { Id = 5, Name = "Old Phone", IsActive = false, StockQuantity = 10 };
            _mockProductRepo.Setup(r => r.GetByIdAsync(5)).ReturnsAsync(inactiveProduct);

            // Act
            var result = await _controller.Add(productId: 5, quantity: 1);

            // Assert
            result.Should().BeOfType<NotFoundResult>();
        }

        [Fact]
        public async Task Add_NewProductWithSufficientStock_AddsToSessionAndRedirectsToIndex()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "MacBook Pro", Price = 50000m, StockQuantity = 5, IsActive = true };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            // Act
            var result = await _controller.Add(productId: 1, quantity: 2);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");

            var savedCart = _session.GetJson<List<CartItemVM>>(CartSessionKey);
            savedCart.Should().NotBeNull().And.HaveCount(1);
            savedCart![0].ProductId.Should().Be(1);
            savedCart[0].Quantity.Should().Be(2);
            savedCart[0].Price.Should().Be(50000m);
        }

        [Fact]
        public async Task Add_ExistingProductInCart_IncrementsQuantityWhenWithinStock()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Mouse", Price = 1500m, StockQuantity = 5, IsActive = true };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Mouse", Price = 1500m, Quantity = 2 }
            });

            // Act
            var result = await _controller.Add(productId: 1, quantity: 2);

            // Assert
            result.Should().BeOfType<RedirectToActionResult>();
            var savedCart = _session.GetJson<List<CartItemVM>>(CartSessionKey);
            savedCart![0].Quantity.Should().Be(4);
        }

        [Fact]
        public async Task Add_QuantityExceedsAvailableStock_SetsErrorAndRedirectsToDetails()
        {
            // Arrange
            var product = new Product { Id = 7, Name = "Watch", Price = 8000m, StockQuantity = 3, IsActive = true };
            _mockProductRepo.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(product);

            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 7, ProductName = "Watch", Price = 8000m, Quantity = 2 }
            });

            // Act: 2 in cart + 2 new = 4 > 3 in stock
            var result = await _controller.Add(productId: 7, quantity: 2);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Details");
            redirect.ControllerName.Should().Be("Catalog");
            redirect.RouteValues!["id"].Should().Be(7);
            _controller.TempData["Error"].Should().Be($"Sorry, only {product.StockQuantity} items available in stock.");
        }
        #endregion

        #region ===================== UPDATE TESTS =====================
        [Fact]
        public async Task Update_QuantityLessThanOne_ReturnsBadRequest()
        {
            // Act
            var result = await _controller.Update(productId: 1, quantity: 0);

            // Assert
            result.Should().BeOfType<BadRequestObjectResult>();
        }

        [Fact]
        public async Task Update_ValidQuantityWithinStock_UpdatesSessionAndRedirects()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Keyboard", Price = 2000m, StockQuantity = 10, IsActive = true };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Keyboard", Price = 2000m, Quantity = 1 }
            });

            // Act
            var result = await _controller.Update(productId: 1, quantity: 4);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");

            var updatedCart = _session.GetJson<List<CartItemVM>>(CartSessionKey);
            updatedCart![0].Quantity.Should().Be(4);
        }

        [Fact]
        public async Task Update_QuantityExceedsStock_DoesNotUpdateSession()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Keyboard", Price = 2000m, StockQuantity = 3, IsActive = true };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Keyboard", Price = 2000m, Quantity = 1 }
            });

            // Act
            var result = await _controller.Update(productId: 1, quantity: 5);

            // Assert: Quantity remains 1 and send error message in TempData
            var cart = _session.GetJson<List<CartItemVM>>(CartSessionKey);
            cart![0].Quantity.Should().Be(1);

            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _controller.TempData["Error"].Should().Be($"Sorry, only {product.StockQuantity} items available in stock.");
        }
        #endregion

        #region ===================== REMOVE TESTS =====================
        [Fact]
        public void Remove_ExistingProductInCart_RemovesItemFromSession()
        {
            // Arrange
            _session.SetJson(CartSessionKey, new List<CartItemVM>
            {
                new() { ProductId = 1, ProductName = "Item 1", Price = 100m, Quantity = 1 },
                new() { ProductId = 2, ProductName = "Item 2", Price = 200m, Quantity = 1 }
            });

            // Act
            var result = _controller.Remove(productId: 1);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");

            var cart = _session.GetJson<List<CartItemVM>>(CartSessionKey);
            cart.Should().HaveCount(1);
            cart![0].ProductId.Should().Be(2);
        }
        #endregion
    }
}
