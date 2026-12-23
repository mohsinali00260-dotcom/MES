namespace MES.Domain;

public abstract class MasterEntity : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

[UniqueKey(nameof(Code))] public class Plant : MasterEntity
{
    public string? Location { get; set; }
    public string TimeZoneId { get; set; } = "UTC";
}
[UniqueKey(nameof(Code))] public class Department : MasterEntity
{
    [Ref(typeof(Plant))] public Guid PlantId { get; set; }
}
public enum LineStatus { Running, Idle, Stopped, Maintenance, Offline }

[UniqueKey(nameof(Code))] public class ProductionLine : MasterEntity
{
    [Ref(typeof(Department))] public Guid DepartmentId { get; set; }
    public LineStatus Status { get; set; } = LineStatus.Idle;
    public int HourlyTarget { get; set; }
}
[UniqueKey(nameof(Code))] public class MachineType : MasterEntity { }

public enum MachineStatus { Running, Idle, Stopped, Maintenance, Offline }

[UniqueKey(nameof(Code))] public class Machine : MasterEntity
{
    [Ref(typeof(MachineType))] public Guid MachineTypeId { get; set; }
    [Ref(typeof(ProductionLine))] public Guid? ProductionLineId { get; set; }
    public string? Manufacturer { get; set; }
    public string? SerialNumber { get; set; }
    public DateOnly? InstallationDate { get; set; }
    public MachineStatus Status { get; set; } = MachineStatus.Offline;
    public DateOnly? LastMaintenanceDate { get; set; }
    public DateOnly? NextMaintenanceDate { get; set; }
    /// <summary>Allows more than one active operation on this machine (business rule 3).</summary>
    public bool AllowsConcurrentOperations { get; set; }
}
[UniqueKey(nameof(Code))] public class UnitOfMeasure : MasterEntity { }

[UniqueKey(nameof(Code))] public class Shift : MasterEntity
{
    [Ref(typeof(Plant))] public Guid PlantId { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int BreakMinutes { get; set; }
    /// <summary>Comma separated: Mon,Tue,...</summary>
    public string WorkingDays { get; set; } = "Mon,Tue,Wed,Thu,Fri";

    public int PlannedMinutes
    {
        get
        {
            var span = EndTime - StartTime;            // wraps past midnight
            var minutes = (int)span.TotalMinutes;
            if (minutes == 0) minutes = 24 * 60;
            return Math.Max(0, minutes - BreakMinutes);
        }
    }
}
[UniqueKey(nameof(Code))] public class Product : MasterEntity
{
    [Ref(typeof(UnitOfMeasure))] public Guid UnitId { get; set; }
    public decimal IdealCycleSeconds { get; set; }
}
[UniqueKey(nameof(PlantId), nameof(Date))] public class CalendarException : Entity
{
    [Ref(typeof(Plant))] public Guid PlantId { get; set; }
    public DateOnly Date { get; set; }
    public bool IsWorkingDay { get; set; }
    public string? Description { get; set; }
}
