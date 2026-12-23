using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
namespace MES.Endpoints.Modules;

public record struct F(DateOnly? From, DateOnly? To, Guid? PlantId, Guid? DepartmentId, Guid? LineId, Guid? ShiftId)
{
    public AnalyticsFilter To_(TimeProvider clock)
    {
        var to = To ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return new(From ?? to.AddDays(-6), to, PlantId, DepartmentId, LineId, ShiftId);
    }
}

public class AnalyticsModule : IModule
{
    public void Services(IServiceCollection s) { s.AddScoped<AnalyticsService>(); s.AddScoped<ReportService>(); }

    public void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/dashboard/overview", ([AsParameters] F f, AnalyticsService s, TimeProvider c) => s.DashboardAsync(f.To_(c))).Allow(Perm.ProductionView);
        api.MapGet("/analytics/oee", ([AsParameters] F f, AnalyticsService s, TimeProvider c) => s.LineKpisAsync(f.To_(c))).Allow(Perm.ProductionView);
        api.MapGet("/analytics/machines", ([AsParameters] F f, AnalyticsService s, TimeProvider c) => s.MachinesAsync(f.To_(c))).Allow(Perm.ProductionView);
        api.Crud<OeeSettings, OeeSettingsInput>("oee-settings", Perm.ProductionView, Perm.MasterManage);

        api.MapGet("/reports/{name}", async (string name, string? format, [AsParameters] F f, ReportService s, ICurrentUser me, TimeProvider c) =>
        {
            if (name == "audit" && (me.Role is not { } role || !Perm.Has(role, Perm.AuditView))) throw Fail.Forbidden("Audit reports need audit permission.");
            var report = await s.BuildAsync(name, f.To_(c));
            return format?.ToLowerInvariant() switch
            {
                "xlsx" => Results.File(Export.Xlsx(report), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx"),
                "pdf" => Results.File(Export.Pdf(report), "application/pdf", $"{name}.pdf"),
                null or "json" => Results.Ok(report),
                _ => throw Fail.Invalid("Format must be json, xlsx or pdf.")
            };
        }).Allow(Perm.ReportsView);
    }
}
