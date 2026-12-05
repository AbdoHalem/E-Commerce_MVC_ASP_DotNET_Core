using Entities.Data;
using Entities.Models;
using Entities.UnitOfWork;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Tests.Data
{
    // Test-only DbContext subclass to emulate SQL Server's auto-generated RowVersion in SQLite
    public class SqliteTestECommContext : ECommContext
    {
        public SqliteTestECommContext(DbContextOptions<ECommContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // SQLite does not auto-generate [Timestamp] columns like SQL Server.
            // Setting a default value allows HasData seeding and inserts to work seamlessly.
            builder.Entity<Product>()
                .Property(p => p.RowVersion)
                .HasDefaultValueSql("randomblob(8)");
        }
    }

    public class EntityRepoAndUnitOfWorkTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ECommContext _context;
        private readonly UnitOfWork _unitOfWork;

        public EntityRepoAndUnitOfWorkTests()
        {
            // 1. Open an in-memory SQLite connection (lives only as long as this connection is open)
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<ECommContext>()
                .UseSqlite(_connection)
                .Options;

            _context = new SqliteTestECommContext(options);
            // 2. Create schema + run OnModelCreating HasData seeding (5 categories, 6 products)
            _context.Database.EnsureCreated();

            _unitOfWork = new UnitOfWork(_context);
        }

        public void Dispose()
        {
            _unitOfWork.Dispose();
            _connection.Close();
            _connection.Dispose();
        }

        #region ===================== GET ALL TESTS =====================
        [Fact]
        public async Task GetAllAsync_AsNoTrackingTrue_ReturnsEntitiesWithoutTracking()
        {
            // Act
            var categories = await _unitOfWork.categoryRepo.GetAllAsync(asNoTracking: true);

            // Assert
            categories.Should().HaveCount(5);
            _context.ChangeTracker.Entries<Category>().Should().BeEmpty();
        }

        [Fact]
        public async Task GetAllAsync_AsNoTrackingFalse_ReturnsTrackedEntities()
        {
            // Act
            var categories = await _unitOfWork.categoryRepo.GetAllAsync(asNoTracking: false);

            // Assert
            categories.Should().HaveCount(5);
            _context.ChangeTracker.Entries<Category>().Should().HaveCount(5);
        }
        #endregion

        #region ===================== GET BY ID TESTS =====================

        [Fact]
        public async Task GetByIdAsync_ExistingId_ReturnsEntity()
        {
            // Act (Product Id = 1 is seeded in OnModelCreating)
            var product = await _unitOfWork.productRepo.GetByIdAsync(1);

            // Assert
            product.Should().NotBeNull();
            product!.Name.Should().Be("MacBook Pro 16-inch");
        }

        [Fact]
        public async Task GetByIdAsync_NonExistingId_ReturnsNull()
        {
            // Act
            var product = await _unitOfWork.productRepo.GetByIdAsync(9999);

            // Assert
            product.Should().BeNull();
        }
        #endregion

        #region ===================== FIND ALL & QUERY TESTS =====================

        [Fact]
        public async Task FindAllAsync_MatchingConditionWithInclude_ReturnsMatchingEntitiesWithNavigation()
        {
            // Act: Find seeded products in CategoryId = 3 (Smartphones) with Category included
            var phones = await _unitOfWork.productRepo.FindAllAsync(
                p => p.CategoryId == 3,
                asNoTracking: true,
                p => p.Category);

            // Assert
            phones.Should().HaveCount(2);
            phones.All(p => p.Category != null && p.Category.Name == "Smartphones").Should().BeTrue();
        }

        [Fact]
        public async Task FindAllAsync_NoMatchingRecords_ReturnsEmptyList()
        {
            // Act
            var expensiveProducts = await _unitOfWork.productRepo.FindAllAsync(p => p.Price > 999_999m);

            // Assert
            expensiveProducts.Should().BeEmpty();
        }

        [Fact]
        public async Task Query_WithFilterAndOrdering_ExecutesCorrectlyInSql()
        {
            // Act: Get products in CategoryId = 2 ordered by Name ascending in SQL
            // (Note: SQLite does not natively support ORDER BY on decimal columns, so we order by Name)
            var laptops = await _unitOfWork.productRepo
                .Query(p => p.CategoryId == 2)
                .OrderBy(p => p.Name)
                .ToListAsync();

            // Assert
            laptops.Should().HaveCount(2);
            laptops[0].Name.Should().Be("Dell XPS 15");       // 95,000
            laptops[1].Name.Should().Be("MacBook Pro 16-inch"); // 125,000
        }

        [Fact]
        public async Task Query_WithFilterAndInclude_ReturnsFilteredProductsWithCategory()
        {
            // Act: Query seeded products in CategoryId = 2 (Laptops) with Category included
            var laptops = await _unitOfWork.productRepo
                .Query(p => p.CategoryId == 2 && p.IsActive, p => p.Category)
                .ToListAsync();

            // Assert
            laptops.Should().HaveCount(2);
            laptops.All(p => p.Category != null && p.Category.Name == "Laptops")
                .Should().BeTrue();
        }
        #endregion

        #region ===================== ADD & CONSTRAINTS TESTS =====================
        [Fact]
        public async Task AddAndSaveTransactAsync_ValidNewProduct_PersistsToDatabase()
        {
            // Arrange
            var newProduct = new Product
            {
                Name = "Logitech MX Master 3S",
                SKU = "LOG-MX-3S",
                Price = 4500m,
                StockQuantity = 12,
                CategoryId = 1,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            // Act
            _unitOfWork.productRepo.Add(newProduct);
            int affectedRows = await _unitOfWork.SaveTransactAsync();

            // Assert
            affectedRows.Should().Be(1);
            _context.ChangeTracker.Clear();
            //newProduct.Id.Should().BeGreaterThan(6);    // Seeded products have Ids 1..6

            var fetched = await _unitOfWork.productRepo.GetByIdAsync(newProduct.Id);
            fetched.Should().NotBeNull();
            fetched!.SKU.Should().Be("LOG-MX-3S");
        }

        [Fact]
        public async Task AddAndSaveTransactAsync_DuplicateUniqueSku_ThrowsDbUpdateException()
        {
            // Arrange: "MAC-PRO-16-2024" already exists in seeded data (Unique Index on SKU)
            var duplicateProduct = new Product
            {
                Name = "Fake MacBook",
                SKU = "MAC-PRO-16-2024",
                Price = 1000m,
                StockQuantity = 1,
                CategoryId = 2,
                IsActive = true
            };

            _unitOfWork.productRepo.Add(duplicateProduct);

            // Act
            Func<Task> act = async () => await _unitOfWork.SaveTransactAsync();

            // Assert: Database unique constraint must reject duplicate SKU
            await act.Should().ThrowAsync<DbUpdateException>();
        }
        #endregion

        #region ===================== UPDATE TESTS =====================
        [Fact]
        public async Task UpdateAndSaveTransactAsync_ExistingEntity_UpdatesValuesInDatabase()
        {
            // Arrange
            var product = await _unitOfWork.productRepo.GetByIdAsync(1);
            product!.Price = 110000m;
            product.StockQuantity = 7;

            // Act
            _unitOfWork.productRepo.Update(product);
            int rowsAffected = await _unitOfWork.SaveTransactAsync();

            // Assert
            rowsAffected.Should().Be(1);
            _context.ChangeTracker.Clear();

            var updated = await _unitOfWork.productRepo.GetByIdAsync(1);
            updated!.Price.Should().Be(110000m);
            updated.StockQuantity.Should().Be(7);
        }
        #endregion

        #region ===================== DELETE TESTS =====================
        [Fact]
        public async Task DeleteAsync_ExistingId_RemovesFromDatabase()
        {
            // Arrange: Seeded Product Id = 6 ("Denim Jeans Relaxed Fit") has no orders
            var existing = await _unitOfWork.productRepo.GetByIdAsync(6);
            existing.Should().NotBeNull();

            // Act
            await _unitOfWork.productRepo.DeleteAsync(6);
            await _unitOfWork.SaveTransactAsync();

            // Assert
            _context.ChangeTracker.Clear();
            var deleted = await _unitOfWork.productRepo.GetByIdAsync(6);
            deleted.Should().BeNull();
        }

        [Fact]
        public async Task DeleteAsync_NonExistingId_DoesNotThrowAndDeletesNothing()
        {
            // Arrange
            int initialCount = (await _unitOfWork.productRepo.GetAllAsync()).Count;

            // Act: Deleting an ID that does not exist should silently do nothing
            await _unitOfWork.productRepo.DeleteAsync(9999);
            int rowsAffected = await _unitOfWork.SaveTransactAsync();

            // Assert
            rowsAffected.Should().Be(0);
            int finalCount = (await _unitOfWork.productRepo.GetAllAsync()).Count;
            finalCount.Should().Be(initialCount);
        }
        #endregion

        #region ===================== TRANSACTION TESTS =====================
        [Fact]
        public async Task TransactionCommit_WhenCommitted_PersistsAllChanges()
        {
            // Arrange
            await using var transaction = await _unitOfWork.BeginTransactionAsync();

            var product = await _unitOfWork.productRepo.GetByIdAsync(1);
            product!.StockQuantity = 50;
            _unitOfWork.productRepo.Update(product);
            await _unitOfWork.SaveTransactAsync();

            // Act
            await transaction.CommitAsync();

            // Assert
            _context.ChangeTracker.Clear();
            var committedProduct = await _unitOfWork.productRepo.GetByIdAsync(1);
            committedProduct!.StockQuantity.Should().Be(50);
        }

        [Fact]
        public async Task TransactionRollback_WhenRolledBack_RevertsAllChanges()
        {
            // Arrange
            await using var transaction = await _unitOfWork.BeginTransactionAsync();

            var product = await _unitOfWork.productRepo.GetByIdAsync(1);
            product!.StockQuantity = 999;
            _unitOfWork.productRepo.Update(product);
            await _unitOfWork.SaveTransactAsync();

            // Act: Rollback the transaction instead of committing
            await transaction.RollbackAsync();

            // Assert: Clear EF Core change tracker to read fresh state from SQLite DB
            _context.ChangeTracker.Clear();
            var rolledBackProduct = await _unitOfWork.productRepo.GetByIdAsync(1);
            rolledBackProduct!.StockQuantity.Should().Be(10); // Original seeded value
        }
        #endregion
    }
}
