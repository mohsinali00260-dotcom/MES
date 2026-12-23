using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using MES.Application;
using MES.Domain;
using MES.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

/// <summary>
/// The real endpoints and services over an in-memory store, with a test-only token scheme
/// (the production host uses JWT and SQL Server).
/// </summary>
public static class TestHost
{
    public const string ApiKey = "integration-test-key-0123456789-abcdef";
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static string Sign(string body) => Convert.ToHexString(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(body)));

    private class Issuer : ITokenIssuer
    {
        public string Issue(User u, DateTimeOffset expires)
        {
            var body = $"{u.Id}|{u.Role}|{u.SecurityStamp}|{u.Email}|{expires.ToUnixTimeSeconds()}";
            return $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(body))}.{Sign(body)}";
        }
    }
    private class Mail : IEmailSender { public Task SendAsync(string to, string subject, string body) => Task.CompletedTask; }

    private class Handler(IOptionsMonitor<AuthenticationSchemeOptions> o, Microsoft.Extensions.Logging.ILoggerFactory l, UrlEncoder e)
        : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var token = Request.Headers.Authorization.ToString().Replace("Bearer ", "");
            if (token == "") token = Request.Query["access_token"].ToString();
            var parts = token.Split('.');
            if (parts.Length != 2) return Task.FromResult(AuthenticateResult.NoResult());
            var body = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
            var f = body.Split('|');
            if (parts[1] != Sign(body) || long.Parse(f[4]) < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return Task.FromResult(AuthenticateResult.Fail("bad token"));
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, f[0]), new(ClaimTypes.Role, f[1]),
                new(Hosting.StampClaim, f[2]), new(ClaimTypes.Name, f[3])], "test");
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), "test")));
        }
    }

    public static async Task<WebApplication> StartAsync(string url, string adminEmail, string adminPassword)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseUrls(url);
        builder.Configuration["Ingestion:ApiKey"] = ApiKey;
        builder.Services.AddMes(new AuthOptions());
        builder.Services.AddSingleton<IStore>(p => new InMemoryStore(new CurrentUser(p.GetRequiredService<IHttpContextAccessor>())));
        builder.Services.AddSingleton<ITokenIssuer, Issuer>();
        builder.Services.AddSingleton<IEmailSender, Mail>();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, Handler>("test", null);
        var app = builder.Build();
        app.UseMesErrors();
        app.UseAuthentication();
        app.UseSessionValidation();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapMes();
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AuthService>().SeedAdminAsync(adminEmail, adminPassword);
        await app.StartAsync();
        return app;
    }
}
