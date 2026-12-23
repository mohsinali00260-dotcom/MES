using MES.Application;
using MES.Domain;
using Microsoft.EntityFrameworkCore;
namespace MES.Infrastructure;

public class EfStore(MesDbContext db, ICurrentUser user, TimeProvider clock) : IStore
{
    public IQueryable<T> Query<T>() where T : Entity => db.Set<T>();
    public Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => query.ToListAsync(ct);
    public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => query.CountAsync(ct);
    public void Add<T>(T entity) where T : Entity => db.Set<T>().Add(entity);
    public void Remove<T>(T entity) where T : Entity => db.Set<T>().Remove(entity);

    public async Task<T> AtomicAsync<T>(Func<Task<T>> work)
    {
        if (db.Database.CurrentTransaction is not null) return await work();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await work(); // disposing without commit rolls back
        await transaction.CommitAsync();
        return result;
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        foreach (var entry in db.ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added) { entry.Entity.CreatedAt = now; entry.Entity.CreatedBy = user.Name; }
            else if (entry.State == EntityState.Modified) { entry.Entity.UpdatedAt = now; entry.Entity.UpdatedBy = user.Name; entry.Entity.Version++; }
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); throw new AppException(503, "The record was changed at the same time by someone else. Try again."); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); throw Fail.Conflict("The change conflicts with existing data (duplicate or record in use)."); }
    }
}
