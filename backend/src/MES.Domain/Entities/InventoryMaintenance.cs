namespace MES.Domain;

[UniqueKey(nameof(Code))]
public class Material : MasterEntity
{
    [Ref(typeof(UnitOfMeasure))] public Guid UnitId { get; set; }
    public decimal ReorderLevel { get; set; }
    /// <summary>Authorized exception to rule 12: issue may drive stock below zero.</summary>
    public bool AllowNegativeStock { get; set; }
}

[UniqueKey(nameof(MaterialId), nameof(LotNumber))]
public class MaterialLot : Entity
{
    [Ref(typeof(Material))] public Guid MaterialId { get; set; }
    public string LotNumber { get; set; } = "";
    public DateOnly? ExpiryDate { get; set; }
    public decimal OnHand { get; set; }
}

public enum TransactionType { Receipt, Issue, Consumption, Return, Waste, Adjustment }

[UniqueKey(nameof(ClientId))]
public class MaterialTransaction : Entity
{
    public Guid ClientId { get; set; }
    [Ref(typeof(MaterialLot))] public Guid LotId { get; set; }
    [Ref(typeof(Material))] public Guid MaterialId { get; set; }
    [Ref(typeof(ProductionOrder))] public Guid? OrderId { get; set; }
    [Ref(typeof(MaintenanceOrder))] public Guid? MaintenanceOrderId { get; set; }
    public TransactionType Type { get; set; }
    public decimal Quantity { get; set; }
    public string? Note { get; set; }
}

[UniqueKey(nameof(MachineId), nameof(Title))]
public class MaintenanceSchedule : Entity
{
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    public string Title { get; set; } = "";
    public int IntervalDays { get; set; }
    public DateOnly NextDue { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum MaintenanceType { Preventive, Corrective }
public enum MaintenanceStatus { Open, Assigned, InProgress, Completed, Cancelled }

[UniqueKey(nameof(Number))]
public class MaintenanceOrder : Entity
{
    public string Number { get; set; } = "";
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    [Ref(typeof(MaintenanceSchedule))] public Guid? ScheduleId { get; set; }
    public MaintenanceType Type { get; set; }
    public MaintenanceStatus Status { get; set; }
    public string Description { get; set; } = "";
    [Ref(typeof(User))] public Guid? AssigneeId { get; set; }
    public DateTimeOffset ReportedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? ActivityLog { get; set; }
}
