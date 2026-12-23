namespace MES.Domain;

public enum InspectionType { Incoming, InProcess, Final }
public enum InspectionOutcome { Pass, Fail }
public enum ApprovalStatus { Pending, Approved, Rejected }
public enum NcrStatus { Open, Assigned, Closed }
public enum CapaType { Corrective, Preventive }

[UniqueKey(nameof(Code))]
public class InspectionTemplate : MasterEntity
{
    [Ref(typeof(Product))] public Guid? ProductId { get; set; }
    public InspectionType Type { get; set; }
    public int SampleSize { get; set; } = 1;
    /// <summary>For in-process checks: how often an inspection is due while an order runs.</summary>
    public int? FrequencyMinutes { get; set; }
}

[UniqueKey(nameof(TemplateId), nameof(Name))]
public class InspectionParameter : Entity
{
    [Ref(typeof(InspectionTemplate))] public Guid TemplateId { get; set; }
    public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public decimal? Minimum { get; set; }
    public decimal? Maximum { get; set; }
}

[UniqueKey(nameof(Number))]
public class Inspection : Entity
{
    public string Number { get; set; } = "";
    [Ref(typeof(InspectionTemplate))] public Guid TemplateId { get; set; }
    public InspectionType Type { get; set; }
    [Ref(typeof(ProductionOrder))] public Guid? OrderId { get; set; }
    public string? LotNumber { get; set; }
    public InspectionOutcome Outcome { get; set; }
    public ApprovalStatus Approval { get; set; }
    public string? ApprovedBy { get; set; }
    public string? Remarks { get; set; }
}

public class InspectionResult : Entity
{
    [Ref(typeof(Inspection))] public Guid InspectionId { get; set; }
    [Ref(typeof(InspectionParameter))] public Guid ParameterId { get; set; }
    public int Sample { get; set; }
    public decimal Value { get; set; }
    public bool Passed { get; set; }
}

public class Defect : Entity
{
    [Ref(typeof(Inspection))] public Guid? InspectionId { get; set; }
    [Ref(typeof(ProductionOrder))] public Guid? OrderId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
}

[UniqueKey(nameof(Number))]
public class NonConformance : Entity
{
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    [Ref(typeof(Inspection))] public Guid? InspectionId { get; set; }
    public NcrStatus Status { get; set; }
}

public class CapaAction : Entity
{
    [Ref(typeof(NonConformance))] public Guid NonConformanceId { get; set; }
    public CapaType Type { get; set; }
    public string Title { get; set; } = "";
    [Ref(typeof(User))] public Guid AssigneeId { get; set; }
    public DateOnly DueDate { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? CompletionNotes { get; set; }
}

public enum DowntimeCategory { MachineBreakdown, MaterialShortage, PowerFailure, Changeover, Maintenance, OperatorShortage, QualityIssue, ProductionPlanning, Other }

[UniqueKey(nameof(Code))]
public class DowntimeReason : MasterEntity
{
    public DowntimeCategory Category { get; set; }
    public bool IsPlanned { get; set; }
}

[UniqueKey(nameof(ClientId))]
public class DowntimeRecord : Entity
{
    [Ref(typeof(ProductionLine))] public Guid ProductionLineId { get; set; }
    [Ref(typeof(Machine))] public Guid? MachineId { get; set; }
    [Ref(typeof(DowntimeReason))] public Guid? ReasonId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? Description { get; set; }
    public string? Responsibility { get; set; }
    public bool IsAutomatic { get; set; }
    public Guid ClientId { get; set; } = Guid.NewGuid();
}
