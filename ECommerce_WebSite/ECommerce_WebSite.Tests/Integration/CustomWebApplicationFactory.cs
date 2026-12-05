using Entities.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ECommerce_WebSite.Tests.Integration
{
    public class CustomWebApplicationFactory : WebApplicationFactory<Program>, IDisposable
    {
        private readonly SqliteConnection _connection;

        public CustomWebApplicationFactory()
        {
            // Keep an open in-memory SQLite connection for the lifetime of the test server
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");

            builder.ConfigureServices(services =>
            {
                // 1. Remove ALL EF Core SQL Server configurations (including IDbContextOptionsConfiguration)
                services.RemoveAll<DbContextOptions<ECommContext>>();
                services.RemoveAll<DbContextOptions>();
                services.RemoveAll<ECommContext>();

                var dbConfigDescriptors = services
                    .Where(d => d.ServiceType.IsGenericType &&
                                d.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>))
                    .ToList();

                foreach (var descriptor in dbConfigDescriptors)
                {
                    services.Remove(descriptor);
                }

                // 2. Register SQLite in-memory database instead
                services.AddDbContext<ECommContext>(options =>
                {
                    options.UseSqlite(_connection);
                });

                // 3. Ensure database schema & Identity/Product seeding are initialized
                var sp = services.BuildServiceProvider();
                using var scope = sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ECommContext>();

                // Emulate SQL Server RowVersion in SQLite via raw SQL or model configuration
                db.Database.EnsureCreated();
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                _connection.Close();
                _connection.Dispose();
            }
        }
    }
}
