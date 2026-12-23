using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public class ScheduleInput : IInput<MaintenanceSchedule>
{
    public Guid MachineId { get; set; }
    [Required, MaxLength(150)] public string Title { get; set; } = "";
    [Range(1, 3650)] public int IntervalDays { get; set; }
    public DateOnly NextDue { get; set; }
    public bool IsActive { get; set; } = true;
    public async Task ApplyAsync(MaintenanceSchedule e, IStore s)
    {
        var machine = await s.GetAsync<Machine>(MachineId);
        e.MachineId = MachineId; e.Title = Title.Trim(); e.IntervalDays = IntervalDays; e.NextDue = NextDue; e.IsActive = IsActive;
        if (IsActive && (machine.NextMaintenanceDate is null || NextDue < machine.NextMaintenanceDate)) machine.NextMaintenanceDate = NextDue;
    }
}
public class WorkOrderInput
{
    public Guid MachineId { get; set; }
    public MaintenanceType Type { get; set; } = MaintenanceType.Corrective;
    [Required, MaxLength(1000)] public string Description { get; set; } = "";
}
public class AssignInput { public Guid AssigneeId { get; set; } }
public record Reliability(Guid Id, string Code, string Name, int Failures, double? MtbfHours, double? MttrHours);

public class MaintenanceService(IStore store, Audit audit, NotificationService alerts, TimeProvider clock)
{
    private static string NewNumber(DateTimeOffset now) => $"MO-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

    /// <summary>A breakdown request or a manually created work order.</summary>
    public async Task<MaintenanceOrder> CreateAsync(WorkOrderInput r)
    {
        Validation.Validate(r);
        var machine = await store.GetAsync<Machine>(r.MachineId);
        var now = clock.GetUtcNow();
        var order = new MaintenanceOrder { Number = NewNumber(now), MachineId = machine.Id, Type = r.Type, Description = r.Description, ReportedAt = now };
        store.Add(order); audit.Created(order);
        await store.SaveAsync();
        if (r.Type == MaintenanceType.Corrective)
            await alerts.RaiseAsync("breakdown", Severity.Critical, $"Breakdown request: {machine.Code}", r.Description, machine.Id, Role.MaintenanceEngineer, Role.ProductionSupervisor);
        return order;
    }

    public async Task<MaintenanceOrder> AssignAsync(Guid id, AssignInput r)
    {
        var o = await store.GetAsync<MaintenanceOrder>(id);
        if (o.Status is MaintenanceStatus.Completed or MaintenanceStatus.Cancelled) throw Fail.Conflict("The work order is closed.");
        var user = await store.GetAsync<User>(r.AssigneeId);
        Fail.When(!user.IsActive || user.Role is not (Role.MaintenanceEngineer or Role.SuperAdmin), "Assign an active maintenance engineer.");
        var before = Audit.Snapshot(o);
        o.AssigneeId = user.Id;
        if (o.Status == MaintenanceStatus.Open) o.Status = MaintenanceStatus.Assigned;
        audit.Updated(o, before, "Assign");
        await store.SaveAsync();
        return o;
    }

    public async Task<MaintenanceOrder> StartAsync(Guid id)
    {
        var o = await store.GetAsync<MaintenanceOrder>(id);
        if (o.Status is not (MaintenanceStatus.Open or MaintenanceStatus.Assigned)) throw Fail.Conflict($"Cannot start a {o.Status} work order.");
        var before = Audit.Snapshot(o);
        o.Status = MaintenanceStatus.InProgress; o.StartedAt = clock.GetUtcNow();
        (await store.GetAsync<Machine>(o.MachineId)).Status = MachineStatus.Maintenance;
        audit.Updated(o, before, "Start");
        await store.SaveAsync();
        return o;
    }

