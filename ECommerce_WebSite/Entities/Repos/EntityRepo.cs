using Entities.Data;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace Entities.Repos
{
    public class EntityRepo<T> : IEntityRepo<T> where T : class
    {
        private readonly ECommContext _context;
        private readonly DbSet<T> _set;

        public EntityRepo(ECommContext context)
        {
            _context = context;
            _set = _context.Set<T>();
        }

        public IQueryable<T> Query(Expression<Func<T, bool>>? filter = null, params Expression<Func<T, object>>[] includes)
        {
            IQueryable<T> query = _set.AsNoTracking();

            if (filter != null)
                query = query.Where(filter);

            if (includes != null)
            {
                foreach (var include in includes)
                {
                    query = query.Include(include);
                }
            }

            return query;
        }

        public async Task<List<T>> GetAllAsync(bool asNoTracking = true)
        {
            IQueryable<T> query = asNoTracking ? _set.AsNoTracking() : _set;
            return await query.ToListAsync();
        }

        public async Task<T?> GetByIdAsync(int id)
        {
            return await _set.FindAsync(id);
        }

        public async Task<List<T>> FindAllAsync(Expression<Func<T, bool>> cond, bool asNoTracking = true, params Expression<Func<T, object>>[] includes)
        {
            IQueryable<T> query = asNoTracking ? _set.AsNoTracking() : _set;
            query = query.Where(cond);

            if (includes != null)
            {
                foreach (var include in includes)
                {
                    query = query.Include(include);
                }
            }

            return await query.ToListAsync();
        }

        public async Task DeleteAsync(int id)
        {
            var entity = await GetByIdAsync(id);
            if (entity != null)
            {
                _set.Remove(entity);
            }
        }
        
        public void Add(T entity)
        {
            _set.Add(entity);
        }

        public void Update(T entity)
        {
            _set.Update(entity);
        }
    }
}
