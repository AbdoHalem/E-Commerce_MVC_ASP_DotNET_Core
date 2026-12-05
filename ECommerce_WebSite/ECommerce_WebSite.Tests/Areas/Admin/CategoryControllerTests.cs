using ECommerce_WebSite.Areas.Admin.Controllers;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using MockQueryable;
using Moq;
using System.Linq.Expressions;

namespace ECommerce_WebSite.Tests.Areas.Admin
{
    public class CategoryControllerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IEntityRepo<Category>> _mockCategoryRepo;
        private readonly Mock<IEntityRepo<Product>> _mockProductRepo;
        private readonly CategoryController _controller;

        public CategoryControllerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockCategoryRepo = new Mock<IEntityRepo<Category>>();
            _mockProductRepo = new Mock<IEntityRepo<Product>>();

            _mockUnitOfWork.Setup(u => u.categoryRepo).Returns(_mockCategoryRepo.Object);
            _mockUnitOfWork.Setup(u => u.productRepo).Returns(_mockProductRepo.Object);

            _controller = new CategoryController(_mockUnitOfWork.Object);
            ControllerTestHelper.SetupControllerContext(_controller, "admin-1");
        }

        [Fact]
        public async Task Delete_CategoryContainsProducts_PreventsDeletionAndSetsError()
        {
            // Arrange
            var productsInCategory = new List<Product> { new() { Id = 1, Name = "Sample Product", CategoryId = 3 } }.BuildMock();
            _mockProductRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Product, bool>>>()))
                .Returns(productsInCategory);

            // Act
            var result = await _controller.Delete(3);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _controller.TempData["ErrorMessage"].Should().Be("Cannot delete this category because it contains products. Delete the products first.");
            _mockCategoryRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Delete_EmptyCategory_DeletesCategoryAndSetsSuccess()
        {
            // Arrange
            var emptyProducts = new List<Product>().BuildMock();
            _mockProductRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Product, bool>>>()))
                .Returns(emptyProducts);

            // Act
            var result = await _controller.Delete(3);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _mockCategoryRepo.Verify(r => r.DeleteAsync(3), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
            _controller.TempData["SuccessMessage"].Should().Be("Category deleted successfully!");
        }
    }
}