using System.Reflection;
using MES.Domain;
namespace MES.Application;

/// <summary>
/// Thread-safe in-memory IStore for tests and demos. Enforces the same [UniqueKey] and [Ref]
/// rules the database does. Not for production: data is lost on restart and nothing is rolled back.
/// </summary>
public class InMemoryStore(ICurrentUser? user = null, TimeProvider? clock = null) : IStore
{
    private readonly Dictionary<Type, List<Entity>> _data = [];
    private readonly List<Entity> _added = [], _removed = [];
    private readonly Lock _gate = new();

    private List<Entity> Set(Type t) { if (!_data.TryGetValue(t, out var l)) _data[t] = l = []; return l; }

    public IQueryable<T> Query<T>() where T : Entity { lock (_gate) return Set(typeof(T)).Cast<T>().ToList().AsQueryable(); }
    public Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
    public void Add<T>(T entity) where T : Entity { lock (_gate) _added.Add(entity); }
    public void Remove<T>(T entity) where T : Entity { lock (_gate) _removed.Add(entity); }

    public Task SaveAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            try
            {
                var now = (clock ?? TimeProvider.System).GetUtcNow();
                foreach (var e in _added)
                {
                    Check(e);
                    e.CreatedAt = now;
                    e.CreatedBy = user?.Name ?? "system";
                    Set(e.GetType()).Add(e);
                }
                foreach (var e in _removed)
                {
                    var referenced = _data.Values.SelectMany(x => x).Any(o => o != e && o.GetType().GetProperties()
                        .Any(p => p.GetCustomAttribute<RefAttribute>()?.Target == e.GetType() && Equals(p.GetValue(o), e.Id)));
                    if (referenced) throw Fail.Conflict($"{e.GetType().Name} is in use and cannot be deleted. Deactivate it instead.");
                    Set(e.GetType()).Remove(e);
                }
            }
            finally { _added.Clear(); _removed.Clear(); }
        }
        return Task.CompletedTask;
    }

    public Task<T> AtomicAsync<T>(Func<Task<T>> work) => work(); // no rollback in memory

    private void Check(Entity e)
    {
        var type = e.GetType();
        foreach (var key in type.GetCustomAttributes<UniqueKeyAttribute>())
        {
            var props = key.Properties.Select(n => type.GetProperty(n)!).ToArray();
            if (props.Any(p => p.GetValue(e) is null)) continue;
            if (Set(type).Any(o => o.Id != e.Id && props.All(p => Equals(p.GetValue(o), p.GetValue(e)))))
                throw Fail.Conflict($"A {type.Name} with the same {string.Join(" + ", key.Properties)} already exists.");
        }
        foreach (var p in type.GetProperties())
        {
            if (p.GetCustomAttribute<RefAttribute>() is not { } r || p.GetValue(e) is not Guid id) continue;
            if (!Set(r.Target).Any(x => x.Id == id) && !_added.Any(x => x.Id == id))
                throw Fail.Invalid($"{p.Name} does not refer to an existing {r.Target.Name}.");
        }
    }
}
