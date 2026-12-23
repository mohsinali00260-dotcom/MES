namespace MES.Domain;

[UniqueKey(nameof(EventId))]
public class MachineEvent : Entity
{
    public string EventId { get; set; } = "";
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public MachineStatus Status { get; set; }
    public long? TotalCount { get; set; }
    public long? GoodCount { get; set; }
    public long? RejectedCount { get; set; }
    public string? FaultCode { get; set; }
    public string Source { get; set; } = "gateway";
}

/// <summary>Latest known state and monitoring settings of a machine.</summary>
[UniqueKey(nameof(MachineId))]
public class MachineState : Entity
{
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    /// <summary>Set on the one machine per line whose counters represent finished line output.</summary>
    public bool CountsLineOutput { get; set; }
    public DateTimeOffset? LastEventAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public long? LastGoodCount { get; set; }
    public long? LastRejectedCount { get; set; }
    public long? LastTotalCount { get; set; }
    public long OperatingSeconds { get; set; }
    public string? FaultCode { get; set; }
}

public class MachineTelemetry : Entity
{
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Parameter { get; set; } = "";
    public decimal Value { get; set; }
}

[UniqueKey(nameof(MachineId), nameof(Parameter))]
public class MachineThreshold : Entity
{
    [Ref(typeof(Machine))] public Guid MachineId { get; set; }
    public string Parameter { get; set; } = "";
    public decimal? Minimum { get; set; }
    public decimal? Maximum { get; set; }
}

public enum Severity { Info, Warning, Critical }

public class Notification : Entity
{
    public string Type { get; set; } = "";
    public Severity Severity { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public Guid? SubjectId { get; set; }
    public DateTimeOffset? EmailedAt { get; set; }
}

[UniqueKey(nameof(NotificationId), nameof(UserId))]
public class NotificationRecipient : Entity
{
    [Ref(typeof(Notification))] public Guid NotificationId { get; set; }
    [Ref(typeof(User))] public Guid UserId { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
