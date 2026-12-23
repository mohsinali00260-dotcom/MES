using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public static class Validation
{
    public static void Validate(object input)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), results, true))
            throw Fail.Invalid(string.Join(" ", results.Select(r => r.ErrorMessage)));
    }
}

/// <summary>Shared create/update/delete for master data, with validation and audit.</summary>
public class CrudService<T>(IStore store, Audit audit) where T : Entity, new()
{
    public Task<PagedResult<T>> ListAsync(ListQuery q, IQueryable<T>? source = null) =>
        store.PageAsync(source ?? store.Query<T>(), q, "Code", "Name", "Email", "FullName", "OrderNumber", "Title", "Number");

    public Task<T> GetAsync(Guid id) => store.GetAsync<T>(id);

    public async Task<T> CreateAsync(object input, Func<T, IStore, Task> apply)
    {
        Validation.Validate(input);
        var entity = new T();
        await apply(entity, store);
        store.Add(entity);
        audit.Created(entity);
        await store.SaveAsync();
        return entity;
    }

    public async Task<T> UpdateAsync(Guid id, object input, Func<T, IStore, Task> apply)
    {
        Validation.Validate(input);
        var entity = await store.GetAsync<T>(id);
        var before = Audit.Snapshot(entity);
        // Work on a copy first so a rejected change never leaves the tracked entity half-edited.
        var copy = new T();
        Copy(entity, copy);
        await apply(copy, store);
        foreach (var key in typeof(T).GetCustomAttributes(typeof(UniqueKeyAttribute), true).Cast<UniqueKeyAttribute>())
        {
            var props = key.Properties.Select(n => typeof(T).GetProperty(n)!).ToArray();
            if (props.All(p => Equals(p.GetValue(copy), p.GetValue(entity)))) continue;
            // Master data tables are small, so comparing in memory is fine; the database index is the final guard.
            var others = await store.ListAsync(store.Query<T>().Where(o => o.Id != id));
            if (others.Any(o => props.All(p => Equals(p.GetValue(o), p.GetValue(copy)))))
                throw Fail.Conflict($"A {typeof(T).Name} with the same {string.Join(" + ", key.Properties)} already exists.");
        }
        Copy(copy, entity);
        audit.Updated(entity, before);
        await store.SaveAsync();
        return entity;
    }

    public async Task DeleteAsync(Guid id)
    {
        var entity = await store.GetAsync<T>(id);
        store.Remove(entity);
        audit.Deleted(entity);
        await store.SaveAsync();
    }

    private static void Copy(T from, T to)
    {
        foreach (var p in typeof(T).GetProperties())
            if (p.CanWrite) p.SetValue(to, p.GetValue(from));
    }
}
