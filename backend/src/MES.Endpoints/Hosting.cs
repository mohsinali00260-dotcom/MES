using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
namespace MES.Endpoints;

/// <summary>A feature module. Implementations in this assembly are discovered automatically.</summary>
public interface IModule
{
    void Services(IServiceCollection services) { }
    void Map(IEndpointRouteBuilder api) { }
}

public interface IHubModule : IModule { void MapHubs(IEndpointRouteBuilder app); }

public class CurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? P => http.HttpContext?.User;
    public Guid? Id => Guid.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string Name => P?.FindFirstValue(ClaimTypes.Name) ?? "system";
    public Role? Role => Enum.TryParse<Role>(P?.FindFirstValue(ClaimTypes.Role), out var r) ? r : null;
}

public static class Hosting
{
    public const string StampClaim = "stamp";

    private static IReadOnlyList<IModule> Modules() => typeof(Hosting).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(IModule).IsAssignableFrom(t))
        .OrderBy(t => t.Name).Select(t => (IModule)Activator.CreateInstance(t)!).ToList();

    public static IServiceCollection AddMes(this IServiceCollection services, AuthOptions auth)
    {
        services.AddHttpContextAccessor();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "-",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
        });
        services.AddSingleton(auth);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<Audit>();
        services.AddScoped<AuthService>();
        services.AddScoped(typeof(CrudService<>));
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddAuthorization(o =>
        {
            foreach (var permission in Perm.All)
                o.AddPolicy(permission, p => p.RequireAssertion(c =>
                    Enum.TryParse<Role>(c.User.FindFirstValue(ClaimTypes.Role), out var role) && Perm.Has(role, permission)));
        });
        foreach (var m in Modules()) m.Services(services);
        return services;
    }

    /// <summary>Call after UseAuthentication/UseAuthorization is configured by the host.</summary>
    public static WebApplication UseMesErrors(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            try { await next(ctx); }
            catch (AppException ex) { await Problem(ctx, ex.Status, ex.Message); }
            catch (BadHttpRequestException ex) { await Problem(ctx, ex.StatusCode, "The request body or parameters are invalid."); }
            catch (Exception ex)
            {
                ctx.RequestServices.GetRequiredService<ILogger<CurrentUser>>().LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
                await Problem(ctx, 500, "An unexpected error occurred.");
            }
        });
        return app;
    }

    private static Task Problem(HttpContext ctx, int status, string detail)
    {
        if (ctx.Response.HasStarted) return Task.CompletedTask;
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { status, title = detail, traceId = ctx.TraceIdentifier },
            options: (JsonSerializerOptions?)null, contentType: "application/problem+json");
    }

    /// <summary>Rejects tokens of deactivated users and tokens issued before logout, reset or role change.</summary>
    public static WebApplication UseSessionValidation(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true)
            {
                var store = ctx.RequestServices.GetRequiredService<IStore>();
                var id = Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var g) ? g : Guid.Empty;
                var stamp = ctx.User.FindFirstValue(StampClaim);
                if (!await store.AnyAsync(store.Query<User>().Where(u => u.Id == id && u.IsActive && u.SecurityStamp == stamp)))
                {
                    await Problem(ctx, 401, "Your session has ended. Sign in again.");
                    return;
                }
            }
            await next(ctx);
        });
        return app;
    }

    public static WebApplication MapMes(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        foreach (var m in Modules()) m.Map(api);
        foreach (var m in Modules().OfType<IHubModule>()) m.MapHubs(app);
        return app;
    }

    public static RouteHandlerBuilder Allow(this RouteHandlerBuilder b, string permission) => b.RequireAuthorization(permission);
}
