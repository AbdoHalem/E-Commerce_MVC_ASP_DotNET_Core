using Entities.Models;
using Entities.Repos;
using Microsoft.EntityFrameworkCore.Storage;

namespace Entities.UnitOfWork
{
    // IDisposable ensures the DbContext is properly closed and memory is freed
    public interface IUnitOfWork : IDisposable
    {
        #region Properties for the Repos
        public IEntityRepo<App_User> userRepo { get; }
        public IEntityRepo<Address> addressRepo { get;  }
        public IEntityRepo<PaymentAttempt> paymentRepo { get; }
        public IEntityRepo<Order> orderRepo { get; }
        public IEntityRepo<Order_Item> orderItemRepo { get; }
        public IEntityRepo<Product> productRepo { get; }
        public IEntityRepo<Category> categoryRepo { get; }
        #endregion

        #region Methods
        Task<int> SaveTransactAsync();
        Task<IDbContextTransaction> BeginTransactionAsync();
        #endregion
    }
}
