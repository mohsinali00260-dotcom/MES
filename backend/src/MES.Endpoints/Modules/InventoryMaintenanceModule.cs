using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
namespace MES.Endpoints.Modules;

public class MaintenanceJob(MaintenanceService s) : IPeriodicJob { public Task RunAsync() => s.GenerateDueAsync(); }

public class InventoryModule : IModule
{
    public void Services(IServiceCollection s) => s.AddScoped<InventoryService>();

    public void Map(IEndpointRouteBuilder api)
    {
        api.Crud<Material, MaterialInput>("materials", Perm.InventoryView, Perm.InventoryManage);
        var g = api.MapGroup("/inventory").WithTags("Inventory");
        g.MapGet("/stock", (InventoryService s) => s.StockAsync()).Allow(Perm.InventoryView);
        g.MapGet("/wip", (InventoryService s) => s.WipAsync()).Allow(Perm.InventoryView);
        g.MapGet("/lots", ([AsParameters] Q q, IStore s) => s.PageAsync(s.Query<MaterialLot>(), q.To(), "LotNumber")).Allow(Perm.InventoryView);
        g.MapGet("/transactions", ([AsParameters] Q q, Guid? orderId, Guid? lotId, IStore s) =>
            s.PageAsync(s.Query<MaterialTransaction>().Where(t => (orderId == null || t.OrderId == orderId) && (lotId == null || t.LotId == lotId)), q.To(), "Note")).Allow(Perm.InventoryView);
        g.MapPost("/transactions", (TransactionInput r, InventoryService s) => s.PostAsync(r)).Allow(Perm.InventoryManage);
        g.MapGet("/finished-goods", async (IStore s) =>
        {
            var orders = await s.ListAsync(s.Query<ProductionOrder>().Where(o => o.GoodQuantity > 0));
            var products = (await s.AllAsync<Product>()).ToDictionary(p => p.Id);
            return orders.GroupBy(o => o.ProductId).Select(x => new { Id = x.Key, products[x.Key].Code, products[x.Key].Name, Produced = x.Sum(o => o.GoodQuantity) }).OrderBy(x => x.Code);
        }).Allow(Perm.InventoryView);
    }
}

public class MaintenanceModule : IModule
{
    public void Services(IServiceCollection s) { s.AddScoped<MaintenanceService>(); s.AddScoped<IPeriodicJob, MaintenanceJob>(); }

    public void Map(IEndpointRouteBuilder api)
    {
        api.Crud<MaintenanceSchedule, ScheduleInput>("maintenance-schedules", Perm.MaintenanceView, Perm.MaintenanceManage);
        var g = api.MapGroup("/maintenance").WithTags("Maintenance");
        // Operators can raise and see breakdown requests; only engineers work them.
        g.MapGet("/orders", ([AsParameters] Q q, MaintenanceStatus? status, IStore s) =>
            s.PageAsync(s.Query<MaintenanceOrder>().Where(o => status == null || o.Status == status), q.To(), "Number", "Description")).Allow(Perm.MaintenanceRequest);
        g.MapPost("/orders", (WorkOrderInput r, MaintenanceService s) => s.CreateAsync(r)).Allow(Perm.MaintenanceRequest);
        g.MapPost("/orders/{id:guid}/assign", (Guid id, AssignInput r, MaintenanceService s) => s.AssignAsync(id, r)).Allow(Perm.MaintenanceManage);
        g.MapPost("/orders/{id:guid}/start", (Guid id, MaintenanceService s) => s.StartAsync(id)).Allow(Perm.MaintenanceManage);
        g.MapPost("/orders/{id:guid}/log", (Guid id, NotesInput r, MaintenanceService s) => s.LogAsync(id, r)).Allow(Perm.MaintenanceManage);
        g.MapPost("/orders/{id:guid}/complete", (Guid id, NotesInput r, MaintenanceService s) => s.CompleteAsync(id, r)).Allow(Perm.MaintenanceManage);
        g.MapPost("/orders/{id:guid}/spare-parts", async (Guid id, TransactionInput r, IStore store, InventoryService inventory) =>
        {
            var order = await store.GetAsync<MaintenanceOrder>(id);
            if (order.Status != MaintenanceStatus.InProgress) throw Fail.Conflict("Start the work order before using parts.");
            r.MaintenanceOrderId = id; r.OrderId = null;
            // Spare parts leave stock and are consumed at once.
            var clientId = r.ClientId ?? Guid.NewGuid();
            r.ClientId = clientId; r.Type = TransactionType.Issue;
            return await store.AtomicAsync(async () =>
            {
                var issued = await inventory.PostAsync(r);
                r.ClientId = new Guid(clientId.ToByteArray().Reverse().ToArray()); r.Type = TransactionType.Consumption;
                await inventory.PostAsync(r);
                return issued;
            });
        }).Allow(Perm.MaintenanceManage);
        g.MapGet("/reliability", (DateTimeOffset? from, DateTimeOffset? to, MaintenanceService s, TimeProvider clock) =>
            s.ReliabilityAsync(from?.ToUniversalTime() ?? clock.GetUtcNow().AddDays(-30), to?.ToUniversalTime() ?? clock.GetUtcNow())).Allow(Perm.MaintenanceView);
    }
}
