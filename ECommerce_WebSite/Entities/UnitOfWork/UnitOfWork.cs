using Entities.Data;
using Entities.Models;
using Entities.Repos;
using Microsoft.EntityFrameworkCore.Storage;

namespace Entities.UnitOfWork
{
    public class UnitOfWork : IUnitOfWork
    {
        #region Private fields for repositories
        private readonly ECommContext _context;
        private IEntityRepo<App_User>? _userRepo;
        private IEntityRepo<Address>? _addressRepo;
        private IEntityRepo<Order>? _orderRepo;
        private IEntityRepo<Order_Item>? _orderItemRepo;
        private IEntityRepo<Product>? _productRepo;
        private IEntityRepo<Category>? _categoryRepo;
        #endregion

        public UnitOfWork(ECommContext context)
        {
            _context = context;
        }

        #region Lazy initialization for Repositories (Only create them if requested)
        public IEntityRepo<App_User> userRepo => _userRepo ??= new EntityRepo<App_User>(_context);
        public IEntityRepo<Address> addressRepo => _addressRepo ??= new EntityRepo<Address>(_context);
        public IEntityRepo<PaymentAttempt> paymentRepo => new EntityRepo<PaymentAttempt>(_context);
        public IEntityRepo<Order> orderRepo => _orderRepo ??= new EntityRepo<Order>(_context);
        public IEntityRepo<Order_Item> orderItemRepo => _orderItemRepo ??= new EntityRepo<Order_Item>(_context);
        public IEntityRepo<Product> productRepo => _productRepo ??= new EntityRepo<Product>(_context);
        public IEntityRepo<Category> categoryRepo => _categoryRepo ??= new EntityRepo<Category>(_context);
        #endregion

        public async Task<int> SaveTransactAsync()
        {
            return await _context.SaveChangesAsync();
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync()
        {
            return await _context.Database.BeginTransactionAsync();
        }

        /**
         * Clean up the context when done
         */
        public void Dispose()
        {
            _context.Dispose();
        }
    }
}
