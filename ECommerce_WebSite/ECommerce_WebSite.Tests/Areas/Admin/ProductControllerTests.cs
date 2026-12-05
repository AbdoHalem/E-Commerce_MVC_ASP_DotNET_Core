using ECommerce_WebSite.Areas.Admin.Controllers;
using ECommerce_WebSite.Areas.Admin.ViewModels;
using ECommerce_WebSite.Services;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MockQueryable;
using Moq;
using System.Linq.Expressions;

namespace ECommerce_WebSite.Tests.Areas.Admin
{
    public class ProductControllerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IEntityRepo<Product>> _mockProductRepo;
        private readonly Mock<IEntityRepo<Category>> _mockCategoryRepo;
        private readonly Mock<IEntityRepo<Order_Item>> _mockOrderItemRepo;
        private readonly Mock<IImageStorageService> _mockImageStorage;
        private readonly ProductController _controller;

        public ProductControllerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockProductRepo = new Mock<IEntityRepo<Product>>();
            _mockCategoryRepo = new Mock<IEntityRepo<Category>>();
            _mockOrderItemRepo = new Mock<IEntityRepo<Order_Item>>();
            _mockImageStorage = new Mock<IImageStorageService>();

            _mockUnitOfWork.Setup(u => u.productRepo).Returns(_mockProductRepo.Object);
            _mockUnitOfWork.Setup(u => u.categoryRepo).Returns(_mockCategoryRepo.Object);
            _mockUnitOfWork.Setup(u => u.orderItemRepo).Returns(_mockOrderItemRepo.Object);

            _controller = new ProductController(_mockUnitOfWork.Object, _mockImageStorage.Object);
            ControllerTestHelper.SetupControllerContext(_controller, "admin-1");
        }

        private static IFormFile CreateValidJpegFile(string fileName = "product.jpg")
        {
            byte[] jpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
            var stream = new MemoryStream(jpegBytes);
            return new FormFile(stream, 0, jpegBytes.Length, "ImageFile", fileName)
            {
                Headers = new HeaderDictionary(),
                ContentType = "image/jpeg"
            };
        }

        [Fact]
        public async Task CreatePost_WithValidImage_UploadsToCloudinaryAndSavesProduct()
        {
            // Arrange
            var model = new ProductVM
            {
                Name = "MacBook Pro 16",
                SKU = "MBP-16",
                Price = 85000m,
                StockQuantity = 5,
                CategoryId = 1,
                IsActive = true,
                ImageFile = CreateValidJpegFile()
            };

            _mockImageStorage.Setup(s => s.UploadProductImageAsync(model.ImageFile, "MacBook Pro 16"))
                .ReturnsAsync("https://res.cloudinary.com/demo/products/macbook-pro-16-abc123.jpg");

            // Act
            var result = await _controller.Create(model);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _mockProductRepo.Verify(r => r.Add(It.Is<Product>(p =>
                p.Name == "MacBook Pro 16" &&
                p.ImageUrl == "https://res.cloudinary.com/demo/products/macbook-pro-16-abc123.jpg")), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
        }

        [Fact]
        public async Task EditPost_WithNewImage_UploadsNewDeletesOldAndUpdatesImageUrl()
        {
            // Arrange
            var existingProduct = new Product
            {
                Id = 9,
                Name = "Old Name",
                ImageUrl = "https://res.cloudinary.com/demo/products/old-img.jpg"
            };
            _mockProductRepo.Setup(r => r.GetByIdAsync(9)).ReturnsAsync(existingProduct);

            var newFile = CreateValidJpegFile("new.jpg");
            var model = new ProductVM
            {
                Id = 9,
                Name = "Updated Laptop",
                SKU = "LAP-09",
                Price = 40000m,
                StockQuantity = 3,
                CategoryId = 2,
                IsActive = true,
                ImageFile = newFile
            };

            _mockImageStorage.Setup(s => s.UploadProductImageAsync(newFile, "Updated Laptop"))
                .ReturnsAsync("https://res.cloudinary.com/demo/products/updated-laptop-xyz999.jpg");

            // Act
            var result = await _controller.Edit(model);

            // Assert
            result.Should().BeOfType<RedirectToActionResult>();
            existingProduct.ImageUrl.Should().Be("https://res.cloudinary.com/demo/products/updated-laptop-xyz999.jpg");
            _mockImageStorage.Verify(s => s.DeleteImageAsync("https://res.cloudinary.com/demo/products/old-img.jpg"), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
        }

        [Fact]
        public async Task Delete_ProductHasExistingOrders_PreventsDeletionAndKeepsCloudinaryImage()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Phone", ImageUrl = "https://res.cloudinary.com/demo/phone.jpg" };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            var existingOrders = new List<Order_Item> { new() { Id = 10, ProductId = 1 } }.BuildMock();
            _mockOrderItemRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Order_Item, bool>>>()))
                .Returns(existingOrders);

            // Act
            var result = await _controller.Delete(1);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _controller.TempData["ErrorMessage"].Should().NotBeNull();
            _mockImageStorage.Verify(s => s.DeleteImageAsync(It.IsAny<string>()), Times.Never);
            _mockProductRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Delete_ProductHasNoOrders_DeletesImageFromCloudinaryAndRemovesProduct()
        {
            // Arrange
            var product = new Product { Id = 1, Name = "Phone", ImageUrl = "https://res.cloudinary.com/demo/phone.jpg" };
            _mockProductRepo.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(product);

            var noOrders = new List<Order_Item>().BuildMock();
            _mockOrderItemRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Order_Item, bool>>>()))
                .Returns(noOrders);

            // Act
            var result = await _controller.Delete(1);

            // Assert
            result.Should().BeOfType<RedirectToActionResult>();
            _mockImageStorage.Verify(s => s.DeleteImageAsync("https://res.cloudinary.com/demo/phone.jpg"), Times.Once);
            _mockProductRepo.Verify(r => r.DeleteAsync(1), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
        }
    }
}