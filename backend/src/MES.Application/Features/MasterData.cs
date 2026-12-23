using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public abstract class MasterInput
{
    [Required, MaxLength(30)] public string Code { get; set; } = "";
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    protected void Base(MasterEntity e) { e.Code = Code.Trim().ToUpperInvariant(); e.Name = Name.Trim(); e.IsActive = IsActive; }
}
public interface IInput<T> { Task ApplyAsync(T entity, IStore store); }

public class PlantInput : MasterInput, IInput<Plant>
{
    public string? Location { get; set; }
    [Required] public string TimeZoneId { get; set; } = "UTC";
    public Task ApplyAsync(Plant e, IStore s)
    {
        Fail.When(!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _), "Unknown time zone.");
        Base(e); e.Location = Location; e.TimeZoneId = TimeZoneId; return Task.CompletedTask;
    }
}
public class DepartmentInput : MasterInput, IInput<Department>
{
    public Guid PlantId { get; set; }
    public async Task ApplyAsync(Department e, IStore s) { await s.GetAsync<Plant>(PlantId); Base(e); e.PlantId = PlantId; }
}
public class LineInput : MasterInput, IInput<ProductionLine>
{
    public Guid DepartmentId { get; set; }
    [Range(0, 1_000_000)] public int HourlyTarget { get; set; }
    public async Task ApplyAsync(ProductionLine e, IStore s) { await s.GetAsync<Department>(DepartmentId); Base(e); e.DepartmentId = DepartmentId; e.HourlyTarget = HourlyTarget; }
}
public class MachineTypeInput : MasterInput, IInput<MachineType>
{
    public Task ApplyAsync(MachineType e, IStore s) { Base(e); return Task.CompletedTask; }
}
public class UnitInput : MasterInput, IInput<UnitOfMeasure>
{
    public Task ApplyAsync(UnitOfMeasure e, IStore s) { Base(e); return Task.CompletedTask; }
}
public class MachineInput : MasterInput, IInput<Machine>
{
    public Guid MachineTypeId { get; set; }
    public Guid? ProductionLineId { get; set; }
    public string? Manufacturer { get; set; }
    public string? SerialNumber { get; set; }
    public DateOnly? InstallationDate { get; set; }
    public bool AllowsConcurrentOperations { get; set; }
    public async Task ApplyAsync(Machine e, IStore s)
    {
        await s.GetAsync<MachineType>(MachineTypeId);
        if (ProductionLineId is { } line) await s.GetAsync<ProductionLine>(line);
        Base(e);
        e.MachineTypeId = MachineTypeId; e.ProductionLineId = ProductionLineId; e.Manufacturer = Manufacturer;
        e.SerialNumber = SerialNumber; e.InstallationDate = InstallationDate; e.AllowsConcurrentOperations = AllowsConcurrentOperations;
    }
}
public class ShiftInput : MasterInput, IInput<Shift>
{
    public Guid PlantId { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    [Range(0, 720)] public int BreakMinutes { get; set; }
    [Required] public string WorkingDays { get; set; } = "Mon,Tue,Wed,Thu,Fri";
    public async Task ApplyAsync(Shift e, IStore s)
    {
        await s.GetAsync<Plant>(PlantId);
        string[] valid = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        Fail.When(WorkingDays.Split(',', StringSplitOptions.TrimEntries).Any(d => !valid.Contains(d)), "Working days must be a list such as Mon,Tue,Wed.");
        Base(e); e.PlantId = PlantId; e.StartTime = StartTime; e.EndTime = EndTime; e.BreakMinutes = BreakMinutes; e.WorkingDays = WorkingDays;
        Fail.When(e.PlannedMinutes <= 0, "Break time cannot cover the whole shift.");
    }
}
public class ProductInput : MasterInput, IInput<Product>
{
    public Guid UnitId { get; set; }
    [Range(typeof(decimal), "0.001", "86400", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal IdealCycleSeconds { get; set; }
    public async Task ApplyAsync(Product e, IStore s) { await s.GetAsync<UnitOfMeasure>(UnitId); Base(e); e.UnitId = UnitId; e.IdealCycleSeconds = IdealCycleSeconds; }
}
public class CalendarInput : IInput<CalendarException>
{
    public Guid PlantId { get; set; }
    public DateOnly Date { get; set; }
    public bool IsWorkingDay { get; set; }
    public string? Description { get; set; }
    public async Task ApplyAsync(CalendarException e, IStore s)
    {
        await s.GetAsync<Plant>(PlantId);
        e.PlantId = PlantId; e.Date = Date; e.IsWorkingDay = IsWorkingDay; e.Description = Description;
    }
}
