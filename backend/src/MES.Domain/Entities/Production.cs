namespace MES.Domain;

public enum OrderStatus { Draft, Planned, Released, InProgress, Paused, Completed, Cancelled }
public enum OperationStatus { Pending, Running, Completed }

[UniqueKey(nameof(OrderNumber))]
public class ProductionOrder : Entity
{
    public string OrderNumber { get; set; } = "";
    [Ref(typeof(Product))] public Guid ProductId { get; set; }
    [Ref(typeof(ProductionLine))] public Guid ProductionLineId { get; set; }
    [Ref(typeof(Shift))] public Guid? ShiftId { get; set; }
    [Ref(typeof(User))] public Guid? SupervisorId { get; set; }
    public decimal PlannedQuantity { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    public DateTimeOffset PlannedStart { get; set; }
    public DateTimeOffset PlannedEnd { get; set; }
    public DateTimeOffset? ActualStart { get; set; }
    public DateTimeOffset? ActualEnd { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Draft;

    public decimal ActualQuantity => GoodQuantity + RejectedQuantity + ScrapQuantity;
    public decimal AchievementPercent => PlannedQuantity == 0 ? 0 : Math.Round(GoodQuantity / PlannedQuantity * 100, 1);
}

[UniqueKey(nameof(OrderId), nameof(Sequence))]
public class ProductionOperation : Entity
{
    [Ref(typeof(ProductionOrder))] public Guid OrderId { get; set; }
    public int Sequence { get; set; }
    public string Name { get; set; } = "";
    [Ref(typeof(Machine))] public Guid? MachineId { get; set; }
    public OperationStatus Status { get; set; }
}

[UniqueKey(nameof(ClientId))]
public class ProductionRecord : Entity
{
    public Guid ClientId { get; set; }
    [Ref(typeof(ProductionOrder))] public Guid OrderId { get; set; }
    [Ref(typeof(ProductionLine))] public Guid ProductionLineId { get; set; }
    [Ref(typeof(Shift))] public Guid ShiftId { get; set; }
    [Ref(typeof(Machine))] public Guid? MachineId { get; set; }
    /// <summary>Date the shift started, in the plant's time zone.</summary>
    public DateOnly ShiftDate { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public bool IsFinal { get; set; }
    public bool IsAutomatic { get; set; }
    public string? CorrectionReason { get; set; }
}

[UniqueKey(nameof(UserId), nameof(Date), nameof(ShiftId))]
public class OperatorAssignment : Entity
{
    [Ref(typeof(User))] public Guid UserId { get; set; }
    [Ref(typeof(ProductionLine))] public Guid ProductionLineId { get; set; }
    [Ref(typeof(Shift))] public Guid ShiftId { get; set; }
    public DateOnly Date { get; set; }
}

public class ShiftHandover : Entity
{
    [Ref(typeof(ProductionLine))] public Guid ProductionLineId { get; set; }
    [Ref(typeof(Shift))] public Guid ShiftId { get; set; }
    public DateOnly Date { get; set; }
    public string Notes { get; set; } = "";
    public string? AcknowledgedBy { get; set; }
}
