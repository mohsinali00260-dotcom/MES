using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
namespace MES.Endpoints.Modules;

/// <summary>Reminds inspectors when a timed in-process check is due on a running order.</summary>
public class InspectionDueJob(IStore store, NotificationService alerts, TimeProvider clock) : IPeriodicJob
{
    public async Task RunAsync()
    {
        var now = clock.GetUtcNow();
        var templates = await store.ListAsync(store.Query<InspectionTemplate>().Where(t => t.IsActive && t.FrequencyMinutes != null));
        foreach (var order in await store.ListAsync(store.Query<ProductionOrder>().Where(o => o.Status == OrderStatus.InProgress)))
            foreach (var t in templates.Where(t => t.ProductId == null || t.ProductId == order.ProductId))
            {
                var last = await store.FirstAsync(store.Query<Inspection>().Where(i => i.OrderId == order.Id && i.TemplateId == t.Id).OrderByDescending(i => i.CreatedAt));
                var since = last?.CreatedAt ?? order.ActualStart ?? now;
                if (now - since >= TimeSpan.FromMinutes(t.FrequencyMinutes!.Value))
                    await alerts.RaiseAsync($"inspection:{t.Code}", Severity.Info, $"Inspection due: {t.Name}", $"Order {order.OrderNumber}", order.Id, Role.QualityInspector);
            }
    }
}

public class DowntimeAlertJob(IStore store, NotificationService alerts, AlertOptions options, TimeProvider clock) : IPeriodicJob
{
    public async Task RunAsync()
    {
        var cutoff = clock.GetUtcNow().AddMinutes(-options.CriticalDowntimeMinutes);
        foreach (var d in await store.ListAsync(store.Query<DowntimeRecord>().Where(d => d.EndedAt == null && d.StartedAt < cutoff)))
            await alerts.RaiseAsync("downtime", Severity.Critical, "Critical downtime", d.Description ?? "A line has been down for a long time.",
                d.MachineId ?? d.ProductionLineId, Role.ProductionSupervisor, Role.ProductionManager);
    }
}

public class QualityModule : IModule
{
    public void Services(IServiceCollection s)
    {
        s.AddScoped<QualityService>();
        s.AddScoped<IPeriodicJob, InspectionDueJob>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        api.Crud<InspectionTemplate, TemplateInput>("inspection-templates", Perm.QualityView, Perm.QualityManage);
        api.Crud<InspectionParameter, ParameterInput>("inspection-parameters", Perm.QualityView, Perm.QualityManage);
        var q = api.MapGroup("/quality").WithTags("Quality");
        q.MapGet("/templates/{id:guid}/parameters", (Guid id, IStore s) =>
            s.ListAsync(s.Query<InspectionParameter>().Where(p => p.TemplateId == id).OrderBy(p => p.Name))).Allow(Perm.QualityView);
        q.MapGet("/inspections", ([AsParameters] Q page, Guid? orderId, IStore s) =>
            s.PageAsync(s.Query<Inspection>().Where(i => orderId == null || i.OrderId == orderId), page.To(), "Number", "LotNumber")).Allow(Perm.QualityView);
        q.MapGet("/inspections/{id:guid}/results", (Guid id, IStore s) => s.ListAsync(s.Query<InspectionResult>().Where(r => r.InspectionId == id))).Allow(Perm.QualityView);
        q.MapPost("/inspections", (InspectionInput r, QualityService s) => s.InspectAsync(r)).Allow(Perm.QualityRecord);
        q.MapPost("/inspections/{id:guid}/approve", (Guid id, QualityService s) => s.DecideAsync(id, true)).Allow(Perm.QualityManage);
        q.MapPost("/inspections/{id:guid}/reject", (Guid id, QualityService s) => s.DecideAsync(id, false)).Allow(Perm.QualityManage);
        q.MapPost("/inspections/{id:guid}/ncr", (Guid id, QualityService s) => s.RaiseNcrAsync(id)).Allow(Perm.QualityManage);
        q.MapGet("/defects", ([AsParameters] Q page, IStore s) => s.PageAsync(s.Query<Defect>(), page.To(), "Code", "Description")).Allow(Perm.QualityView);
        q.MapPost("/defects", (DefectInput r, QualityService s) => s.AddDefectAsync(r)).Allow(Perm.QualityRecord);
        q.MapGet("/non-conformances", ([AsParameters] Q page, IStore s) => s.PageAsync(s.Query<NonConformance>(), page.To(), "Number", "Title")).Allow(Perm.QualityView);
        q.MapPost("/non-conformances/{id:guid}/actions", (Guid id, CapaInput r, QualityService s) => s.AssignAsync(id, r)).Allow(Perm.QualityManage);
        q.MapPost("/non-conformances/{id:guid}/close", (Guid id, QualityService s) => s.CloseAsync(id)).Allow(Perm.QualityManage);
        q.MapGet("/actions", ([AsParameters] Q page, IStore s) => s.PageAsync(s.Query<CapaAction>(), page.To(), "Title")).Allow(Perm.QualityView);
        q.MapPost("/actions/{id:guid}/complete", (Guid id, NotesInput r, QualityService s) => s.CompleteActionAsync(id, r)).Allow(Perm.QualityRecord);
    }
}

public class DowntimeModule : IModule
{
    public void Services(IServiceCollection s)
    {
        s.AddScoped<DowntimeService>();
        s.AddScoped<IStatusChangeHandler>(p => p.GetRequiredService<DowntimeService>());
        s.AddScoped<IPeriodicJob, DowntimeAlertJob>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        api.Crud<DowntimeReason, ReasonInput>("downtime-reasons", Perm.ProductionView, Perm.ProductionManage);
        var g = api.MapGroup("/downtime").WithTags("Downtime");
        g.MapGet("/", ([AsParameters] Q q, Guid? lineId, IStore s) =>
            s.PageAsync(s.Query<DowntimeRecord>().Where(d => lineId == null || d.ProductionLineId == lineId), q.To(), "Description", "Responsibility")).Allow(Perm.ProductionView);
        g.MapPost("/", (DowntimeInput r, DowntimeService s) => s.SaveAsync(null, r)).Allow(Perm.DowntimeRecord);
        g.MapPut("/{id:guid}", (Guid id, DowntimeInput r, DowntimeService s) => s.SaveAsync(id, r)).Allow(Perm.DowntimeRecord);
        g.MapPost("/{id:guid}/close", (Guid id, DowntimeService s) => s.CloseAsync(id)).Allow(Perm.DowntimeRecord);
    }
}
