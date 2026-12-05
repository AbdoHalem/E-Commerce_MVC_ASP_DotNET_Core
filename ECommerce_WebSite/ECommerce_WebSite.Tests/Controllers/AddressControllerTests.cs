using ECommerce_WebSite.Controllers;
using ECommerce_WebSite.Models.ViewModels;
using ECommerce_WebSite.Tests.Helpers;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using MockQueryable;
using Moq;
using System.Linq.Expressions;

namespace ECommerce_WebSite.Tests.Controllers
{
    public class AddressControllerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IEntityRepo<Address>> _mockAddressRepo;
        private readonly Mock<IEntityRepo<Order>> _mockOrderRepo;
        private readonly Mock<IUrlHelper> _mockUrlHelper;
        private readonly AddressController _controller;
        private const string TestUserId = "user-123";

        public AddressControllerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockAddressRepo = new Mock<IEntityRepo<Address>>();
            _mockOrderRepo = new Mock<IEntityRepo<Order>>();
            _mockUrlHelper = new Mock<IUrlHelper>();

            _mockUnitOfWork.Setup(u => u.addressRepo).Returns(_mockAddressRepo.Object);
            _mockUnitOfWork.Setup(u => u.orderRepo).Returns(_mockOrderRepo.Object);

            _controller = new AddressController(_mockUnitOfWork.Object);
            ControllerTestHelper.SetupControllerContext(_controller, TestUserId);
            _controller.Url = _mockUrlHelper.Object;
        }

        [Fact]
        public async Task CreatePost_ValidModelWithLocalReturnUrl_SavesAndRedirectsToReturnUrl()
        {
            // Arrange
            var model = new AddressVM
            {
                Country = "Egypt",
                City = "Alexandria",
                Street = "10 Corniche Rd",
                Zip = "21500",
                IsDefault = true
            };
            _mockUrlHelper.Setup(u => u.IsLocalUrl("/Order/Checkout")).Returns(true);

            // Act
            var result = await _controller.Create(model, "/Order/Checkout");

            // Assert
            var redirect = result.Should().BeOfType<RedirectResult>().Subject;
            redirect.Url.Should().Be("/Order/Checkout");
            _mockAddressRepo.Verify(r => r.Add(It.Is<Address>(a => a.UserId == TestUserId && a.City == "Alexandria")), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
        }

        [Fact]
        public async Task CreatePost_ValidModelWithExternalReturnUrl_IgnoresOpenRedirectAndGoesToIndex()
        {
            // Arrange
            var model = new AddressVM { Country = "Egypt", City = "Cairo", Street = "Tahrir", Zip = "11511" };
            _mockUrlHelper.Setup(u => u.IsLocalUrl("https://evil-site.com")).Returns(false);

            // Act
            var result = await _controller.Create(model, "https://evil-site.com");

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
        }

        [Fact]
        public async Task Delete_AddressLinkedToExistingOrder_PreventsDeletionAndSetsError()
        {
            // Arrange
            var address = new Address { Id = 5, UserId = TestUserId };
            _mockAddressRepo.Setup(r => r.GetByIdAsync(5)).ReturnsAsync(address);

            var linkedOrders = new List<Order> { new() { Id = 1, ShippingAddressId = 5 } }.BuildMock();
            _mockOrderRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Order, bool>>>()))
                .Returns(linkedOrders);

            // Act
            var result = await _controller.Delete(5);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _controller.TempData["ErrorMessage"].Should().NotBeNull();
            _mockAddressRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Delete_AddressBelongsToAnotherUser_DoesNotDelete()
        {
            // Arrange
            var otherUserAddress = new Address { Id = 5, UserId = "other-user-999" };
            _mockAddressRepo.Setup(r => r.GetByIdAsync(5)).ReturnsAsync(otherUserAddress);

            // Act
            var result = await _controller.Delete(5);

            // Assert
            result.Should().BeOfType<RedirectToActionResult>();
            _mockAddressRepo.Verify(r => r.DeleteAsync(It.IsAny<int>()), Times.Never);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Never);
        }

        [Fact]
        public async Task Delete_UnusedAddressOwnedByUser_DeletesAndSetsSuccessMessage()
        {
            // Arrange
            var address = new Address { Id = 5, UserId = TestUserId };
            _mockAddressRepo.Setup(r => r.GetByIdAsync(5)).ReturnsAsync(address);

            var emptyOrders = new List<Order>().BuildMock();
            _mockOrderRepo.Setup(r => r.Query(It.IsAny<Expression<Func<Order, bool>>>()))
                .Returns(emptyOrders);

            // Act
            var result = await _controller.Delete(5);

            // Assert
            var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
            redirect.ActionName.Should().Be("Index");
            _mockAddressRepo.Verify(r => r.DeleteAsync(5), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveTransactAsync(), Times.Once);
            _controller.TempData["SuccessMessage"].Should().Be("Address deleted successfully.");
        }
    }
}
