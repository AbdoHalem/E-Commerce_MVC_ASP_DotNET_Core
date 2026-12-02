using System.Linq.Expressions;

namespace Entities.Repos
{
    public interface IEntityRepo<T> where T : class
    {
        // Deferred query execution with AsNoTracking for read-only filtering/paging in SQL
        IQueryable<T> Query(Expression<Func<T, bool>>? filter = null, params Expression<Func<T, object>>[] includes);
        // Asynchronous Data Access Methods
        Task<List<T>> GetAllAsync(bool asNoTracking = true);
        Task<T?> GetByIdAsync(int id);
        Task<List<T>> FindAllAsync(Expression<Func<T, bool>> cond, bool asNoTracking = true, params Expression<Func<T, object>>[] includes);
        Task DeleteAsync(int id);
        void Add(T entity);  // Method to add a new record to the database
        void Update(T entity);  // Method to update an existing record's information in the database
    }
}
