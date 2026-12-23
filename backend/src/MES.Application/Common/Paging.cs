using System.Linq.Expressions;
using System.Reflection;
namespace MES.Application;

public static class Paging
{
    /// <summary>Server-side search over the named string properties, sort by any property, then page.</summary>
    public static async Task<PagedResult<T>> PageAsync<T>(this IStore store, IQueryable<T> q, ListQuery query, params string[] searchable)
    {
        var p = Expression.Parameter(typeof(T), "x");
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = Expression.Constant(query.Search.Trim().ToLowerInvariant());
            Expression? any = null;
            foreach (var name in searchable)
            {
                if (typeof(T).GetProperty(name) is not { } prop || prop.PropertyType != typeof(string)) continue;
                var member = Expression.Property(p, prop);
                var lowered = Expression.Call(Expression.Coalesce(member, Expression.Constant("")), nameof(string.ToLower), null);
                var contains = Expression.Call(lowered, typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!, term);
                any = any is null ? contains : Expression.OrElse(any, contains);
            }
            if (any is not null) q = q.Where(Expression.Lambda<Func<T, bool>>(any, p));
        }

        var sortProp = typeof(T).GetProperty(query.Sort ?? "CreatedAt",
            BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
        var desc = query.Sort is null || query.Desc;
        if (sortProp is { CanWrite: true } && sortProp.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null)
        {
            var key = Expression.Lambda(Expression.Property(p, sortProp), p);
            var call = Expression.Call(typeof(Queryable), desc ? "OrderByDescending" : "OrderBy",
                [typeof(T), sortProp.PropertyType], q.Expression, Expression.Quote(key));
            q = q.Provider.CreateQuery<T>(call);
        }

        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 500);
        var total = await store.CountAsync(q);
        return new(await store.ListAsync(q.Skip((page - 1) * size).Take(size)), total, page, size);
    }
}
