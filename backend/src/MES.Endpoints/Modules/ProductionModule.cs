using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
namespace MES.Endpoints.Modules;

public class ProductionModule : IModule
{
    public void Services(IServiceCollection s) { s.AddScoped<ShiftCalendar>(); s.AddScoped<ProductionService>(); }

    public void Map(IEndpointRouteBuilder api)
    {
        var g = api.MapGroup("/production-orders").WithTags("Production orders");
        g.MapGet("/", ([AsParameters] Q q, OrderStatus? status, Guid? lineId, IStore store) =>
            store.PageAsync(store.Query<ProductionOrder>().Where(o => (status == null || o.Status == status) && (lineId == null || o.ProductionLineId == lineId)),
                q.To(), "OrderNumber")).Allow(Perm.ProductionView);
        g.MapGet("/{id:guid}", (Guid id, IStore s) => s.GetAsync<ProductionOrder>(id)).Allow(Perm.ProductionView);
        g.MapPost("/", (OrderInput r, ProductionService s) => s.SaveOrderAsync(null, r)).Allow(Perm.ProductionManage);
        g.MapPut("/{id:guid}", (Guid id, OrderInput r, ProductionService s) => s.SaveOrderAsync(id, r)).Allow(Perm.ProductionManage);
        g.MapPost("/{id:guid}/{action:alpha}", (Guid id, string action, ProductionService s) => s.TransitionAsync(id, action)).Allow(Perm.ProductionManage);
        g.MapGet("/{id:guid}/operations", (Guid id, IStore s) => s.ListAsync(s.Query<ProductionOperation>().Where(o => o.OrderId == id).OrderBy(o => o.Sequence))).Allow(Perm.ProductionView);
        g.MapPost("/{id:guid}/routing", (Guid id, OperationInput r, ProductionService s) => s.AddOperationAsync(id, r)).Allow(Perm.ProductionManage);
        g.MapGet("/{id:guid}/history", (Guid id, IStore s) => s.ListAsync(s.Query<AuditLog>().Where(a => a.EntityId == id).OrderBy(a => a.CreatedAt))).Allow(Perm.ProductionView);

        api.MapPost("/production-operations/{id:guid}/status/{status}", (Guid id, OperationStatus status, ProductionService s) => s.SetOperationAsync(id, status)).Allow(Perm.ProductionRecord);

        var records = api.MapGroup("/production-records").WithTags("Production records");
        records.MapGet("/", ([AsParameters] Q q, Guid? orderId, IStore s) =>
            s.PageAsync(s.Query<ProductionRecord>().Where(x => orderId == null || x.OrderId == orderId), q.To(), "CreatedBy")).Allow(Perm.ProductionView);
        records.MapPost("/", (RecordInput r, ProductionService s) => s.RecordAsync(r)).Allow(Perm.ProductionRecord);
        records.MapPost("/{id:guid}/correct", (Guid id, CorrectionInput r, ProductionService s) => s.CorrectAsync(id, r)).Allow(Perm.ProductionRecord);

        api.MapGet("/staff", (IStore s) => s.ListAsync(s.Query<User>().Where(u => u.IsActive).OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.Role }))).Allow(Perm.ProductionView);
        api.Crud<OperatorAssignment, AssignmentInput>("assignments", Perm.ProductionView, Perm.WorkforceManage);
        api.Crud<ShiftHandover, HandoverInput>("handovers", Perm.ProductionView, Perm.ProductionRecord);
        api.MapPost("/handovers/{id:guid}/acknowledge", async (Guid id, IStore s, ICurrentUser me, Audit audit) =>
        {
            var h = await s.GetAsync<ShiftHandover>(id);
            if (h.AcknowledgedBy is not null) throw Fail.Conflict("Already acknowledged.");
            if (h.CreatedBy == me.Name) throw Fail.Conflict("The next shift must acknowledge the handover, not its author.");
            var before = Audit.Snapshot(h);
            h.AcknowledgedBy = me.Name;
            audit.Updated(h, before, "Acknowledge");
            await s.SaveAsync();
            return h;
        }).Allow(Perm.ProductionRecord);
    }
}
