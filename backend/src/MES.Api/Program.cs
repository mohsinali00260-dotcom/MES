using MES.Application;
using MES.Endpoints;
using MES.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Logging.ClearProviders().AddJsonConsole();
builder.Services.AddMes(config.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());
builder.Services.AddDbContext<MesDbContext>(o => o.UseSqlServer(
    config.GetConnectionString("Mes") ?? throw new InvalidOperationException("ConnectionStrings:Mes is not set.")));
builder.Services.AddScoped<IStore, EfStore>();
builder.Services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();

var key = JwtTokenIssuer.Key(config);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = "mes", ValidAudience = "mes", IssuerSigningKey = key, ClockSkew = TimeSpan.FromSeconds(30)
    };
    // SignalR cannot set headers on WebSocket connections.
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = c =>
        {
            if (c.Request.Path.StartsWithSegments("/hubs")) c.Token = c.Request.Query["access_token"];
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseMesErrors();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
else app.UseHsts();
app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseSessionValidation();
app.UseAuthorization();
app.UseRateLimiter();
app.MapMes();
app.MapGet("/health", async (MesDbContext db) => await db.Database.CanConnectAsync() ? Results.Ok("healthy") : Results.StatusCode(503));

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
    // Use migrations when the project has them; otherwise create the schema for a first run.
    if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();
    if (config["Seed:AdminEmail"] is { Length: > 0 } email && config["Seed:AdminPassword"] is { Length: > 0 } password)
        await scope.ServiceProvider.GetRequiredService<AuthService>().SeedAdminAsync(email, password);
}
app.Run();