    public async Task<MaintenanceOrder> CompleteAsync(Guid id, NotesInput r)
    {
        Validation.Validate(r);
        var o = await store.GetAsync<MaintenanceOrder>(id);
        if (o.Status != MaintenanceStatus.InProgress) throw Fail.Conflict("Start the work order before completing it.");
        var before = Audit.Snapshot(o);
        var now = clock.GetUtcNow();
        o.Status = MaintenanceStatus.Completed; o.CompletedAt = now;
        o.ActivityLog = Append(o.ActivityLog, now, r.Notes);
        var machine = await store.GetAsync<Machine>(o.MachineId);
        if (machine.Status == MachineStatus.Maintenance) machine.Status = MachineStatus.Idle;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        machine.LastMaintenanceDate = today;
        if (o.ScheduleId is { } sid)
        {
            var s = await store.GetAsync<MaintenanceSchedule>(sid);
            s.NextDue = today.AddDays(s.IntervalDays);
        }
        audit.Updated(o, before, "Complete");
        await store.SaveAsync();
        var schedules = await store.ListAsync(store.Query<MaintenanceSchedule>().Where(s => s.MachineId == machine.Id && s.IsActive));
        machine.NextMaintenanceDate = schedules.Count == 0 ? null : schedules.Min(s => s.NextDue);
        await store.SaveAsync();
        return o;
    }

    private static string Append(string? log, DateTimeOffset at, string note) => $"{log}{(log is null ? "" : "\n")}{at:u} {note}";

    public async Task<MaintenanceOrder> LogAsync(Guid id, NotesInput r)
    {
        Validation.Validate(r);
        var o = await store.GetAsync<MaintenanceOrder>(id);
        if (o.Status is MaintenanceStatus.Completed or MaintenanceStatus.Cancelled) throw Fail.Conflict("The work order is closed.");
        var before = Audit.Snapshot(o);
        o.ActivityLog = Append(o.ActivityLog, clock.GetUtcNow(), r.Notes);
        audit.Updated(o, before, "Activity");
        await store.SaveAsync();
        return o;
    }

    /// <summary>Creates preventive work orders seven days ahead and reminds engineers.</summary>
    public async Task GenerateDueAsync()
    {
        var now = clock.GetUtcNow();
        var horizon = DateOnly.FromDateTime(now.UtcDateTime).AddDays(7);
        foreach (var s in await store.ListAsync(store.Query<MaintenanceSchedule>().Where(s => s.IsActive && s.NextDue <= horizon)))
        {
            if (await store.AnyAsync(store.Query<MaintenanceOrder>().Where(o => o.ScheduleId == s.Id &&
                    o.Status != MaintenanceStatus.Completed && o.Status != MaintenanceStatus.Cancelled))) continue;
            store.Add(new MaintenanceOrder
            {
                Number = NewNumber(now), MachineId = s.MachineId, ScheduleId = s.Id, Type = MaintenanceType.Preventive,
                Description = s.Title, ReportedAt = now
            });
            await store.SaveAsync();
            await alerts.RaiseAsync("maintenance-due", Severity.Info, $"Maintenance due {s.NextDue:yyyy-MM-dd}", s.Title, s.Id, Role.MaintenanceEngineer);
        }
    }

    /// <summary>
    /// MTTR = average start-to-completion time of completed corrective orders.
    /// MTBF = (period length - total repair time) / number of failures. Uses calendar time.
    /// </summary>
    public async Task<List<Reliability>> ReliabilityAsync(DateTimeOffset from, DateTimeOffset to)
    {
        Fail.When(to <= from, "The end of the period must be after its start.");
        var orders = await store.ListAsync(store.Query<MaintenanceOrder>().Where(o =>
            o.Type == MaintenanceType.Corrective && o.Status != MaintenanceStatus.Cancelled && o.ReportedAt >= from && o.ReportedAt < to));
        return (await store.ListAsync(store.Query<Machine>().OrderBy(m => m.Code))).Select(m =>
        {
            var mine = orders.Where(o => o.MachineId == m.Id).ToList();
            var repairs = mine.Where(o => o.CompletedAt != null && o.StartedAt != null).Select(o => (o.CompletedAt!.Value - o.StartedAt!.Value).TotalHours).ToList();
            double? mtbf = mine.Count == 0 ? null : Math.Round(Math.Max(0, (to - from).TotalHours - repairs.Sum()) / mine.Count, 2);
            return new Reliability(m.Id, m.Code, m.Name, mine.Count, mtbf, repairs.Count == 0 ? null : Math.Round(repairs.Average(), 2));
        }).ToList();
    }
}
