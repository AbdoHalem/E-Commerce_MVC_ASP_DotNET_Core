using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;

namespace ECommerce_WebSite.Tests.Integration
{
    public class SecurityAndEndpointsTests : IClassFixture<CustomWebApplicationFactory>
    {
        private readonly CustomWebApplicationFactory _factory;

        public SecurityAndEndpointsTests(CustomWebApplicationFactory factory)
        {
            _factory = factory;
        }

        [Theory]
        [InlineData("/")]
        [InlineData("/Catalog/Index")]
        [InlineData("/Account/Login")]
        [InlineData("/Account/Register")]
        public async Task PublicPages_ReturnSuccessAndContainHardenedSecurityHeaders(string url)
        {
            // Arrange
            var client = _factory.CreateClient();

            // Act
            var response = await client.GetAsync(url);

            // Assert: Page loads successfully
            response.StatusCode.Should().Be(HttpStatusCode.OK);

            // Assert: All security headers from Program.cs middleware are present
            response.Headers.Should().ContainKey("X-Content-Type-Options")
                .WhoseValue.Should().Contain("nosniff");

            response.Headers.Should().ContainKey("X-Frame-Options")
                .WhoseValue.Should().Contain("DENY");

            response.Headers.Should().ContainKey("Referrer-Policy")
                .WhoseValue.Should().Contain("strict-origin-when-cross-origin");

            response.Headers.Should().ContainKey("Permissions-Policy")
                .WhoseValue.Should().Contain("camera=(), microphone=(), geolocation=()");

            response.Headers.Should().ContainKey("Content-Security-Policy");

            var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
            csp.Should().Contain("default-src 'self'");
            csp.Should().Contain("https://res.cloudinary.com");
            csp.Should().Contain("frame-ancestors 'none'");

            // Assert: Kestrel Server header is hidden
            response.Headers.Contains("Server").Should().BeFalse();
        }

        [Theory]
        [InlineData("/Order/Index")]
        [InlineData("/Order/Checkout")]
        [InlineData("/Address/Index")]
        [InlineData("/Admin/Product/Index")]
        [InlineData("/Admin/Category/Index")]
        [InlineData("/Admin/Order/Index")]
        public async Task ProtectedRoutes_WhenUnauthenticated_RedirectToLogin(string protectedUrl)
        {
            // Arrange: Disable auto-redirect so we can inspect the 302 response directly
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            // Act
            var response = await client.GetAsync(protectedUrl);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.Redirect);
            response.Headers.Location.Should().NotBeNull();
            response.Headers.Location!.ToString().Should().Contain("/Account/Login");
        }

        [Fact]
        public async Task PostRequest_WithoutAntiForgeryToken_ReturnsBadRequest()
        {
            // Arrange: Global AutoValidateAntiforgeryTokenAttribute is enabled in Program.cs
            var client = _factory.CreateClient();
            var formContent = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["productId"] = "1",
                ["quantity"] = "1"
            });

            // Act: Send POST without __RequestVerificationToken
            var response = await client.PostAsync("/Cart/Add", formContent);

            // Assert: Rejected with 400 Bad Request (CSRF Protection verified!)
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }
}
