using System.Linq.Expressions;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HrPayroll.DAL.Repositories;

// Repositories never call SaveChanges; UnitOfWork.CommitAsync does.
public class GenericRepository<T> : IGenericRepository<T> where T : class
{
    protected readonly AppDbContext Context;
    protected readonly DbSet<T> Set;

    public GenericRepository(AppDbContext context)
    {
        Context = context;
        Set = context.Set<T>();
    }

    // Not Set.FindAsync: Find skips global query filters, so it would hand back soft-deleted rows
    // (an edit page for a deleted employee, for example). A normal query applies the filter.
    public virtual Task<T?> GetByIdAsync(int id) =>
        Set.FirstOrDefaultAsync(e => EF.Property<int>(e, "Id") == id);
    public virtual Task<List<T>> GetAllAsync() => Set.ToListAsync();
    public virtual Task<List<T>> FindAsync(Expression<Func<T, bool>> predicate) => Set.Where(predicate).ToListAsync();
    public virtual Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate) => Set.FirstOrDefaultAsync(predicate);
    public virtual Task<bool> AnyAsync(Expression<Func<T, bool>> predicate) => Set.AnyAsync(predicate);
    public virtual IQueryable<T> Query() => Set.AsQueryable();
    public virtual async Task AddAsync(T entity) => await Set.AddAsync(entity);
    public virtual void Update(T entity) => Set.Update(entity);

    // Entities deriving from BaseEntity are soft-deleted; others are removed.
    public virtual void Remove(T entity)
    {
        if (entity is BaseEntity be) be.IsDeleted = true;
        else Set.Remove(entity);
    }
}
