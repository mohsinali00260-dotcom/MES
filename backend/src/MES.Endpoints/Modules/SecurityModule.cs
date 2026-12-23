using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace MES.Endpoints.Modules;

public class SecurityModule : IModule
{
    public void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Authentication").RequireRateLimiting("auth");
        auth.MapPost("/login", (LoginRequest r, AuthService s, HttpContext c) => s.LoginAsync(r, c.Connection.RemoteIpAddress?.ToString()));
        auth.MapPost("/logout", async (AuthService s) => { await s.LogoutAsync(); return Results.NoContent(); }).RequireAuthorization();
        auth.MapPost("/forgot-password", async (ForgotRequest r, AuthService s) => { await s.ForgotAsync(r); return Results.Accepted(); });
        auth.MapPost("/reset-password", async (ResetRequest r, AuthService s) => { await s.ResetAsync(r); return Results.NoContent(); });

        var users = api.MapGroup("/users").WithTags("Users").RequireAuthorization(Perm.UsersManage);
        users.MapGet("/", ([AsParameters] Q q, CrudService<User> s) => s.ListAsync(q.To()));
        users.MapPost("/", (UserInput r, AuthService s) => s.SaveUserAsync(null, r));
        users.MapPut("/{id:guid}", (Guid id, UserInput r, AuthService s) => s.SaveUserAsync(id, r));
        users.MapGet("/roles", () => Enum.GetValues<Role>().Select(r => new { role = r.ToString(), permissions = Perm.For(r) }));

        api.MapGet("/audit-logs", ([AsParameters] Q q, string? entityType, IStore store) =>
            store.PageAsync(store.Query<AuditLog>().Where(a => entityType == null || a.EntityType == entityType), q.To(), "EntityType", "Action", "CreatedBy"))
            .Allow(Perm.AuditView);
        api.MapGet("/login-activity", ([AsParameters] Q q, IStore store) => store.PageAsync(store.Query<LoginActivity>(), q.To(), "Email"))
            .Allow(Perm.AuditView);
    }
}

/// <summary>Query-string paging parameters.</summary>
public record struct Q(int? Page, int? PageSize, string? Search, string? Sort, bool? Desc)
{
    public ListQuery To() => new() { Page = Page ?? 1, PageSize = PageSize ?? 25, Search = Search, Sort = Sort, Desc = Desc ?? false };
}
