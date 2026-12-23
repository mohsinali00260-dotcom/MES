using System.Security.Cryptography;
using System.Text;
using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace MES.Endpoints.Modules;

[Authorize]
public class MesHub : Hub { }

public class SignalRRealtime(IHubContext<MesHub> hub) : IRealtime
{
    public Task PublishAsync(string type, object payload) => hub.Clients.All.SendAsync(type, payload);
}

/// <summary>Periodic checks: offline machines, targets and other modules' time-based alerts.</summary>
public class SweepWorker(IServiceScopeFactory scopes, ILogger<SweepWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (!stop.IsCancellationRequested)
        {
            try { if (!await timer.WaitForNextTickAsync(stop)) return; }
            catch (OperationCanceledException) { return; }
            try
            {
                using var scope = scopes.CreateScope();
                foreach (var job in scope.ServiceProvider.GetServices<IPeriodicJob>()) await job.RunAsync();
            }
            catch (Exception ex) { log.LogError(ex, "Periodic checks failed"); }
        }
    }
}
public interface IPeriodicJob { Task RunAsync(); }
public class MonitoringJob(MonitoringService monitoring) : IPeriodicJob { public Task RunAsync() => monitoring.SweepAsync(); }

/// <summary>Emails critical alerts outside the request that raised them.</summary>
public class EmailAlertsJob(IStore store, IEmailSender email, TimeProvider clock) : IPeriodicJob
{
    public async Task RunAsync()
    {
        var since = clock.GetUtcNow().AddHours(-1);
        foreach (var n in await store.ListAsync(store.Query<Notification>().Where(n => n.Severity == Severity.Critical && n.EmailedAt == null && n.CreatedAt > since)))
        {
            var ids = (await store.ListAsync(store.Query<NotificationRecipient>().Where(r => r.NotificationId == n.Id))).Select(r => r.UserId).ToList();
            foreach (var user in await store.ListAsync(store.Query<User>().Where(u => ids.Contains(u.Id))))
                await email.SendAsync(user.Email, $"MES: {n.Title}", n.Message);
            n.EmailedAt = clock.GetUtcNow();
            await store.SaveAsync();
        }
    }
}

public class MonitoringModule : IHubModule
{
    public void MapHubs(IEndpointRouteBuilder app) => app.MapHub<MesHub>("/hubs/mes");

    public void Services(IServiceCollection s)
    {
        s.AddSignalR();
        s.AddSingleton<IRealtime, SignalRRealtime>();
        s.AddSingleton(p => p.GetRequiredService<IConfiguration>().GetSection("Alerts").Get<AlertOptions>() ?? new AlertOptions());
        s.AddScoped<NotificationService>();
        s.AddScoped<MonitoringService>();
        s.AddScoped<IPeriodicJob, MonitoringJob>();
        s.AddScoped<IPeriodicJob, EmailAlertsJob>();
        s.AddHostedService<SweepWorker>();
    }

    private static bool KeyMatches(string? given, string? expected) =>
        expected is { Length: >= 32 } && given is not null &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    public void Map(IEndpointRouteBuilder api)
    {
        // Gateways authenticate with an API key, not a user session.
        api.MapPost("/machine-events", async (MachineEventInput e, HttpContext ctx, IConfiguration config, MonitoringService s) =>
            KeyMatches(ctx.Request.Headers["X-Api-Key"], config["Ingestion:ApiKey"]) ? Results.Ok(await s.IngestAsync(e)) : Results.Unauthorized())
            .WithTags("Machine integration").AllowAnonymous();
        api.MapPost("/machine-events/manual", (MachineEventInput e, MonitoringService s) =>
        {
            // Manual entries report status only; counters come from recorded production.
            e.TotalCount = e.GoodCount = e.RejectedCount = null;
            e.EventId = null;
            return s.IngestAsync(e, "manual");
        }).Allow(Perm.ProductionRecord);

        api.MapGet("/monitoring/lines", (MonitoringService s) => s.BoardAsync()).Allow(Perm.ProductionView);
        api.MapGet("/machines/{id:guid}/status", async (Guid id, IStore s, MonitoringService m) =>
        {
            var machine = await s.GetAsync<Machine>(id);
            return new { machine.Id, machine.Code, machine.Name, Status = machine.Status.ToString(), State = await m.StateAsync(id) };
        }).Allow(Perm.ProductionView);
        api.MapPost("/machines/{id:guid}/monitoring", async (Guid id, bool countsLineOutput, IStore s, MonitoringService m, Audit audit) =>
        {
            var machine = await s.GetAsync<Machine>(id);
            var state = await m.StateAsync(id);
            if (countsLineOutput)
            {
                var others = (await s.ListAsync(s.Query<Machine>().Where(x => x.ProductionLineId == machine.ProductionLineId && x.Id != id))).Select(x => x.Id).ToList();
                if (await s.AnyAsync(s.Query<MachineState>().Where(x => others.Contains(x.MachineId) && x.CountsLineOutput)))
                    throw Fail.Conflict("Another machine on this line already counts the line output.");
            }
            var before = Audit.Snapshot(state);
            state.CountsLineOutput = countsLineOutput;
            audit.Updated(state, before);
            await s.SaveAsync();
            return state;
        }).Allow(Perm.MachinesManage);
        api.MapGet("/machine-event-history", ([AsParameters] Q q, Guid? machineId, IStore s) =>
            s.PageAsync(s.Query<MachineEvent>().Where(e => machineId == null || e.MachineId == machineId), q.To(), "FaultCode", "Source")).Allow(Perm.ProductionView);
        api.MapGet("/machines/{id:guid}/telemetry", (Guid id, string? parameter, IStore s) =>
            s.ListAsync(s.Query<MachineTelemetry>().Where(t => t.MachineId == id && (parameter == null || t.Parameter == parameter))
                .OrderByDescending(t => t.Timestamp).Take(200))).Allow(Perm.ProductionView);
        api.Crud<MachineThreshold, ThresholdInput>("thresholds", Perm.ProductionView, Perm.MachinesManage);

        var n = api.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();
        n.MapGet("/", async (IStore s, ICurrentUser me) =>
        {
            var mine = await s.ListAsync(s.Query<NotificationRecipient>().Where(r => r.UserId == me.Id).OrderByDescending(r => r.CreatedAt).Take(100));
            var ids = mine.Select(r => r.NotificationId).ToList();
            var all = (await s.ListAsync(s.Query<Notification>().Where(x => ids.Contains(x.Id)))).ToDictionary(x => x.Id);
            return mine.Select(r => new { r.Id, all[r.NotificationId].Title, all[r.NotificationId].Message, Severity = all[r.NotificationId].Severity.ToString(), r.CreatedAt, Read = r.ReadAt != null });
        });
        n.MapPost("/{id:guid}/read", async (Guid id, IStore s, ICurrentUser me, TimeProvider clock) =>
        {
            var r = await s.GetAsync<NotificationRecipient>(id);
            if (r.UserId != me.Id) throw Fail.NotFound("Notification");
            r.ReadAt ??= clock.GetUtcNow();
            await s.SaveAsync();
            return Results.NoContent();
        });
    }
}
