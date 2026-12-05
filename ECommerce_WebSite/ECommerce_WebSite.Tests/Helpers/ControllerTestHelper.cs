using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Moq;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;

namespace ECommerce_WebSite.Tests.Helpers
{
    public static class ControllerTestHelper
    {
        // Attaches a working in-memory ISession and ITempDataDictionary to any MVC Controller
        public static TestSession SetupControllerContext(Controller controller, string? userId = null)
        {
            var httpContext = new DefaultHttpContext();
            var session = new TestSession();
            httpContext.Session = session;

            // Attach authenticated user claims if userId is provided
            if (!string.IsNullOrEmpty(userId))
            {
                var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
                var identity = new ClaimsIdentity(claims, "TestAuthType");
                httpContext.User = new ClaimsPrincipal(identity);
            }

            var tempDataProvider = new Mock<ITempDataProvider>();
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = httpContext
            };
            controller.TempData = new TempDataDictionary(httpContext, tempDataProvider.Object);

            return session;

        }
    }

    /// <summary>
    /// Lightweight in-memory implementation of ISession for unit testing
    /// </summary>
    public class TestSession : ISession
    {
        private readonly Dictionary<string, byte[]> _storage = new();

        public string Id => "test-session-id";
        public bool IsAvailable => true;
        public IEnumerable<string> Keys => _storage.Keys;

        public void Clear() => _storage.Clear();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Remove(string key) => _storage.Remove(key);
        public void Set(string key, byte[] value) => _storage[key] = value;

        public bool TryGetValue(string key, [NotNullWhen(true)] out byte[]? value)
            => _storage.TryGetValue(key, out value);
    }
}
