using MES.Domain;
namespace MES.Application;

public class AppException(int status, string message) : Exception(message) { public int Status { get; } = status; }
public static class Fail
{
    public static AppException Invalid(string m) => new(400, m);
    public static AppException Unauthorized(string m) => new(401, m);
    public static AppException Forbidden(string m) => new(403, m);
    public static AppException NotFound(string what) => new(404, $"{what} was not found.");
    public static AppException Conflict(string m) => new(409, m);
    public static void When(bool condition, string message) { if (condition) throw Invalid(message); }
}

public interface ICurrentUser
{
    Guid? Id { get; }
    string Name { get; }
    Role? Role { get; }
}

public interface IStore
{
    IQueryable<T> Query<T>() where T : Entity;
    Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct = default);
    Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default);
    void Add<T>(T entity) where T : Entity;
    void Remove<T>(T entity) where T : Entity;
    Task SaveAsync(CancellationToken ct = default);
    /// <summary>Runs several saves so that they all succeed or all roll back.</summary>
    Task<T> AtomicAsync<T>(Func<Task<T>> work);
}

public static class StoreExtensions
{
    public static async Task<T?> FirstAsync<T>(this IStore store, IQueryable<T> q) => (await store.ListAsync(q.Take(1))).FirstOrDefault();
    public static async Task<bool> AnyAsync<T>(this IStore store, IQueryable<T> q) => await store.CountAsync(q) > 0;
    public static async Task<T> GetAsync<T>(this IStore store, Guid id) where T : Entity =>
        await store.FirstAsync(store.Query<T>().Where(x => x.Id == id)) ?? throw Fail.NotFound(typeof(T).Name);
    public static Task<List<T>> AllAsync<T>(this IStore store) where T : Entity => store.ListAsync(store.Query<T>());
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public class ListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? Search { get; set; }
    public string? Sort { get; set; }
    public bool Desc { get; set; }
}
