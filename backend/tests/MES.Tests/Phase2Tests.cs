using MES.Application;
using MES.Domain;

public static class Phase2Tests
{
    public static ProductionService Service(World w) => new(w.Store, w.Audit, new ShiftCalendar(w.Store), w.Clock, w.User);

    public static async Task<ProductionOrder> Order(World w, string number = "PO-1")
    {
        var s = Service(w);
        var order = await s.SaveOrderAsync(null, new()
        {
            OrderNumber = number, ProductId = w.Product.Id, ProductionLineId = w.Line.Id, ShiftId = w.Shift.Id, PlannedQuantity = 100,
            PlannedStart = w.Clock.Now, PlannedEnd = w.Clock.Now.AddHours(8)
        });
        return order;
    }

    public static async Task<ProductionOrder> Released(World w, string number = "PO-1")
    {
        var o = await Order(w, number);
        await Service(w).TransitionAsync(o.Id, "plan");
        return await Service(w).TransitionAsync(o.Id, "release");
    }

    public static RecordInput Entry(World w, ProductionOrder o, decimal good = 10, decimal rejected = 0) =>
        new() { OrderId = o.Id, ShiftId = w.Shift.Id, GoodQuantity = good, RejectedQuantity = rejected };

    public static async Task Production_requires_release()
    {
        var w = await World.CreateAsync();
        var order = await Order(w);
        await Assert.Fails(() => Service(w).RecordAsync(Entry(w, order)), 409);
        await Assert.Fails(() => Service(w).TransitionAsync(order.Id, "start"), 409);
    }

    public static async Task Retried_entry_counts_once_and_negative_is_rejected()
    {
        var w = await World.CreateAsync();
        var order = await Released(w);
        var entry = Entry(w, order, 40, 2);
        entry.ClientId = Guid.NewGuid();
        await Service(w).RecordAsync(entry);
        await Service(w).RecordAsync(entry);
        Assert.Equal(40m, order.GoodQuantity);
        Assert.Equal(OrderStatus.InProgress, order.Status);
        await Assert.Fails(() => Service(w).RecordAsync(Entry(w, order, -1)), 400);
    }

    public static async Task One_running_order_per_line()
    {
        var w = await World.CreateAsync();
        var a = await Released(w, "A");
        var b = await Released(w, "B");
        await Service(w).TransitionAsync(a.Id, "start");
        await Assert.Fails(() => Service(w).TransitionAsync(b.Id, "start"), 409);
    }

    public static async Task Finalized_records_need_approval()
    {
        var w = await World.CreateAsync();
        var order = await Released(w);
        var record = await Service(w).RecordAsync(Entry(w, order));
        await Service(w).TransitionAsync(order.Id, "complete");
        var fix = new CorrectionInput { GoodQuantity = 9, RejectedQuantity = 1, Reason = "miscounted" };
        w.User.Role = Role.MachineOperator;
        await Assert.Fails(() => Service(w).CorrectAsync(record.Id, fix), 403);
        w.User.Role = Role.ProductionManager;
        await Service(w).CorrectAsync(record.Id, fix);
        Assert.Equal(9m, order.GoodQuantity);
        Assert.Equal(1m, order.RejectedQuantity);
    }

    public static async Task Machine_cannot_run_two_operations()
    {
        var w = await World.CreateAsync();
        var order = await Released(w);
        var s = Service(w);
        var one = await s.AddOperationAsync(order.Id, new() { Sequence = 1, Name = "Press", MachineId = w.Machine.Id });
        var two = await s.AddOperationAsync(order.Id, new() { Sequence = 2, Name = "Trim", MachineId = w.Machine.Id });
        await s.TransitionAsync(order.Id, "start");
        await s.SetOperationAsync(one.Id, OperationStatus.Running);
        await Assert.Fails(() => s.SetOperationAsync(two.Id, OperationStatus.Running), 409);
    }

    public static async Task Night_shift_belongs_to_start_date()
    {
        var w = await World.CreateAsync();
        var night = new Shift { PlantId = w.Plant.Id, Code = "N", Name = "Night", StartTime = new(22, 0), EndTime = new(6, 0) };
        var date = await new ShiftCalendar(w.Store).ShiftDateAsync(w.Line.Id, night, new(2026, 12, 23, 2, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 22), date);
    }
}
