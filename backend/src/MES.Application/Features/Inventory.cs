using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public class MaterialInput : MasterInput, IInput<Material>
{
    public Guid UnitId { get; set; }
    public decimal ReorderLevel { get; set; }
    public bool AllowNegativeStock { get; set; }
    public async Task ApplyAsync(Material e, IStore s)
    {
        await s.GetAsync<UnitOfMeasure>(UnitId);
        Fail.When(ReorderLevel < 0, "Reorder level cannot be negative.");
        Base(e); e.UnitId = UnitId; e.ReorderLevel = ReorderLevel; e.AllowNegativeStock = AllowNegativeStock;
    }
}
public class TransactionInput
{
    public Guid? ClientId { get; set; }
    public TransactionType Type { get; set; }
    public Guid MaterialId { get; set; }
    [Required, MaxLength(60)] public string LotNumber { get; set; } = "";
    public DateOnly? ExpiryDate { get; set; }
    public decimal Quantity { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? MaintenanceOrderId { get; set; }
    public string? Note { get; set; }
}
public record StockRow(Guid Id, string Code, string Name, decimal OnHand, decimal ReorderLevel, bool Short);
public record WipRow(string Id, Guid OrderId, Guid MaterialId, Guid LotId, string Order, string Material, string Lot, decimal Issued, decimal Consumed, decimal Wasted, decimal Returned, decimal InProcess);

public class InventoryService(IStore store, Audit audit, NotificationService alerts)
{
    /// <summary>
    /// Stock movements: Receipt adds stock; Issue moves stock into WIP for an order; Consumption and Waste
    /// use up WIP; Return puts WIP back; Adjustment corrects stock (signed quantity, note required).
    /// </summary>
    public async Task<MaterialTransaction> PostAsync(TransactionInput r)
    {
        Validation.Validate(r);
        var clientId = r.ClientId ?? Guid.NewGuid();
        var same = await store.FirstAsync(store.Query<MaterialTransaction>().Where(t => t.ClientId == clientId));
        if (same is not null) return same;
        Fail.When(r.Type == TransactionType.Adjustment ? r.Quantity == 0 : r.Quantity <= 0, "Quantity must be greater than zero.");
        Fail.When(r.Type == TransactionType.Adjustment && string.IsNullOrWhiteSpace(r.Note), "An adjustment needs a reason.");
        var material = await store.GetAsync<Material>(r.MaterialId);
        var lotNumber = r.LotNumber.Trim().ToUpperInvariant();
        var lot = await store.FirstAsync(store.Query<MaterialLot>().Where(l => l.MaterialId == material.Id && l.LotNumber == lotNumber));
        if (lot is null)
        {
            if (r.Type is not (TransactionType.Receipt or TransactionType.Adjustment) && !material.AllowNegativeStock) throw Fail.NotFound($"Lot {lotNumber}");
            lot = new MaterialLot { MaterialId = material.Id, LotNumber = lotNumber, ExpiryDate = r.ExpiryDate };
            store.Add(lot);
        }

        var usesOrder = r.Type is TransactionType.Consumption or TransactionType.Return or TransactionType.Waste;
        if (usesOrder || r.Type == TransactionType.Issue)
            Fail.When(r.OrderId is null && r.MaintenanceOrderId is null, "Select the order the material is for.");
        if (r.OrderId is { } oid)
        {
            var order = await store.GetAsync<ProductionOrder>(oid);
            Fail.When(r.Type == TransactionType.Issue && order.Status is not (OrderStatus.Released or OrderStatus.InProgress or OrderStatus.Paused),
                "Material can only be issued to a released or running order.");
        }
        if (usesOrder)
        {
            var history = await store.ListAsync(store.Query<MaterialTransaction>().Where(t =>
                t.LotId == lot.Id && t.OrderId == r.OrderId && t.MaintenanceOrderId == r.MaintenanceOrderId));
            var inProcess = history.Sum(t => t.Type == TransactionType.Issue ? t.Quantity
                : t.Type is TransactionType.Consumption or TransactionType.Return or TransactionType.Waste ? -t.Quantity : 0);
            if (r.Quantity > inProcess) throw Fail.Conflict($"Only {inProcess:0.####} of this lot is issued to the order.");
        }

        var change = r.Type switch
        {
            TransactionType.Receipt or TransactionType.Return or TransactionType.Adjustment => r.Quantity,
            TransactionType.Issue => -r.Quantity,
            _ => 0
        };
        if (change < 0 && lot.OnHand + change < 0 && !material.AllowNegativeStock)
            throw Fail.Conflict($"Insufficient stock: {lot.OnHand:0.####} available in this lot.");
        lot.OnHand += change;
        var tx = new MaterialTransaction
        {
            ClientId = clientId, LotId = lot.Id, MaterialId = material.Id, OrderId = r.OrderId,
            MaintenanceOrderId = r.MaintenanceOrderId, Type = r.Type, Quantity = r.Quantity, Note = r.Note
        };
        store.Add(tx);
        audit.Created(tx);
        await store.SaveAsync();
        if (change < 0)
        {
            var total = (await store.ListAsync(store.Query<MaterialLot>().Where(l => l.MaterialId == material.Id))).Sum(l => l.OnHand);
            if (total < material.ReorderLevel)
                await alerts.RaiseAsync("shortage", Severity.Warning, $"Low stock: {material.Code}", $"{total:0.####} left, reorder level {material.ReorderLevel:0.####}.",
                    material.Id, Role.InventoryManager, Role.ProductionManager);
        }
        return tx;
    }

    public async Task<List<StockRow>> StockAsync()
    {
        var lots = await store.AllAsync<MaterialLot>();
        return (await store.ListAsync(store.Query<Material>().OrderBy(m => m.Code))).Select(m =>
        {
            var qty = lots.Where(l => l.MaterialId == m.Id).Sum(l => l.OnHand);
            return new StockRow(m.Id, m.Code, m.Name, qty, m.ReorderLevel, qty < m.ReorderLevel);
        }).ToList();
    }

    public async Task<List<WipRow>> WipAsync()
    {
        var open = await store.ListAsync(store.Query<ProductionOrder>().Where(o =>
            o.Status == OrderStatus.Released || o.Status == OrderStatus.InProgress || o.Status == OrderStatus.Paused));
        var ids = open.Select(o => o.Id).ToList();
        var txs = await store.ListAsync(store.Query<MaterialTransaction>().Where(t => t.OrderId != null && ids.Contains(t.OrderId.Value)));
        var materials = (await store.AllAsync<Material>()).ToDictionary(m => m.Id);
        var lots = (await store.AllAsync<MaterialLot>()).ToDictionary(l => l.Id);
        return txs.GroupBy(t => (Order: t.OrderId!.Value, t.LotId)).Select(g =>
        {
            decimal Sum(TransactionType type) => g.Where(t => t.Type == type).Sum(t => t.Quantity);
            var issued = Sum(TransactionType.Issue); var used = Sum(TransactionType.Consumption);
            var waste = Sum(TransactionType.Waste); var back = Sum(TransactionType.Return);
            var lot = lots[g.Key.LotId];
            return new WipRow($"{g.Key.Order}:{g.Key.LotId}", g.Key.Order, lot.MaterialId, lot.Id, open.First(o => o.Id == g.Key.Order).OrderNumber,
                materials[lot.MaterialId].Code, lot.LotNumber, issued, used, waste, back, issued - used - waste - back);
        }).OrderBy(x => x.Order).ThenBy(x => x.Material).ToList();
    }
}
