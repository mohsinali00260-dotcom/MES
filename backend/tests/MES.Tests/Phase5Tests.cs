using MES.Application;
using MES.Domain;

public static class Phase5Tests
{
    private static NotificationService Alerts(World w) => new(w.Store, w.Clock, new AlertOptions(), new NoRealtime());

    public static async Task Stock_cannot_go_negative_and_wip_is_bounded()
    {
        var w = await World.CreateAsync();
        var material = new Material { Code = "STEEL", Name = "Steel", UnitId = w.Unit.Id, ReorderLevel = 50 };
        w.Store.Add(material); await w.Store.SaveAsync();
        var order = await Phase2Tests.Released(w);
        var s = new InventoryService(w.Store, w.Audit, Alerts(w));
        TransactionInput Tx(TransactionType t, decimal q) => new() { Type = t, MaterialId = material.Id, LotNumber = "l1", Quantity = q, OrderId = t == TransactionType.Receipt ? null : order.Id };
        await s.PostAsync(Tx(TransactionType.Receipt, 100));
        await Assert.Fails(() => s.PostAsync(Tx(TransactionType.Issue, 101)), 409);
        await s.PostAsync(Tx(TransactionType.Issue, 60));
        await Assert.Fails(() => s.PostAsync(Tx(TransactionType.Consumption, 61)), 409);
        await s.PostAsync(Tx(TransactionType.Consumption, 40));
        await s.PostAsync(Tx(TransactionType.Return, 20));
        Assert.Equal(60m, (await s.StockAsync()).Single().OnHand);
        Assert.Equal(0m, (await s.WipAsync()).Single().InProcess);
    }

    public static async Task Preventive_orders_are_generated_once_and_reschedule()
    {
        var w = await World.CreateAsync();
        var schedule = new MaintenanceSchedule { MachineId = w.Machine.Id, Title = "Lubricate", IntervalDays = 30, NextDue = DateOnly.FromDateTime(w.Clock.Now.UtcDateTime) };
        w.Store.Add(schedule); await w.Store.SaveAsync();
        var s = new MaintenanceService(w.Store, w.Audit, Alerts(w), w.Clock);
        await s.GenerateDueAsync();
        await s.GenerateDueAsync();
        var order = w.Store.Query<MaintenanceOrder>().Single();
        await Assert.Fails(() => s.CompleteAsync(order.Id, new() { Notes = "done" }), 409);
        await s.StartAsync(order.Id);
        await s.CompleteAsync(order.Id, new() { Notes = "done" });
        Assert.Equal(schedule.NextDue, w.Machine.NextMaintenanceDate!.Value);
        Assert.True(schedule.NextDue > DateOnly.FromDateTime(w.Clock.Now.UtcDateTime));
    }

    public static async Task Mtbf_and_mttr()
    {
        var w = await World.CreateAsync();
        var s = new MaintenanceService(w.Store, w.Audit, Alerts(w), w.Clock);
        var from = w.Clock.Now;
        var order = await s.CreateAsync(new() { MachineId = w.Machine.Id, Description = "Jam" });
        await s.StartAsync(order.Id);
        w.Clock.Now = from.AddHours(2);
        await s.CompleteAsync(order.Id, new() { Notes = "cleared" });
        var r = (await s.ReliabilityAsync(from, from.AddHours(100))).Single();
        Assert.Equal(2d, r.MttrHours!.Value);
        Assert.Equal(98d, r.MtbfHours!.Value);
    }
}
