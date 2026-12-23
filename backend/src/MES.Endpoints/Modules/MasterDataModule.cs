using MES.Application;
using MES.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace MES.Endpoints.Modules;

public static class CrudRoutes
{
    public static void Crud<T, TInput>(this IEndpointRouteBuilder api, string route,
        string view = Perm.MasterView, string manage = Perm.MasterManage)
        where T : Entity, new() where TInput : class, IInput<T>
    {
        var g = api.MapGroup("/" + route).WithTags(route);
        g.MapGet("/", ([AsParameters] Q q, CrudService<T> s) => s.ListAsync(q.To())).Allow(view);
        g.MapGet("/{id:guid}", (Guid id, CrudService<T> s) => s.GetAsync(id)).Allow(view);
        g.MapPost("/", async (TInput r, CrudService<T> s) =>
        {
            var e = await s.CreateAsync(r, r.ApplyAsync);
            return Results.Created($"/api/v1/{route}/{e.Id}", e);
        }).Allow(manage);
        g.MapPut("/{id:guid}", (Guid id, TInput r, CrudService<T> s) => s.UpdateAsync(id, r, r.ApplyAsync)).Allow(manage);
        g.MapDelete("/{id:guid}", async (Guid id, CrudService<T> s) => { await s.DeleteAsync(id); return Results.NoContent(); }).Allow(manage);
    }
}

public class MasterDataModule : IModule
{
    public void Map(IEndpointRouteBuilder api)
    {
        api.Crud<Plant, PlantInput>("plants");
        api.Crud<Department, DepartmentInput>("departments");
        api.Crud<ProductionLine, LineInput>("production-lines");
        api.Crud<MachineType, MachineTypeInput>("machine-types");
        api.Crud<Machine, MachineInput>("machines", manage: Perm.MachinesManage);
        api.Crud<UnitOfMeasure, UnitInput>("units");
        api.Crud<Shift, ShiftInput>("shifts");
        api.Crud<Product, ProductInput>("products");
        api.Crud<CalendarException, CalendarInput>("calendar-exceptions");
    }
}
