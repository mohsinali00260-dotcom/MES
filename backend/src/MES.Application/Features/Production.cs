using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public class OrderInput
{
    [Required, MaxLength(40)] public string OrderNumber { get; set; } = "";
    public Guid ProductId { get; set; }
    public Guid ProductionLineId { get; set; }
    public Guid? ShiftId { get; set; }
    public Guid? SupervisorId { get; set; }
    [Range(typeof(decimal), "0.0001", "1000000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal PlannedQuantity { get; set; }
    public DateTimeOffset PlannedStart { get; set; }
    public DateTimeOffset PlannedEnd { get; set; }
}
public class OperationInput
{
    [Range(1, 1000)] public int Sequence { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    public Guid? MachineId { get; set; }
}
public class RecordInput
{
    public Guid? ClientId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShiftId { get; set; }
    public Guid? MachineId { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}
public class CorrectionInput
{
    public decimal GoodQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    [Required, MinLength(5)] public string Reason { get; set; } = "";
}

public class ProductionService(IStore store, Audit audit, ShiftCalendar calendar, TimeProvider clock, ICurrentUser me)
{
    private static readonly Dictionary<string, (OrderStatus[] From, OrderStatus To)> Transitions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["plan"] = ([OrderStatus.Draft], OrderStatus.Planned),
        ["release"] = ([OrderStatus.Planned], OrderStatus.Released),
        ["start"] = ([OrderStatus.Released], OrderStatus.InProgress),
        ["pause"] = ([OrderStatus.InProgress], OrderStatus.Paused),
        ["resume"] = ([OrderStatus.Paused], OrderStatus.InProgress),
        ["complete"] = ([OrderStatus.InProgress, OrderStatus.Paused], OrderStatus.Completed),
        ["cancel"] = ([OrderStatus.Draft, OrderStatus.Planned, OrderStatus.Released, OrderStatus.Paused], OrderStatus.Cancelled),
    };

    public async Task<ProductionOrder> SaveOrderAsync(Guid? id, OrderInput r)
    {
        Validation.Validate(r);
        var order = id is null ? new ProductionOrder() : await store.GetAsync<ProductionOrder>(id.Value);
        if (id is not null && order.Status is not (OrderStatus.Draft or OrderStatus.Planned))
            throw Fail.Conflict($"A {order.Status} order can no longer be edited.");
        Fail.When(r.PlannedEnd <= r.PlannedStart, "Planned end must be after planned start.");
        var line = await store.GetAsync<ProductionLine>(r.ProductionLineId);
        Fail.When(!line.IsActive, "The production line is not active.");
        Fail.When(!(await store.GetAsync<Product>(r.ProductId)).IsActive, "The product is not active.");
        var number = r.OrderNumber.Trim().ToUpperInvariant();
        if (await store.AnyAsync(store.Query<ProductionOrder>().Where(o => o.OrderNumber == number && o.Id != order.Id)))
            throw Fail.Conflict("Order number already exists.");

        var before = Audit.Snapshot(order);
        order.OrderNumber = number; order.ProductId = r.ProductId; order.ProductionLineId = r.ProductionLineId;
        order.ShiftId = r.ShiftId; order.SupervisorId = r.SupervisorId; order.PlannedQuantity = r.PlannedQuantity;
        order.PlannedStart = r.PlannedStart.ToUniversalTime(); order.PlannedEnd = r.PlannedEnd.ToUniversalTime();
        if (id is null) { store.Add(order); audit.Created(order); } else audit.Updated(order, before);
        await store.SaveAsync();
        return order;
    }

    public async Task<ProductionOrder> TransitionAsync(Guid id, string action)
    {
        if (!Transitions.TryGetValue(action, out var t)) throw Fail.NotFound("Action");
        var order = await store.GetAsync<ProductionOrder>(id);
        if (!t.From.Contains(order.Status)) throw Fail.Conflict($"Cannot {action} an order that is {order.Status}.");
        var before = Audit.Snapshot(order);
        var operations = await store.ListAsync(store.Query<ProductionOperation>().Where(o => o.OrderId == id));
        if (t.To == OrderStatus.InProgress)
        {
            await EnsureLineFreeAsync(order);
            order.ActualStart ??= clock.GetUtcNow();
        }
        if (t.To is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            order.ActualEnd = clock.GetUtcNow();
            foreach (var op in operations) op.Status = OperationStatus.Completed;
            foreach (var record in await store.ListAsync(store.Query<ProductionRecord>().Where(x => x.OrderId == id))) record.IsFinal = true;
        }
        order.Status = t.To;
        audit.Updated(order, before, action);
        await store.SaveAsync();
        return order;
    }

    private async Task EnsureLineFreeAsync(ProductionOrder order)
    {
        if (await store.AnyAsync(store.Query<ProductionOrder>().Where(o =>
                o.ProductionLineId == order.ProductionLineId && o.Id != order.Id && o.Status == OrderStatus.InProgress)))
            throw Fail.Conflict("Another order is already in progress on this line. Pause or complete it first.");
    }

    public async Task<ProductionOperation> AddOperationAsync(Guid orderId, OperationInput r)
    {
        Validation.Validate(r);
        var order = await store.GetAsync<ProductionOrder>(orderId);
        if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled) throw Fail.Conflict("The order is closed.");
        if (r.MachineId is { } m)
            Fail.When((await store.GetAsync<Machine>(m)).ProductionLineId != order.ProductionLineId, "The machine is not on the order's line.");
        if (await store.AnyAsync(store.Query<ProductionOperation>().Where(o => o.OrderId == orderId && o.Sequence == r.Sequence)))
            throw Fail.Conflict("That sequence number is already used.");
        var op = new ProductionOperation { OrderId = orderId, Sequence = r.Sequence, Name = r.Name, MachineId = r.MachineId };
        store.Add(op); audit.Created(op);
        await store.SaveAsync();
        return op;
    }

    public async Task<ProductionOperation> SetOperationAsync(Guid id, OperationStatus status)
    {
        var op = await store.GetAsync<ProductionOperation>(id);
        var order = await store.GetAsync<ProductionOrder>(op.OrderId);
        if (order.Status != OrderStatus.InProgress) throw Fail.Conflict("The order is not in progress.");
        if (status == OperationStatus.Running && op.MachineId is { } machineId)
        {
            var machine = await store.GetAsync<Machine>(machineId);
            if (!machine.AllowsConcurrentOperations && await store.AnyAsync(store.Query<ProductionOperation>()
                    .Where(o => o.Id != id && o.MachineId == machineId && o.Status == OperationStatus.Running)))
                throw Fail.Conflict("The machine is already running another operation.");
        }
        var before = Audit.Snapshot(op);
        op.Status = status;
        audit.Updated(op, before);
        await store.SaveAsync();
        return op;
    }

    private static void CheckQuantities(decimal good, decimal rejected, decimal scrap)
    {
        Fail.When(good < 0 || rejected < 0 || scrap < 0, "Quantities cannot be negative.");
        Fail.When(good + rejected + scrap <= 0, "Enter at least one quantity.");
    }

    /// <summary>Idempotent on ClientId, so a retried or queued entry is counted once.</summary>
    public async Task<ProductionRecord> RecordAsync(RecordInput r, bool automatic = false)
    {
        var clientId = r.ClientId ?? Guid.NewGuid();
        var existing = await store.FirstAsync(store.Query<ProductionRecord>().Where(x => x.ClientId == clientId));
        if (existing is not null) return existing;
        CheckQuantities(r.GoodQuantity, r.RejectedQuantity, r.ScrapQuantity);
        var order = await store.GetAsync<ProductionOrder>(r.OrderId);
        if (order.Status is not (OrderStatus.Released or OrderStatus.InProgress))
            throw Fail.Conflict($"Production can only be recorded on a released or running order (this one is {order.Status}).");
        var shift = await store.GetAsync<Shift>(r.ShiftId);
        var plant = await calendar.PlantOfLineAsync(order.ProductionLineId);
        Fail.When(shift.PlantId != plant.Id, "The shift belongs to another plant.");
        if (r.MachineId is { } m)
            Fail.When((await store.GetAsync<Machine>(m)).ProductionLineId != order.ProductionLineId, "The machine is not on the order's line.");
        var now = clock.GetUtcNow();
        var start = r.StartedAt?.ToUniversalTime() ?? r.EndedAt?.ToUniversalTime() ?? now;
        var end = r.EndedAt?.ToUniversalTime() ?? start;
        Fail.When(end < start, "End time cannot be before start time.");
        Fail.When(end > now.AddMinutes(5), "Production times cannot be in the future.");

        var before = Audit.Snapshot(order);
        if (order.Status == OrderStatus.Released)
        {
            await EnsureLineFreeAsync(order);
            order.Status = OrderStatus.InProgress;
            order.ActualStart = start;
        }
        order.GoodQuantity += r.GoodQuantity;
        order.RejectedQuantity += r.RejectedQuantity;
        order.ScrapQuantity += r.ScrapQuantity;
        var record = new ProductionRecord
        {
            ClientId = clientId, OrderId = order.Id, ProductionLineId = order.ProductionLineId, ShiftId = shift.Id, MachineId = r.MachineId,
            ShiftDate = await calendar.ShiftDateAsync(order.ProductionLineId, shift, start),
            GoodQuantity = r.GoodQuantity, RejectedQuantity = r.RejectedQuantity, ScrapQuantity = r.ScrapQuantity,
            StartedAt = start, EndedAt = end, IsAutomatic = automatic
        };
        store.Add(record);
        if (!automatic) { audit.Created(record); audit.Updated(order, before, "production"); }
        await store.SaveAsync();
        return record;
    }

    /// <summary>Changes a record. Finalized records and completed orders need the approval permission (rule 9).</summary>
    public async Task<ProductionRecord> CorrectAsync(Guid recordId, CorrectionInput r)
    {
        Validation.Validate(r);
        CheckQuantities(r.GoodQuantity, r.RejectedQuantity, r.ScrapQuantity);
        var record = await store.GetAsync<ProductionRecord>(recordId);
        var order = await store.GetAsync<ProductionOrder>(record.OrderId);
        if ((record.IsFinal || order.Status == OrderStatus.Completed) && (me.Role is not { } role || !Perm.Has(role, Perm.ProductionApprove)))
            throw Fail.Forbidden("This record is finalized. A manager with approval rights must correct it.");
        var beforeRecord = Audit.Snapshot(record);
        var beforeOrder = Audit.Snapshot(order);
        order.GoodQuantity += r.GoodQuantity - record.GoodQuantity;
        order.RejectedQuantity += r.RejectedQuantity - record.RejectedQuantity;
        order.ScrapQuantity += r.ScrapQuantity - record.ScrapQuantity;
        record.GoodQuantity = r.GoodQuantity; record.RejectedQuantity = r.RejectedQuantity; record.ScrapQuantity = r.ScrapQuantity;
        record.CorrectionReason = r.Reason;
        audit.Updated(record, beforeRecord, "Correct");
        audit.Updated(order, beforeOrder, "Correct");
        await store.SaveAsync();
        return record;
    }
}

public class AssignmentInput : IInput<OperatorAssignment>
{
    public Guid UserId { get; set; }
    public Guid ProductionLineId { get; set; }
    public Guid ShiftId { get; set; }
    public DateOnly Date { get; set; }
    public async Task ApplyAsync(OperatorAssignment e, IStore s)
    {
        await s.GetAsync<User>(UserId); await s.GetAsync<ProductionLine>(ProductionLineId); await s.GetAsync<Shift>(ShiftId);
        e.UserId = UserId; e.ProductionLineId = ProductionLineId; e.ShiftId = ShiftId; e.Date = Date;
    }
}
public class HandoverInput : IInput<ShiftHandover>
{
    public Guid ProductionLineId { get; set; }
    public Guid ShiftId { get; set; }
    public DateOnly Date { get; set; }
    [Required, MaxLength(2000)] public string Notes { get; set; } = "";
    public async Task ApplyAsync(ShiftHandover e, IStore s)
    {
        await s.GetAsync<ProductionLine>(ProductionLineId); await s.GetAsync<Shift>(ShiftId);
        Fail.When(e.AcknowledgedBy is not null, "An acknowledged handover cannot be changed.");
        e.ProductionLineId = ProductionLineId; e.ShiftId = ShiftId; e.Date = Date; e.Notes = Notes;
    }
}
